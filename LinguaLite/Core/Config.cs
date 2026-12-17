using System.Text.Encodings.Web;
using System.Text.Json;

using System.IO;

namespace LinguaLite.Core;

/// <summary>一个 OpenAI 兼容的服务商配置（Base URL + Key + 模型列表）。</summary>
public sealed class ProviderProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public string Name { get; set; } = "新的服务商";

    /// <summary>支持写成 https://api.xxx.com 、https://api.xxx.com/v1 或完整的 /chat/completions 地址。</summary>
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";

    public string ApiKey { get; set; } = "";

    /// <summary>启用的模型（出现在右上角模型选择里，只有这些能翻译）。</summary>
    public List<string> Models { get; set; } = new();

    /// <summary>从服务商 GET /models 拉到的完整列表，只是缓存，用来做启用/停用选择。</summary>
    public List<string> FetchedModels { get; set; } = new();

    /// <summary>上次拉取模型列表的时间（本地时间文本，仅用于界面显示）。</summary>
    public string ModelsFetchedAt { get; set; } = "";

    /// <summary>服务端探测到支持图片输入的模型 id（能力探测的缓存，只在探测成功时刷新）。</summary>
    public List<string> VisionModels { get; set; } = new();

    /// <summary>服务端明确标注「只吃文本」的模型 id（同样是探测缓存，用来把「?」变成「✗」）。</summary>
    public List<string> TextOnlyModels { get; set; } = new();

    /// <summary>手动覆盖「这个模型能不能吃图片」：true=支持，false=不支持；没有条目就按自动判断。</summary>
    public Dictionary<string, bool> VisionOverrides { get; set; } = new(StringComparer.Ordinal);

    /// <summary>上次探测模型能力的时间（本地时间文本，仅用于界面显示）。</summary>
    public string VisionCheckedAt { get; set; } = "";

    public ProviderProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        BaseUrl = BaseUrl,
        ApiKey = ApiKey,
        Models = new List<string>(Models),
        FetchedModels = new List<string>(FetchedModels),
        ModelsFetchedAt = ModelsFetchedAt,
        VisionModels = new List<string>(VisionModels ?? new List<string>()),
        TextOnlyModels = new List<string>(TextOnlyModels ?? new List<string>()),
        VisionOverrides = VisionOverrides is null
            ? new Dictionary<string, bool>(StringComparer.Ordinal)
            : new Dictionary<string, bool>(VisionOverrides, StringComparer.Ordinal),
        VisionCheckedAt = VisionCheckedAt ?? "",
    };
}

public sealed class TranslateOptions
{
    public const string DefaultSystemPrompt =
        """
        You are a professional translation engine. Translate the user's text into {{target_lang}} ({{target_name}}).

        Rules:
        1. Preserve the original structure, line breaks, markdown, code blocks, numbers and inline code.
        2. Output ONLY the translation. No explanation, no note, no quotation marks around the whole text.
        3. Keep proper nouns, code identifiers, URLs and API names unchanged unless a widely accepted localisation exists.
        4. If the source is already in {{target_name}}, translate it into the other natural language (default: Chinese) instead of repeating it.
        5. Do not mention that you are an AI model.
        """;

    public bool AutoDetect { get; set; } = true;
    public bool Bidirectional { get; set; }
    public bool Stream { get; set; } = true;
    public bool AutoCopy { get; set; }

    /// <summary>
    /// 「按原图排版」的图片翻译相关配置：图片翻译时是否把译文渲染成 Markdown 富文本（默认关闭，纯文本更稳）。
    /// </summary>
    public bool MarkdownPreview { get; set; }

    /// <summary>
    /// 图片翻译时「按原图排版」：先用系统 OCR 取文字框，批量翻译后擦掉原文、把译文写回原来的位置。
    /// 默认关闭——开启后图片不再直接发给模型，改用「OCR + 文本翻译」的链路。
    /// </summary>
    public bool LayoutImage { get; set; }

    public bool UseTemperature { get; set; }
    public double Temperature { get; set; } = 0.2;

    public bool UseTopP { get; set; }
    public double TopP { get; set; } = 0.9;

    /// <summary>
    /// 推理档位：默认 Off = 一个推理字段都不发（请求体与旧版一致）。
    /// 翻译不需要思考，关掉能让首字快很多、也省推理 token。
    /// </summary>
    public ReasoningLevel ReasoningLevel { get; set; } = ReasoningLevel.Off;

    /// <summary>
    /// 手写并合并进请求体的额外 JSON（例如 {"enable_thinking": false}），
    /// 用来适配自动识别不了的服务商；同名字段会覆盖程序自动生成的推理字段。
    /// </summary>
    public string ReasoningExtraJson { get; set; } = "";

    public string SystemPrompt { get; set; } = DefaultSystemPrompt;

    public bool KeepHistory { get; set; } = true;

    /// <summary>单次请求的总超时（秒）。</summary>
    public int TimeoutSeconds { get; set; } = 180;

    public string BuildSystemPrompt(string targetLangCode, string targetLangName)
    {
        var tpl = string.IsNullOrWhiteSpace(SystemPrompt) ? DefaultSystemPrompt : SystemPrompt;
        return tpl
            .Replace("{{target_lang}}", targetLangCode)
            .Replace("{{target_name}}", targetLangName);
    }
}

