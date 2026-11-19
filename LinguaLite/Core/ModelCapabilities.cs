using System.Text.Json;

namespace LinguaLite.Core;

/// <summary>模型能不能吃图片。</summary>
public enum VisionSupport
{
    /// <summary>没有证据。界面按「不支持」处理（粘贴图片时走系统 OCR）。</summary>
    Unknown,

    /// <summary>确定支持图片输入。</summary>
    Yes,

    /// <summary>确定不支持图片输入。</summary>
    No,
}

/// <summary>
/// 判断「当前模型能不能吃图片」。三级证据，优先级从高到低：
/// 1. 用户手动覆盖（<see cref="ProviderProfile.VisionOverrides"/>）；
/// 2. 服务端探测缓存（<see cref="ProviderProfile.VisionModels"/>，由 <see cref="DetectAsync"/> 填充）；
/// 3. 模型名启发式（离线、探测失败时也能给个像样的结果）。
/// 都拿不准就返回 <see cref="VisionSupport.Unknown"/>——除了明确的 Yes，界面都当作不支持图片。
/// 本类所有方法都做了兜底，探测失败绝不能把界面搞挂。
/// </summary>
public static class ModelCapabilities
{
    /// <summary>能力缓存上限（与服务商模型列表一致，防止配置文件无限膨胀）。</summary>
    private const int MaxCachedModels = 500;

    /// <summary>LM Studio 原生接口在本机，5 秒足够；连不上就别耽误用户。</summary>
    private const int NativeTimeoutSeconds = 5;

    /// <summary>通用 /models 可能走公网，给宽一点。</summary>
    private const int CompatTimeoutSeconds = 10;

    private const string SourceLmStudio = "LM Studio";
    private const string SourceCompat = "服务端 /models";

    /// <summary>
    /// 最近一次探测的来源（只影响 ToolTip 文案，不参与判定，也不写进配置文件）。
    /// 配置文件里只存「哪些模型支持图片」，来源是会话级的临时信息。
    /// </summary>
    private static readonly Dictionary<string, string> LastSource = new(StringComparer.Ordinal);
    private static readonly object LastSourceLock = new();

    // ---------------------------------------------------------------- 对外判断

    /// <summary>综合判断：手动覆盖 &gt; 服务端探测缓存 &gt; 模型名启发式。</summary>
    public static VisionSupport Vision(AppConfig? config, ProviderProfile? profile, string? model)
    {
        try
        {
            profile ??= config?.ActiveProvider();
            var name = ResolveModel(config, model);
            if (name.Length == 0) return VisionSupport.Unknown;

            var over = GetOverride(profile, name);
            if (over != VisionSupport.Unknown) return over;

            if (InCache(profile, name)) return VisionSupport.Yes;
            if (InTextOnlyCache(profile, name)) return VisionSupport.No;

            return GuessFromName(name);
        }
        catch
        {
            // 判断能力只是锦上添花，出错就当「不知道」，绝不冒泡到界面
            return VisionSupport.Unknown;
        }
    }

    /// <summary>只有明确 Yes 才走多模态请求，其余（含 Unknown）一律走系统 OCR。</summary>
    public static bool SupportsVision(AppConfig? config, ProviderProfile? profile, string? model) =>
        Vision(config, profile, model) == VisionSupport.Yes;

    /// <summary>给能力标签的 ToolTip 用的中文说明（包含判断依据，方便用户理解为什么走了 OCR）。</summary>
    public static string DescribeVision(AppConfig? config, ProviderProfile? profile, string? model)
    {
        try
        {
            profile ??= config?.ActiveProvider();
            var name = ResolveModel(config, model);
            if (name.Length == 0) return "还没有选择模型，无法判断图片能力";

            var over = GetOverride(profile, name);
            if (over == VisionSupport.Yes) return "支持图片输入 · 手动设置";
            if (over == VisionSupport.No) return "不支持图片输入 · 手动设置（粘贴图片会改用系统 OCR）";

            if (InCache(profile, name)) return "支持图片输入 · " + FromSource(SourceLabel(profile));
            if (InTextOnlyCache(profile, name)) return "服务端标注该模型只支持文本输入 · " + FromSource(SourceLabel(profile)) + "（粘贴图片会改用系统 OCR）";

            return GuessFromName(name) switch
            {
                VisionSupport.Yes => "按模型名判断支持图片输入 · " + DetectHint(profile),
                VisionSupport.No => "按模型名判断不支持图片输入（粘贴图片会改用系统 OCR）",
                _ => "没有识别到图片输入能力（粘贴图片会改用系统 OCR）· " + DetectHint(profile),
            };
        }
        catch
        {
            return "图片能力未知（粘贴图片会改用系统 OCR）";
        }
    }

