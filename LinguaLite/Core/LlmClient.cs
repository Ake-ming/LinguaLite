using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

using System.IO;

namespace LinguaLite.Core;

public sealed class LlmException : Exception
{
    public int StatusCode { get; }
    public LlmException(string message, int statusCode = 0) : base(message) => StatusCode = statusCode;
}

public sealed record ChatRequest
{
    public required ProviderProfile Profile { get; init; }
    public required string Model { get; init; }
    public required string SystemPrompt { get; init; }
    public required string UserText { get; init; }
    public bool Stream { get; init; }
    public double? Temperature { get; init; }
    public double? TopP { get; init; }
    public int TimeoutSeconds { get; init; } = 180;

    /// <summary>可选：一起发给多模态模型的图片。为空时请求体与纯文本翻译完全一致。</summary>
    public ImagePayload? Image { get; init; }

    /// <summary>
    /// 可选：额外合并进请求体的 JSON 对象（推理控制用，例如 {"reasoning_effort":"none"}）。
    /// 为空时请求体与旧版一字不差；解析不了就当没有，不让一个坏参数把翻译搞挂。
    /// </summary>
    public string? ExtraJson { get; init; }
}

/// <summary>
/// 只依赖 BCL 的 OpenAI 兼容 /chat/completions 客户端（支持 SSE 流式）。
/// 不引入任何第三方 SDK，进程内存占用更小。
/// </summary>
public static class LlmClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            MaxConnectionsPerServer = 4,
        };
        // 超时交给每个请求的 CancellationTokenSource 处理（流式可能持续很久）
        return new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    public static string BuildEndpoint(ProviderProfile profile)
    {
        var url = (profile.BaseUrl ?? "").Trim();
        if (url.Length == 0) throw new LlmException("Base URL 为空，请在设置里填写服务商地址");

        while (url.EndsWith("/")) url = url[..^1];

        if (url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return url;

        int v1 = url.IndexOf("/v1", StringComparison.OrdinalIgnoreCase);
        bool endsWithV1 = v1 >= 0 && v1 + 3 == url.Length;
        bool hasV1Segment = v1 >= 0 && (v1 + 3 == url.Length || url[v1 + 3] == '/');

        if (!hasV1Segment) url += "/v1";
        return url + "/chat/completions";
    }

    /// <summary>把 Base URL 换算成模型列表地址：GET {base}/models（OpenAI 兼容的标准接口）。</summary>
    public static string BuildModelsEndpoint(ProviderProfile profile)
    {
        var url = (profile.BaseUrl ?? "").Trim();
        if (url.Length == 0) throw new LlmException("Base URL 为空，请在设置里填写服务商地址");

        while (url.EndsWith("/")) url = url[..^1];
        if (url.EndsWith("/models", StringComparison.OrdinalIgnoreCase)) return url;

        int cut = url.LastIndexOf("/chat/completions", StringComparison.OrdinalIgnoreCase);
        if (cut > 0) url = url[..cut];

        int v1 = url.IndexOf("/v1", StringComparison.OrdinalIgnoreCase);
        bool hasV1Segment = v1 >= 0 && (v1 + 3 == url.Length || url[v1 + 3] == '/');
        if (!hasV1Segment) url += "/v1";

        while (url.EndsWith("/")) url = url[..^1];
        return url + "/models";
    }

    /// <summary>拉取模型列表；失败时抛 LlmException（错误文案与翻译请求一致）。</summary>
    public static async Task<List<string>> ListModelsAsync(ProviderProfile profile, CancellationToken ct)
    {
        var endpoint = BuildModelsEndpoint(profile);

        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        var key = (profile.ApiKey ?? "").Trim();
        if (key.Length > 0) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(25));

        try
        {
            using var resp = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            string body = "";
            try { body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false); } catch { /* 忽略 */ }

            if (!resp.IsSuccessStatusCode)
                throw new LlmException(DescribeError((int)resp.StatusCode, body), (int)resp.StatusCode);

            return ParseModelIds(body);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException($"连接失败：{ex.Message}（{endpoint}）");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LlmException("获取模型列表超时（25 秒）");
        }
    }

    /// <summary>
    /// 给「模型能力探测」用的只读 GET：复用同一个静态 HttpClient（不为探测另建连接池），
    /// 并且吞掉所有异常，只回 (是否成功, HTTP 状态码, 响应体)，绝不抛给调用方。
    /// apiKey 传空串就不带 Authorization（LM Studio 原生接口用不上）。
    /// </summary>
    internal static async Task<(bool Ok, int Status, string Body)> ProbeAsync(
        string endpoint, string apiKey, int timeoutSeconds, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");

            var key = (apiKey ?? "").Trim();
            if (key.Length > 0) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)));

            using var resp = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            string body = "";
            try { body = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false); } catch { /* 忽略 */ }

            return (resp.IsSuccessStatusCode, (int)resp.StatusCode, body);
        }
        catch
        {
            return (false, 0, "");
        }
    }

    /// <summary>兼容 data[] / models[] / 顶层数组 三种常见返回，模型 id 取 id / name / model。</summary>
    private static List<string> ParseModelIds(string body)
    {
        var ids = new List<string>();
        if (string.IsNullOrWhiteSpace(body)) return ids;

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            JsonElement array;
            bool found = false;

            if (root.ValueKind == JsonValueKind.Array) { array = root; found = true; }
            else if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array) { array = data; found = true; }
            else if (root.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array) { array = models; found = true; }
            else if (root.TryGetProperty("data", out var outer) && outer.ValueKind == JsonValueKind.Object
                     && outer.TryGetProperty("models", out var inner) && inner.ValueKind == JsonValueKind.Array) { array = inner; found = true; }
            else array = default;

            if (!found) return ids;

            foreach (var item in array.EnumerateArray())
            {
                string? id = null;
                if (item.ValueKind == JsonValueKind.String) id = item.GetString();
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    foreach (var keyName in new[] { "id", "name", "model", "model_name" })
                    {
                        if (item.TryGetProperty(keyName, out var value) && value.ValueKind == JsonValueKind.String)
                        {
                            id = value.GetString();
                            break;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(id)) continue;
                id = id!.Trim();
                if (id.Length > 200) continue;
                if (!ids.Contains(id, StringComparer.Ordinal)) ids.Add(id);
                if (ids.Count >= 500) break;
            }
        }
        catch
        {
            // 返回不是合法 JSON（例如某些网页版地址）就当作空列表
        }

        return ids;
    }

    private static string BuildBody(ChatRequest r, bool stream)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = r.Model,
            ["messages"] = new object?[]
            {
                new Dictionary<string, object?> { ["role"] = "system", ["content"] = r.SystemPrompt },
                new Dictionary<string, object?> { ["role"] = "user", ["content"] = BuildUserContent(r) },
            },
        };

        if (r.Temperature is double t) payload["temperature"] = Math.Clamp(t, 0d, 2d);
        if (r.TopP is double p) payload["top_p"] = Math.Clamp(p, 0d, 1d);
        if (stream) payload["stream"] = true;

        MergeExtra(payload, r.ExtraJson);

        return JsonSerializer.Serialize(payload);
    }

    /// <summary>
    /// 把推理控制 / 用户手写的额外参数并进请求体。
    /// model、messages、stream 不允许被覆盖：推理参数再怎么配，也不该改到「翻什么、发给谁」。
    /// </summary>
    private static void MergeExtra(Dictionary<string, object?> payload, string? extraJson)
    {
        if (string.IsNullOrWhiteSpace(extraJson)) return;

        try
        {
            using var doc = JsonDocument.Parse(extraJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (property.Name is "model" or "messages" or "stream") continue;
                payload[property.Name] = property.Value.Clone();
            }
        }
        catch (JsonException)
        {
            // 写坏了就当作没写：宁可少一个参数，也不要让整次翻译失败
        }
    }

    /// <summary>
    /// user 消息的内容：没有图片时就是原来那个纯字符串（保证纯文本翻译的请求体一字未变）；
    /// 有图片时换成 OpenAI 多模态数组（文字在前、图片在后，data URL 直接内联）。
    /// </summary>
    private static object BuildUserContent(ChatRequest r)
    {
        if (r.Image is null) return r.UserText;

        return new object?[]
        {
            new Dictionary<string, object?> { ["type"] = "text", ["text"] = r.UserText },
            new Dictionary<string, object?>
            {
                ["type"] = "image_url",
                ["image_url"] = new Dictionary<string, object?> { ["url"] = r.Image.DataUrl },
            },
        };
    }

    private static async Task<HttpResponseMessage> SendAsync(ChatRequest r, bool stream, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(r.Profile));
        request.Headers.TryAddWithoutValidation("Accept", stream ? "text/event-stream, application/json" : "application/json");

        var key = (r.Profile.ApiKey ?? "").Trim();
        if (key.Length > 0) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);

        request.Content = new StringContent(BuildBody(r, stream), new UTF8Encoding(false), "application/json");

        try
        {
            var resp = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                int status = (int)resp.StatusCode;
                string body = "";
                try { body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false); } catch { /* 忽略 */ }
                var detail = DescribeError(status, body);
                resp.Dispose();
                throw new LlmException(detail, status);
            }
            return resp;
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException($"连接失败：{ex.Message}（{BuildEndpoint(r.Profile)}）");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new LlmException($"请求超时（超过 {r.TimeoutSeconds}s）");
        }
    }

    private static string DescribeError(int status, string body)
    {
        body = (body ?? "").Trim();
        if (body.Length > 600) body = body[..600] + "…";

        string message = body;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.String) message = err.GetString() ?? body;
                else if (err.TryGetProperty("message", out var m)) message = m.GetString() ?? body;
            }
        }
        catch { /* 不是 JSON 就直接显示原文 */ }

        return status switch
        {
            401 or 403 => $"鉴权失败（HTTP {status}）：{message}",
            404 => $"模型或地址不存在（HTTP 404）：{message}",
            429 => $"限流（HTTP 429）：{message}",
            >= 500 => $"服务端错误（HTTP {status}）：{message}",
            _ => $"HTTP {status}：{message}",
        };
    }

    /// <summary>一次性返回完整译文。</summary>
    public static async Task<string> CompleteAsync(ChatRequest r, CancellationToken ct)
    {
        using var resp = await SendAsync(r, false, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ExtractFullContent(text);
    }

    /// <summary>流式返回增量文本。</summary>
    public static async IAsyncEnumerable<string> StreamChunksAsync(ChatRequest r, [EnumeratorCancellation] CancellationToken ct)
    {
        using var resp = await SendAsync(r, true, ct).ConfigureAwait(false);
        var mediaType = resp.Content.Headers.ContentType?.MediaType ?? "";

        if (!mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
        {
            // 有些中转即使带 stream=true 也返回普通 JSON，这里兼容处理
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var whole = ExtractFullContent(text);
            if (whole.Length > 0) yield return whole;
            yield break;
        }

        using var reader = new StreamReader(
            await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), new UTF8Encoding(false));

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null) break;
            if (line.Length == 0) continue;
            if (line[0] != 'd' && line[0] != 'D') continue;         // 只处理 data: 行
            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;

            var data = line[5..].Trim();
            if (data.Length == 0) continue;
            if (data == "[DONE]") yield break;

            var piece = ExtractDelta(data);
            if (piece.Length > 0) yield return piece;
        }
    }

    /// <summary>按配置执行翻译；onChunk 用于流式增量刷新界面。</summary>
    public static async Task<string> RunAsync(ChatRequest r, Func<string, Task>? onChunk, CancellationToken ct)
    {
        if (!r.Stream) return await CompleteAsync(r, ct).ConfigureAwait(false);

        var sb = new StringBuilder();
        await foreach (var chunk in StreamChunksAsync(r, ct).ConfigureAwait(false))
        {
            sb.Append(chunk);
            if (onChunk is not null) await onChunk(chunk).ConfigureAwait(false);
        }
        return sb.ToString();
    }

    public static async Task<(bool Ok, string Detail, int LatencyMs)> TestConnectionAsync(
        ProviderProfile profile, string model, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var req = new ChatRequest
            {
                Profile = profile,
                Model = model,
                SystemPrompt = "You are a health check. Reply with exactly: OK",
                UserText = "ping",
                Stream = false,
            };

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(25));

            var text = await CompleteAsync(req, cts.Token).ConfigureAwait(false);
            sw.Stop();
            var preview = (text ?? "").Trim();
            if (preview.Length > 80) preview = preview[..80] + "…";
            return (true, $"可用 · {model} · {sw.ElapsedMilliseconds} ms" + (preview.Length > 0 ? $" · 回应“{preview}”" : ""), (int)sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            return (false, "测试已取消或超时", (int)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, (int)sw.ElapsedMilliseconds);
        }
    }

    private static string ExtractFullContent(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
            {
                foreach (var choice in choices.EnumerateArray())
                {
                    var text = ReadContent(choice, "message") ?? ReadContent(choice, "text");
                    if (!string.IsNullOrEmpty(text)) return text!;
                }
            }

            // 少数服务返回非 OpenAI 形状
            if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                return content.GetString() ?? "";
        }
        catch
        {
            return json.Trim();
        }

        throw new LlmException("响应中没有找到译文内容（可能模型名不对或返回结构不兼容）");
    }

    private static string? ReadContent(JsonElement parent, string property)
    {
        if (!parent.TryGetProperty(property, out var node)) return null;
        if (node.ValueKind == JsonValueKind.String) return node.GetString();
        if (node.TryGetProperty("content", out var content))
        {
            if (content.ValueKind == JsonValueKind.String) return content.GetString();
            if (content.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var part in content.EnumerateArray())
                {
                    if (part.ValueKind == JsonValueKind.String) sb.Append(part.GetString());
                    else if (part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
                }
                return sb.ToString();
            }
        }
        return null;
    }

    private static string ExtractDelta(string data)
    {
        try
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;

            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
            {
                foreach (var choice in choices.EnumerateArray())
                {
                    // reasoning_content（思考过程）不作为译文输出
                    var delta = ReadContent(choice, "delta") ?? ReadContent(choice, "message") ?? ReadContent(choice, "text");
                    if (!string.IsNullOrEmpty(delta)) return delta!;
                }
            }
        }
        catch { /* 单行解析失败就跳过 */ }

        return "";
    }
}
