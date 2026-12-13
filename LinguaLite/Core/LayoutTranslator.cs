using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LinguaLite.Core;

/// <summary>一次批量翻译的结果。</summary>
public sealed record LayoutTranslation(
    Dictionary<int, string> Map,
    int Missing,
    long ElapsedMs,
    string Note);

/// <summary>
/// 「按原图排版」用的批量翻译：把一整张图的文字块编号后一次性发给模型，要求它原样返回编号。
/// <para>一次请求翻完几十个块，既省 token 又省延迟，还能让模型看到整张图的上下文（术语、语气一致）。</para>
/// <para>模型不听话（返回的不是 JSON）时自动退回「用 @@@ 分隔的整段翻译」，仍然只要一次请求。</para>
/// </summary>
public static class LayoutTranslator
{
    /// <summary>一个请求里最多带多少个块 / 多少字符，避免超出上下文。</summary>
    private const int MaxBlocksPerRequest = 40;
    private const int MaxCharsPerRequest = 2400;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private const string JsonRule =
        """

        Additional requirement — you are translating ONE screenshot, block by block.
        The user message is a JSON array of text blocks in reading order: [{"id":1,"text":"..."}].
        Translate every "text" into {{target_name}} and answer with ONLY a JSON array of the same shape:
        [{"id":1,"text":"..."}]

        Rules:
        1. Same ids, same order, same number of items. Never merge, split, drop, reorder or renumber.
        2. Keep numbers, dates, prices, brand names, product names, URLs and file names unchanged.
        3. This is on-screen UI text: buttons, labels and titles must stay short — prefer the concise,
           natural equivalent over a literal long phrase, because each translation is drawn back into
           the exact same box on the image.
        4. Do not add markdown fences, comments, notes or any text outside the JSON array.
        """;

    public static async Task<LayoutTranslation> TranslateAsync(
        IReadOnlyList<LayoutBlock> blocks,
        ProviderProfile profile,
        string model,
        TranslateOptions options,
        string targetCode,
        string targetName,
        CancellationToken ct)
    {
        var map = new Dictionary<int, string>();
        if (blocks.Count == 0) return new LayoutTranslation(map, 0, 0, "");

        long elapsed = 0;
        var notes = new List<string>();

        foreach (var chunk in Chunk(blocks))
        {
            ct.ThrowIfCancellationRequested();

            var request = new ChatRequest
            {
                Profile = profile,
                Model = model,
                SystemPrompt = BuildSystemPrompt(options, targetCode, targetName),
                UserText = BuildUserPayload(chunk),
                Stream = false,
                Temperature = options.UseTemperature ? options.Temperature : null,
                TopP = options.UseTopP ? options.TopP : null,
                TimeoutSeconds = Math.Clamp(options.TimeoutSeconds, 10, 600),
            };

            var watch = System.Diagnostics.Stopwatch.StartNew();
            string raw;
            try
            {
                raw = await LlmClient.CompleteAsync(request, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                notes.Add("批量翻译失败：" + ex.Message);
                break;
            }
            watch.Stop();
            elapsed += watch.ElapsedMilliseconds;

            var parsed = ParseJsonMap(raw, chunk);
            if (parsed.Count < chunk.Count)
            {
                // 模型没按 JSON 回：换「@@@ 分隔」再要一次，仍然只要一次请求
                var fallback = await TranslateByDelimiterAsync(chunk, request, targetName, ct).ConfigureAwait(false);
                elapsed += fallback.ElapsedMs;
                if (fallback.Map.Count > parsed.Count)
                {
                    parsed = fallback.Map;
                    if (fallback.Map.Count < chunk.Count) notes.Add("部分文字块未能翻译，已保留原文");
                }
                else if (parsed.Count == 0)
                {
                    notes.Add("模型返回的内容无法解析，已保留原文");
                }
            }

            foreach (var pair in parsed) map[pair.Key] = pair.Value;
        }

        int missing = 0;
        for (int i = 0; i < blocks.Count; i++)
            if (!map.ContainsKey(i)) missing++;

        return new LayoutTranslation(map, missing, elapsed, string.Join("；", notes));
    }

    private static string BuildSystemPrompt(TranslateOptions options, string targetCode, string targetName)
    {
        var basePrompt = options.BuildSystemPrompt(targetCode, targetName);
        return basePrompt + JsonRule.Replace("{{target_name}}", targetName);
    }

    private static string BuildUserPayload(IReadOnlyList<(int Index, LayoutBlock Block)> chunk)
    {
        var items = new List<object>(chunk.Count);
        foreach (var (index, block) in chunk)
            items.Add(new { id = index, text = block.Text });
        return JsonSerializer.Serialize(items, JsonOptions);
    }

    /// <summary>按块数和字符数切分，保证一次请求不会太大。</summary>
    private static List<List<(int Index, LayoutBlock Block)>> Chunk(IReadOnlyList<LayoutBlock> blocks)
    {
        var chunks = new List<List<(int, LayoutBlock)>>();
        var current = new List<(int, LayoutBlock)>();
        int chars = 0;

        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (current.Count > 0 && (current.Count >= MaxBlocksPerRequest || chars + block.Text.Length > MaxCharsPerRequest))
            {
                chunks.Add(current);
                current = new List<(int, LayoutBlock)>();
                chars = 0;
            }

            current.Add((i, block));
            chars += block.Text.Length;
        }

        if (current.Count > 0) chunks.Add(current);
        return chunks;
    }