    /// <summary>读手动覆盖；没有设置返回 Unknown。</summary>
    public static VisionSupport GetOverride(ProviderProfile? profile, string? model)
    {
        try
        {
            var name = (model ?? "").Trim();
            var overrides = profile?.VisionOverrides;
            if (name.Length == 0 || overrides is null || overrides.Count == 0) return VisionSupport.Unknown;

            if (overrides.TryGetValue(name, out var yes)) return yes ? VisionSupport.Yes : VisionSupport.No;

            // 配置反序列化后字典会丢掉构造时的比较器，这里再按不区分大小写兜一次
            foreach (var pair in overrides)
            {
                var key = (pair.Key ?? "").Trim();
                if (key.Length > 0 && string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                    return pair.Value ? VisionSupport.Yes : VisionSupport.No;
            }

            return VisionSupport.Unknown;
        }
        catch
        {
            return VisionSupport.Unknown;
        }
    }

    /// <summary>写手动覆盖；传 Unknown 表示删掉这条设置，回退到自动判断。</summary>
    public static void SetOverride(ProviderProfile? profile, string? model, VisionSupport support)
    {
        if (profile is null) return;

        var name = NormalizeModelName(model);
        if (name.Length == 0) return;

        try
        {
            profile.VisionOverrides ??= new(StringComparer.Ordinal);

            // 先清掉同一模型的其它大小写写法，避免一条模型出现两条覆盖
            var stale = profile.VisionOverrides.Keys
                .Where(k => string.Equals((k ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var key in stale) profile.VisionOverrides.Remove(key);

            if (support == VisionSupport.Unknown) return;   // Unknown = 删除手动设置

            profile.VisionOverrides[name] = support == VisionSupport.Yes;
        }
        catch
        {
            // 设置写不进去也不该崩
        }
    }

    // ---------------------------------------------------------------- 服务端探测

    /// <summary>
    /// 探测服务端到底哪些模型支持图片。成功时把结果写进 profile 的缓存字段，并返回一句中文摘要。
    /// 依次尝试：LM Studio 原生接口 → 通用 OpenAI /models；两步都拿不到能力信息就返回 false，
    /// 由模型名启发式接手。任何失败都不抛异常（界面会在拉完模型列表后直接 await 它）。
    /// </summary>
    public static async Task<(bool Found, string Detail)> DetectAsync(ProviderProfile? profile, CancellationToken ct)
    {
        if (profile is null) return (false, "没有服务商配置");

        try
        {
            if (ct.IsCancellationRequested) return (false, "已取消");

            // a. LM Studio 原生接口：type 直接给出 vlm / llm / embeddings，最准
            var native = await TryDetectNativeAsync(profile, ct).ConfigureAwait(false);
            if (native.Found)
            {
                Apply(profile, native.VisionModels, native.TextOnlyModels, SourceLmStudio);
                return (true, native.Detail);
            }

            // 连都连不上就别再试第二步了（同一个 host），省掉一次超时等待
            if (native.Unreachable) return (false, "连不上服务端，没能探测模型能力");

            if (ct.IsCancellationRequested) return (false, "已取消");

            // b. 通用 OpenAI 兼容 /models：有的服务端会带 capabilities / input_modalities
            var compat = await TryDetectCompatAsync(profile, ct).ConfigureAwait(false);
            if (compat.Found)
            {
                Apply(profile, compat.VisionModels, compat.TextOnlyModels, SourceCompat);
                return (true, compat.Detail);
            }

            if (compat.Unreachable) return (false, "连不上服务端，没能探测模型能力");

            // c. 都没有元数据：交给名字启发式，旧缓存保留（下次探测成功再刷新）
            return (false, "服务端没有返回模型能力信息");
        }
        catch (OperationCanceledException)
        {
            return (false, "已取消");
        }
        catch (Exception ex)
        {
            return (false, "探测模型能力失败：" + ex.Message);
        }
    }

    /// <summary>一次探测尝试的结果。<paramref name="Unreachable"/> 表示请求根本没拿到 HTTP 状态（连接失败/超时）。</summary>
    private sealed record Attempt(bool Found, string Detail, List<string> VisionModels, List<string> TextOnlyModels, bool Unreachable)
    {
        public static Attempt Miss(bool unreachable = false) => new(false, "", new List<string>(), new List<string>(), unreachable);
    }

    /// <summary>a. LM Studio 原生接口：GET {origin}/api/v0/models，读 data[].type。</summary>
    private static async Task<Attempt> TryDetectNativeAsync(ProviderProfile profile, CancellationToken ct)
    {
        var origin = OriginOf(profile.BaseUrl);
        if (origin is null) return Attempt.Miss();

        // 这是 LM Studio 自己的接口，故意不带 API Key：别把密钥发给 origin 根路径
        var (ok, status, body) = await LlmClient.ProbeAsync(origin + "/api/v0/models", "", NativeTimeoutSeconds, ct)
            .ConfigureAwait(false);
        if (!ok) return Attempt.Miss(unreachable: status == 0);   // status 0 = 连接失败/超时
        if (string.IsNullOrWhiteSpace(body)) return Attempt.Miss();

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return Attempt.Miss();
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return Attempt.Miss();

            var vision = new List<string>();
            var textOnly = new List<string>();
            var total = 0;
            var withType = 0;

            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                total++;

                var id = ReadString(item, "id");
                var type = (ReadString(item, "type") ?? "").Trim().ToLowerInvariant();
                if (type.Length > 0) withType++;

                if (type == "embeddings") continue;    // 向量模型，不是聊天模型
                if (!IsReasonableId(id)) continue;

                if (type == "vlm") AddDistinct(vision, id);
                else if (type == "llm") AddDistinct(textOnly, id);
            }

            // 一个 type 字段都没有（老版本 LM Studio 或别的服务端）→ 交给下一步
            if (withType == 0) return Attempt.Miss();

            var detail = $"{total} 个模型，其中 {vision.Count} 个支持图片 · {SourceLmStudio}";
            return new Attempt(true, detail, vision, textOnly, false);
        }
        catch
        {
            return Attempt.Miss();
        }
    }

    /// <summary>b. 通用 OpenAI /models：读 capabilities / architecture.input_modalities / input_modalities / modalities / type。</summary>
    private static async Task<Attempt> TryDetectCompatAsync(ProviderProfile profile, CancellationToken ct)
    {
        string endpoint;
        try
        {
            endpoint = LlmClient.BuildModelsEndpoint(profile);
        }
        catch
        {
            return Attempt.Miss();   // Base URL 为空等
        }

        var (ok, status, body) = await LlmClient.ProbeAsync(endpoint, profile.ApiKey, CompatTimeoutSeconds, ct)
            .ConfigureAwait(false);
        if (!ok) return Attempt.Miss(unreachable: status == 0);
        if (string.IsNullOrWhiteSpace(body)) return Attempt.Miss();

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!TryGetModelArray(doc.RootElement, out var array)) return Attempt.Miss();

            var vision = new List<string>();
            var textOnly = new List<string>();
            var total = 0;
            var withMeta = 0;

            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    total++;
                    continue;
                }
                if (item.ValueKind != JsonValueKind.Object) continue;

