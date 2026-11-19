using System.Text.Json;
using System.Text.Json.Nodes;

namespace LinguaLite.Core;

/// <summary>
/// 翻译请求里「要不要先思考」的档位。
/// 翻译是确定性的文本搬运，推理只会让首字更慢、token 更贵，所以默认是不发任何推理字段。
/// </summary>
public enum ReasoningLevel
{
    /// <summary>不发任何推理相关字段：请求体与旧版完全一致（默认）。</summary>
    Off = 0,

    /// <summary>明确要求服务端关闭推理。</summary>
    Disabled = 1,

    /// <summary>尽量少思考。</summary>
    Minimal = 2,

    Low = 3,
    Medium = 4,
    High = 5,
}

/// <summary>
/// 各家 OpenAI 兼容接口控制推理的字段写法不一样（reasoning_effort / thinking / enable_thinking / reasoning），
/// 这里按服务商和模型名自动挑一种，见 <see cref="ReasoningControl.Detect"/>。
/// </summary>
public enum ReasoningStyle
{
    /// <summary>OpenAI / Azure / 大多数中转：reasoning_effort = none/minimal/low/medium/high。</summary>
    OpenAI = 0,

    /// <summary>DeepSeek、智谱 GLM：thinking.type = enabled/disabled（DeepSeek 还认 reasoning_effort）。</summary>
    Thinking = 1,

    /// <summary>OpenRouter：reasoning.enabled / reasoning.effort。</summary>
    OpenRouter = 2,

    /// <summary>通义千问 / vLLM 上的 Qwen3：enable_thinking = true/false。</summary>
    Qwen = 3,
}

/// <summary>
/// 把「推理档位」翻译成真正要发出去的 JSON 字段，并给出一串降级候选，供上层在服务端不认参数时依次重试。
/// 只做纯函数计算，不碰界面、不发请求。
/// </summary>
public static class ReasoningControl
{
    /// <summary>设置面板与主界面胶囊共用的顺序（下标就是枚举值）。</summary>
    public static readonly ReasoningLevel[] Levels =
    {
        ReasoningLevel.Off, ReasoningLevel.Disabled, ReasoningLevel.Minimal,
        ReasoningLevel.Low, ReasoningLevel.Medium, ReasoningLevel.High,
    };

    public static string Label(ReasoningLevel level) => level switch
    {
        ReasoningLevel.Disabled => "关闭",
        ReasoningLevel.Minimal => "最低",
        ReasoningLevel.Low => "低",
        ReasoningLevel.Medium => "中",
        ReasoningLevel.High => "高",
        _ => "默认",
    };

    /// <summary>一句话说明，用在设置面板的选择器下面和主界面胶囊的提示里。</summary>
    public static string Hint(ReasoningLevel level) => level switch
    {
        ReasoningLevel.Disabled => "要求服务端别思考；服务商不支持时会自动退回普通请求",
        ReasoningLevel.Minimal => "尽量少思考（OpenAI 的 minimal 档）",
        ReasoningLevel.Low => "少量思考，翻译一般用不到",
        ReasoningLevel.Medium => "中档思考，明显更慢更贵",
        ReasoningLevel.High => "高档思考，最慢最贵，翻译不需要",
        _ => "不发任何推理字段，请求体和旧版一样",
    };

    public static string StyleName(ReasoningStyle style) => style switch
    {
        ReasoningStyle.Thinking => "thinking 开关",
        ReasoningStyle.OpenRouter => "reasoning 字段",
        ReasoningStyle.Qwen => "enable_thinking",
        _ => "reasoning_effort",
    };

    /// <summary>按 Base URL 和模型名猜这个服务用哪种写法（猜错了有降级重试兜着）。</summary>
    public static ReasoningStyle Detect(string? model, string? baseUrl)
    {
        string m = (model ?? "").Trim().ToLowerInvariant();
        string u = (baseUrl ?? "").Trim().ToLowerInvariant();

        // 先看地址：同一个中转后面挂什么模型，写法由中转决定
        if (u.Contains("openrouter.ai")) return ReasoningStyle.OpenRouter;
        if (u.Contains("deepseek")) return ReasoningStyle.Thinking;
        if (u.Contains("bigmodel.cn") || u.Contains("zhipu")) return ReasoningStyle.Thinking;
        if (u.Contains("dashscope") || u.Contains("aliyuncs.com")) return ReasoningStyle.Qwen;

        // 再看模型名
        if (m.Contains("deepseek")) return ReasoningStyle.Thinking;
        if (m.Contains("glm") || m.Contains("chatglm")) return ReasoningStyle.Thinking;
        if (m.Contains("qwen") || m.Contains("qwq") || m.Contains("tongyi")) return ReasoningStyle.Qwen;

        // 兜底用最通用的 reasoning_effort（OpenAI / Azure / 多数中转都认）
        return ReasoningStyle.OpenAI;
    }

    /// <summary>这个模型的推理关不掉时的一句话提醒；没有提示就返回 null。</summary>
    public static string? Note(string? model)
    {
        string m = (model ?? "").Trim().ToLowerInvariant();
        if (m.Length == 0) return null;

        if (m.Contains("deepseek-reasoner")) return "deepseek-reasoner 始终会思考；想快一点请换一个非推理模型。";
        if (m.Contains("glm-5.3")) return "GLM-5.3 系列强制思考，关不掉；可以用档位降低强度。";
        if (m.StartsWith("o1-preview") || m.StartsWith("o1-mini")) return "o1-preview / o1-mini 没有关闭推理的开关。";
        if (m.Contains("qwq")) return "QwQ 本身是推理模型，开关对它没有效果。";
        return null;
    }