    /// <summary>从模型的回答里抠出 [{id,text}]；容忍 ```json 围栏、前后废话、id 是字符串。</summary>
    private static Dictionary<int, string> ParseJsonMap(string raw, IReadOnlyList<(int Index, LayoutBlock Block)> chunk)
    {
        var map = new Dictionary<int, string>();
        if (string.IsNullOrWhiteSpace(raw)) return map;

        int start = raw.IndexOf('[');
        int end = raw.LastIndexOf(']');
        if (start < 0 || end <= start) return map;

        try
        {
            using var doc = JsonDocument.Parse(raw[start..(end + 1)]);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return map;

            var valid = new HashSet<int>(chunk.Select(c => c.Index));
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;

                int id = -1;
                if (item.TryGetProperty("id", out var idElement))
                {
                    if (idElement.ValueKind == JsonValueKind.Number && idElement.TryGetInt32(out var number)) id = number;
                    else if (idElement.ValueKind == JsonValueKind.String && int.TryParse(idElement.GetString(), out var parsed)) id = parsed;
                }
                if (id < 0 || !valid.Contains(id)) continue;

                foreach (var name in new[] { "text", "translation", "value" })
                {
                    if (!item.TryGetProperty(name, out var textElement) || textElement.ValueKind != JsonValueKind.String) continue;
                    var text = textElement.GetString();
                    if (!string.IsNullOrWhiteSpace(text)) map[id] = text.Trim();
                    break;
                }
            }
        }
        catch (JsonException)
        {
            map.Clear();
        }

        return map;
    }

    /// <summary>兜底：整段发给模型，用 @@@ 分隔，按顺序对回编号。</summary>
    private static async Task<(Dictionary<int, string> Map, long ElapsedMs)> TranslateByDelimiterAsync(
        IReadOnlyList<(int Index, LayoutBlock Block)> chunk,
        ChatRequest template,
        string targetName,
        CancellationToken ct)
    {
        var map = new Dictionary<int, string>();
        var user = new StringBuilder();
        for (int i = 0; i < chunk.Count; i++)
        {
            if (i > 0) user.Append("\n@@@\n");
            user.Append(chunk[i].Block.Text);
        }

        var request = new ChatRequest
        {
            Profile = template.Profile,
            Model = template.Model,
            SystemPrompt =
                "You are a professional translation engine. The user message contains several text segments " +
                "separated by lines containing exactly @@@. Translate every segment into " + targetName + ". " +
                "Reply with ONLY the translations in the same order, separated by lines containing exactly @@@. " +
                "Keep the same number of segments, no numbering, no explanations.",
            UserText = user.ToString(),
            Stream = false,
            Temperature = template.Temperature,
            TopP = template.TopP,
            TimeoutSeconds = template.TimeoutSeconds,
        };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var raw = await LlmClient.CompleteAsync(request, ct).ConfigureAwait(false);
            watch.Stop();

            var parts = raw.Replace("\r\n", "\n").Split("@@@");
            for (int i = 0; i < chunk.Count && i < parts.Length; i++)
            {
                var text = parts[i].Trim().Trim('`').Trim();
                if (text.Length > 0) map[chunk[i].Index] = text;
            }
            return (map, watch.ElapsedMilliseconds);
        }
        catch
        {
            watch.Stop();
            return (map, watch.ElapsedMilliseconds);
        }
    }
}