public sealed class AppConfig
{
    public int Version { get; set; } = 1;
    public List<ProviderProfile> Providers { get; set; } = new();
    public string ActiveProviderId { get; set; } = "";
    public string ActiveModel { get; set; } = "";
    public string TargetLanguage { get; set; } = Languages.ZhCN;

    /// <summary>主题强调色的 id（green / blue / violet / teal / orange / rose / slate）。认不出来时用默认绿。</summary>
    public string ThemeAccent { get; set; } = "green";

    public TranslateOptions Options { get; set; } = new();

    public ProviderProfile? ActiveProvider()
    {
        if (Providers.Count == 0) return null;
        var p = Providers.FirstOrDefault(x => x.Id == ActiveProviderId);
        return p ?? Providers[0];
    }

    public bool HasUsableModel()
    {
        var p = ActiveProvider();
        return p is not null && !string.IsNullOrWhiteSpace(p.Models.FirstOrDefault()) && !string.IsNullOrWhiteSpace(p.BaseUrl);
    }

    public List<(ProviderProfile Profile, string Model)> AllModels()
    {
        var list = new List<(ProviderProfile, string)>();
        foreach (var p in Providers)
            foreach (var m in p.Models)
                if (!string.IsNullOrWhiteSpace(m))
                    list.Add((p, m.Trim()));
        return list;
    }
}

public static class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AppConfig Load()
    {
        var path = AppPaths.ConfigFile;
        try
        {
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var cfg = JsonSerializer.Deserialize<AppConfig>(text, JsonOptions);
                    if (cfg is not null)
                    {
                        Normalize(cfg);
                        return cfg;
                    }
                }
            }
        }
        catch
        {
            // 配置损坏时不崩溃，用默认配置并在界面提示
        }

        var fresh = new AppConfig();
        TrySave(fresh);
        return fresh;
    }

    public static bool TrySave(AppConfig cfg)
    {
        try
        {
            Normalize(cfg);
            var path = AppPaths.ConfigFile;
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, JsonOptions));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void Normalize(AppConfig cfg)
    {
        cfg.Providers ??= new();
        foreach (var p in cfg.Providers)
        {
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString("n");
            p.Models ??= new();
            p.Models.RemoveAll(string.IsNullOrWhiteSpace);
            p.FetchedModels ??= new();
            p.FetchedModels.RemoveAll(string.IsNullOrWhiteSpace);
            p.ModelsFetchedAt ??= "";
            if (p.FetchedModels.Count > 500) p.FetchedModels.RemoveRange(500, p.FetchedModels.Count - 500);
            p.Name = string.IsNullOrWhiteSpace(p.Name) ? "未命名服务商" : p.Name.Trim();
            p.BaseUrl = (p.BaseUrl ?? "").Trim();

            // 视觉能力缓存：去空串、去重（不区分大小写）、上限 500
            p.VisionModels ??= new();
            p.VisionModels = p.VisionModels
                .Where(m => !string.IsNullOrWhiteSpace(m) && m.Trim().Length <= 200)
                .Select(m => m.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(500)
                .ToList();

            p.TextOnlyModels ??= new();
            p.TextOnlyModels = p.TextOnlyModels
                .Where(m => !string.IsNullOrWhiteSpace(m) && m.Trim().Length <= 200)
                .Select(m => m.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(500)
                .ToList();

            // 手动覆盖：key 去空白、超长的丢掉（模型名不会那么长）
            var overrides = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (p.VisionOverrides is not null)
            {
                foreach (var pair in p.VisionOverrides)
                {
                    var key = (pair.Key ?? "").Trim();
                    if (key.Length == 0 || key.Length > 200) continue;
                    overrides[key] = pair.Value;
                }
            }
            p.VisionOverrides = overrides;
            p.VisionCheckedAt = (p.VisionCheckedAt ?? "").Trim();
        }

        if (cfg.Providers.Count > 0 && cfg.Providers.All(p => p.Id != cfg.ActiveProviderId))
            cfg.ActiveProviderId = cfg.Providers[0].Id;

        cfg.Options ??= new();
        if (string.IsNullOrWhiteSpace(cfg.TargetLanguage)) cfg.TargetLanguage = Languages.ZhCN;
        if (Languages.Find(cfg.TargetLanguage) is null) cfg.TargetLanguage = Languages.ZhCN;

        // 主题色：只做基本清理，认不出来的 id 由 Theme.Find 退回默认绿
        cfg.ThemeAccent = (cfg.ThemeAccent ?? "").Trim();
        if (cfg.ThemeAccent.Length > 32) cfg.ThemeAccent = cfg.ThemeAccent[..32];
        if (cfg.ThemeAccent.Length == 0) cfg.ThemeAccent = "green";

        // 推理档位：手改配置文件写了个不存在的数字时退回「默认」，不让整份配置作废
        if (!Enum.IsDefined(cfg.Options.ReasoningLevel)) cfg.Options.ReasoningLevel = ReasoningLevel.Off;
        cfg.Options.ReasoningExtraJson = (cfg.Options.ReasoningExtraJson ?? "").Trim();
        if (cfg.Options.ReasoningExtraJson.Length > 2000)
            cfg.Options.ReasoningExtraJson = cfg.Options.ReasoningExtraJson[..2000];

        var models = cfg.AllModels();
        if (string.IsNullOrWhiteSpace(cfg.ActiveModel) || models.All(m => m.Model != cfg.ActiveModel))
            cfg.ActiveModel = models.Count > 0 ? models[0].Item2 : "";
    }
}