    /// <summary>
    /// 生成这次请求要带的推理参数字符串，返回候选列表（第一个是首选）。
    /// 列表最后一个永远是 null（什么参数都不带 = 旧行为），所以推理参数被服务端拒绝也不会把翻译搞挂。
    /// </summary>
    public static IReadOnlyList<string?> Plan(ReasoningLevel level, string? model, string? baseUrl, string? extraJson)
    {
        var plan = new List<string?>();

        void Add(string? candidate)
        {
            foreach (var existing in plan)
                if (string.Equals(existing, candidate, StringComparison.Ordinal)) return;
            plan.Add(candidate);
        }

        string extra = (extraJson ?? "").Trim();

        if (level != ReasoningLevel.Off)
        {
            var style = Detect(model, baseUrl);
            Add(Merge(Build(style, level), extra));

            // 首选写法被拒时退一步：OpenAI 的 none → minimal；thinking + reasoning_effort → 只留开关
            Add(Merge(Downgrade(style, level), extra));
        }
        else if (extra.Length > 0)
        {
            // 档位是「默认」时不替用户发推理字段，但他自己写的额外参数照发
            Add(extra);
        }

        Add(null);
        return plan;
    }

    /// <summary>用户手写的额外参数是不是一个合法的 JSON 对象（空串算合法）。</summary>
    public static bool IsValidObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return true;
        try
        {
            return JsonNode.Parse(json) is JsonObject;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>首选写法。</summary>
    private static string? Build(ReasoningStyle style, ReasoningLevel level) => style switch
    {
        ReasoningStyle.OpenAI => level switch
        {
            ReasoningLevel.Disabled => """{"reasoning_effort":"none"}""",
            ReasoningLevel.Minimal => """{"reasoning_effort":"minimal"}""",
            ReasoningLevel.Low => """{"reasoning_effort":"low"}""",
            ReasoningLevel.Medium => """{"reasoning_effort":"medium"}""",
            ReasoningLevel.High => """{"reasoning_effort":"high"}""",
            _ => null,
        },

        ReasoningStyle.Thinking => level switch
        {
            ReasoningLevel.Disabled => """{"thinking":{"type":"disabled"}}""",
            // DeepSeek 的档位映射：minimal/low → low，medium/high → high
            ReasoningLevel.Minimal or ReasoningLevel.Low
                => """{"thinking":{"type":"enabled"},"reasoning_effort":"low"}""",
            ReasoningLevel.Medium or ReasoningLevel.High
                => """{"thinking":{"type":"enabled"},"reasoning_effort":"high"}""",
            _ => null,
        },

        ReasoningStyle.OpenRouter => level switch
        {
            ReasoningLevel.Disabled => """{"reasoning":{"enabled":false}}""",
            ReasoningLevel.Minimal => """{"reasoning":{"effort":"minimal"}}""",
            ReasoningLevel.Low => """{"reasoning":{"effort":"low"}}""",
            ReasoningLevel.Medium => """{"reasoning":{"effort":"medium"}}""",
            ReasoningLevel.High => """{"reasoning":{"effort":"high"}}""",
            _ => null,
        },

        // 通义千问 / Qwen3 只认开关：档位退化成「开」
        ReasoningStyle.Qwen => level switch
        {
            ReasoningLevel.Disabled => """{"enable_thinking":false}""",
            ReasoningLevel.Off => null,
            _ => """{"enable_thinking":true}""",
        },

        _ => null,
    };

    /// <summary>首选写法被服务端拒掉后的退让版本（null = 只保留用户自己的额外参数）。</summary>
    private static string? Downgrade(ReasoningStyle style, ReasoningLevel level) => (style, level) switch
    {
        // gpt-5 之前的老推理模型不认 none，退到 minimal 至少还能少思考
        (ReasoningStyle.OpenAI, ReasoningLevel.Disabled) => """{"reasoning_effort":"minimal"}""",

        // GLM-4.6 之类不认 reasoning_effort，只保留 thinking 开关
        (ReasoningStyle.Thinking, ReasoningLevel.Disabled) => null,
        (ReasoningStyle.Thinking, _) => """{"thinking":{"type":"enabled"}}""",

        _ => null,
    };

    /// <summary>把生成字段和用户手写字段合成一个 JSON 对象（手写的覆盖生成的同名字段）。</summary>
    private static string? Merge(string? generated, string custom)
    {
        bool hasGenerated = !string.IsNullOrWhiteSpace(generated);
        bool hasCustom = custom.Length > 0;
        if (!hasGenerated && !hasCustom) return null;
        if (!hasCustom) return generated!.Trim();
        if (!hasGenerated) return custom;

        try
        {
            if (JsonNode.Parse(generated!) is not JsonObject merged) return custom;
            if (JsonNode.Parse(custom) is not JsonObject extra) return generated!.Trim();

            foreach (var pair in extra)
                merged[pair.Key] = pair.Value?.DeepClone();

            return merged.ToJsonString();
        }
        catch (JsonException)
        {
            // 手写的那份写坏了就只用自动生成的，坏参数不该让翻译失败
            return hasGenerated ? generated!.Trim() : null;
        }
    }
}