                total++;

                var id = ReadString(item, "id");
                if (id.Length == 0) id = ReadString(item, "name");

                var verdict = VisionFromMetadata(item);
                if (verdict == VisionSupport.Unknown) continue;   // 这个 item 没有能力字段

                withMeta++;
                if (!IsReasonableId(id)) continue;
                if (verdict == VisionSupport.Yes) AddDistinct(vision, id);
                else AddDistinct(textOnly, id);
            }

            // 只有 id、没有任何能力字段 → 这一步等于没探测到
            if (withMeta == 0) return Attempt.Miss();

            var detail = $"{total} 个模型，其中 {vision.Count} 个支持图片 · {SourceCompat}";
            return new Attempt(true, detail, vision, textOnly, false);
        }
        catch
        {
            return Attempt.Miss();
        }
    }

    /// <summary>从单个模型条目的元数据判断图片能力；没有任何相关字段时返回 Unknown。</summary>
    private static VisionSupport VisionFromMetadata(JsonElement item)
    {
        // 有的服务端直接给 type（vlm / llm）
        var type = (ReadString(item, "type") ?? "").Trim().ToLowerInvariant();
        if (type == "vlm") return VisionSupport.Yes;
        if (type == "llm") return VisionSupport.No;

        // capabilities: ["vision"] / ["text", "image"]
        var caps = ReadStringArray(item, "capabilities");
        if (caps.Count > 0)
            return ContainsAny(caps, "vision", "image") ? VisionSupport.Yes : VisionSupport.No;

        // architecture.input_modalities / input_modalities / modalities: ["text", "image"]
        var modalities = new List<string>();
        if (item.TryGetProperty("architecture", out var arch) && arch.ValueKind == JsonValueKind.Object)
            modalities.AddRange(ReadStringArray(arch, "input_modalities"));
        modalities.AddRange(ReadStringArray(item, "input_modalities"));
        modalities.AddRange(ReadStringArray(item, "modalities"));
        if (modalities.Count > 0)
            return ContainsAny(modalities, "image") ? VisionSupport.Yes : VisionSupport.No;

        return VisionSupport.Unknown;
    }

    /// <summary>把探测结果写进缓存（只在探测成功时覆盖，失败时保留上一次的结果）。</summary>
    private static void Apply(ProviderProfile profile, List<string> visionModels, List<string> textOnlyModels, string source)
    {
        try
        {
            profile.VisionModels = Clean(visionModels);
            profile.TextOnlyModels = Clean(textOnlyModels);
            profile.VisionCheckedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

            lock (LastSourceLock) LastSource[profile.Id ?? ""] = source;
        }
        catch
        {
            // 缓存写不进去不影响本次判断
        }

        static List<string> Clean(List<string>? ids)
        {
            var list = new List<string>();
            if (ids is null) return list;

            foreach (var id in ids)
            {
                if (!IsReasonableId(id)) continue;
                var name = id.Trim();
                if (!list.Contains(name, StringComparer.OrdinalIgnoreCase)) list.Add(name);
                if (list.Count >= MaxCachedModels) break;
            }

            return list;
        }
    }

    // ---------------------------------------------------------------- 模型名启发式

    /// <summary>明确不是多模态的模型名特征（先判这个，避免 gemma-3-embed 之类被误判）。</summary>
    private static readonly string[] NotVisionHints =
    {
        "embed", "whisper", "tts", "rerank", "moderation", "dall-e", "stable-diffusion",
        "deepseek-chat", "deepseek-reasoner", "gpt-3.5", "text-davinci", "o1-mini",
    };

    /// <summary>常见多模态模型名特征。</summary>
    private static readonly string[] VisionHints =
    {
        "-vl", "vl-", "vision", "llava", "minicpm-v", "internvl", "pixtral", "moondream",
        "idefics", "smolvlm", "gpt-4o", "gpt-4.1", "gpt-5", "claude-3", "claude-4",
        "claude-sonnet", "gemini", "glm-4v", "glm-4.5v", "llama-3.2-vision", "llama-4",
        "mistral-small-3", "phi-3.5-vision", "phi-4-multimodal", "gemma-3", "gemma-4",
    };

    /// <summary>按模型名猜（不区分大小写，先判「明确不支持」）。</summary>
    private static VisionSupport GuessFromName(string model)
    {
        if (model.Length == 0) return VisionSupport.Unknown;

        var lower = model.ToLowerInvariant();
        foreach (var hint in NotVisionHints)
            if (lower.Contains(hint, StringComparison.Ordinal)) return VisionSupport.No;

        foreach (var hint in VisionHints)
            if (lower.Contains(hint, StringComparison.Ordinal)) return VisionSupport.Yes;

        return VisionSupport.Unknown;
    }

    // ---------------------------------------------------------------- 小工具

    /// <summary>模型名没传就看当前选中的模型。</summary>
    private static string ResolveModel(AppConfig? config, string? model)
    {
        var name = (model ?? "").Trim();
        if (name.Length == 0) name = (config?.ActiveModel ?? "").Trim();
        return name;
    }

    /// <summary>模型 id 的合法长度（超长的不认识，也不往配置里写）。</summary>
    private static bool IsReasonableId(string? id) => !string.IsNullOrWhiteSpace(id) && id!.Trim().Length <= 200;

    private static string NormalizeModelName(string? model)
    {
        var name = (model ?? "").Trim();
        if (name.Length == 0 || name.Length > 200) return "";
        return name;
    }

    /// <summary>服务端探测缓存里有没有这个模型（不区分大小写）。</summary>
    private static bool InCache(ProviderProfile? profile, string model)
    {
        var list = profile?.VisionModels;
        if (list is null || list.Count == 0) return false;

        foreach (var id in list)
            if (string.Equals((id ?? "").Trim(), model, StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }

    /// <summary>服务端明确标注只支持文本的模型（不区分大小写）。</summary>
    private static bool InTextOnlyCache(ProviderProfile? profile, string model)
    {
        var list = profile?.TextOnlyModels;
        if (list is null || list.Count == 0) return false;

        foreach (var id in list)
            if (string.Equals((id ?? "").Trim(), model, StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }

    private static string SourceLabel(ProviderProfile? profile)
    {
        var id = profile?.Id ?? "";
        if (id.Length > 0)
        {
            lock (LastSourceLock)
                if (LastSource.TryGetValue(id, out var source)) return source;
        }
        return "服务端能力探测";
    }

    /// <summary>拼「来自 …」：拉丁字母来源留个空格（来自 LM Studio），中文来源不加（来自服务端 /models）。</summary>
    private static string FromSource(string source) =>
        source.Length > 0 && char.IsAsciiLetter(source[0]) ? "来自 " + source : "来自" + source;

    /// <summary>ToolTip 里那句「为什么没探测到」。</summary>
    private static string DetectHint(ProviderProfile? profile)
    {
        var at = (profile?.VisionCheckedAt ?? "").Trim();
        return at.Length == 0 ? "还没有探测过服务端" : $"服务端 {at} 探测时没有标注它";
    }

    /// <summary>从 BaseUrl 推出 origin（scheme://host:port），LM Studio 原生接口挂在 origin 根上。</summary>
    private static string? OriginOf(string? baseUrl)
    {
        var url = (baseUrl ?? "").Trim();
        if (url.Length == 0) return null;

        // 用户可能只填了 127.0.0.1:1234，本机 LM Studio 默认是 http
        if (!url.Contains("://", StringComparison.Ordinal)) url = "http://" + url;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (string.IsNullOrWhiteSpace(uri.Host)) return null;

        var port = uri.IsDefaultPort ? "" : ":" + uri.Port;
        return uri.Scheme + "://" + uri.Host + port;
    }

    /// <summary>兼容 data[] / models[] / 顶层数组 / data.models[] 四种返回。</summary>
    private static bool TryGetModelArray(JsonElement root, out JsonElement array)
    {
        array = default;

        if (root.ValueKind == JsonValueKind.Array) { array = root; return true; }

        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("data", out var data))
            {
                if (data.ValueKind == JsonValueKind.Array) { array = data; return true; }
                if (data.ValueKind == JsonValueKind.Object
                    && data.TryGetProperty("models", out var inner)
                    && inner.ValueKind == JsonValueKind.Array) { array = inner; return true; }
            }

            if (root.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                array = models;
                return true;
            }
        }

        return false;
    }

    private static string ReadString(JsonElement parent, string property)
    {
        if (parent.ValueKind != JsonValueKind.Object) return "";
        if (!parent.TryGetProperty(property, out var node) || node.ValueKind != JsonValueKind.String) return "";
        return (node.GetString() ?? "").Trim();
    }

    /// <summary>读形如 ["text","image"] 的字符串数组（也兼容 [{"type":"image"}]）。</summary>
    private static List<string> ReadStringArray(JsonElement parent, string property)
    {
        var values = new List<string>();
        if (parent.ValueKind != JsonValueKind.Object) return values;
        if (!parent.TryGetProperty(property, out var node) || node.ValueKind != JsonValueKind.Array) return values;

        foreach (var item in node.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var text = (item.GetString() ?? "").Trim();
                if (text.Length > 0) values.Add(text);
            }
            else if (item.ValueKind == JsonValueKind.Object)
            {
                var text = ReadString(item, "type");
                if (text.Length == 0) text = ReadString(item, "name");
                if (text.Length > 0) values.Add(text);
            }
        }

        return values;
    }

    private static bool ContainsAny(List<string> values, params string[] needles)
    {
        foreach (var value in values)
            foreach (var needle in needles)
                if (value.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    return true;

        return false;
    }

    private static void AddDistinct(List<string> list, string id)
    {
        var name = (id ?? "").Trim();
        if (name.Length == 0 || name.Length > 200) return;
        if (!list.Contains(name, StringComparer.OrdinalIgnoreCase)) list.Add(name);
    }
}
