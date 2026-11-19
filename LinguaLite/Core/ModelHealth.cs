namespace LinguaLite.Core;

/// <summary>模型服务的健康状态（顶部那颗小圆点用的就是它）。</summary>
public enum HealthLevel
{
    /// <summary>还没调用过 / 没有配置：灰色。</summary>
    Unknown,
    /// <summary>正在请求，等待首个字：蓝色（呼吸）。</summary>
    Checking,
    /// <summary>正常：绿色。</summary>
    Healthy,
    /// <summary>偏慢 / 流式输出卡顿：黄色。</summary>
    Slow,
    /// <summary>服务失效（网络、鉴权、5xx、超时）：红色。</summary>
    Error,
}

/// <summary>一次调用的结果快照，用于「模型状态」面板里的最近记录。</summary>
public sealed class HealthSample
{
    public DateTime At { get; init; }
    public HealthLevel Level { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public long FirstTokenMs { get; init; }
    public long TotalMs { get; init; }
    public int Stalls { get; init; }
    public string Model { get; init; } = "";

    public bool Ok => Level is HealthLevel.Healthy or HealthLevel.Slow;
}

/// <summary>
/// 被动健康检测：不额外发请求，完全根据真实的翻译请求算出来。
/// 首字太慢、流式输出长时间没有新增内容 → 黄色；请求失败 → 红色；正常 → 绿色。
/// 本机 / 局域网模型（127.x、192.168.x…）冷启动要读几 GB 权重，首字阈值放宽到 15 秒，
/// 而且超过这个时间直接判红（不是慢，是根本没起来），不再给黄灯。
/// </summary>
public sealed class ModelHealth
{
    public const int RecentLimit = 8;

    /// <summary>公网服务：首个字超过这个时间算「慢」。</summary>
    public const double SlowFirstTokenMs = 6000;
    /// <summary>本地/局域网模型：冷启动可能十几秒，给足加载时间，超过就判失败。</summary>
    public const double LocalFirstTokenMs = 15000;
    /// <summary>非流式请求整段等待的公网超时。</summary>
    public const double SlowResponseMs = 20000;
    /// <summary>非流式请求整段等待的本地超时。</summary>
    public const double LocalResponseMs = 30000;
    /// <summary>流式输出停顿：公网 3 秒。</summary>
    public const double StallMs = 3000;
    /// <summary>流式输出停顿：本地（GPU/CPU 推理偶尔会憋一会儿）8 秒。</summary>
    public const double LocalStallMs = 8000;
    /// <summary>输出速度低于这个值算「慢」（只在输出足够长时才判定）。</summary>
    public const double MinCharsPerSecond = 3;

    private readonly List<HealthSample> _recent = new();
    private int _stallEpisodes;
    private bool _stallOpen;

    public HealthLevel Level { get; private set; } = HealthLevel.Unknown;
    public string Title { get; private set; } = "模型状态未知";
    public string Detail { get; private set; } = "还没有调用过模型。点一下可以立即检测。";

    public string Provider { get; private set; } = "";
    public string Model { get; private set; } = "";

    /// <summary>当前服务是不是本机 / 局域网（决定用哪套阈值）。</summary>
    public bool IsLocalTarget { get; private set; }

    public DateTime? LastCallAt { get; private set; }
    public long LastFirstTokenMs { get; private set; }
    public long LastTotalMs { get; private set; }
    public int LastStalls { get; private set; }

    // ---- 当前目标适用的阈值（界面文案、采样逻辑都读这几个）

    public double FirstTokenLimitMs => IsLocalTarget ? LocalFirstTokenMs : SlowFirstTokenMs;
    public double ResponseLimitMs => IsLocalTarget ? LocalResponseMs : SlowResponseMs;
    public double StallLimitMs => IsLocalTarget ? LocalStallMs : StallMs;

    /// <summary>给「模型状态」面板用的一句判定规则说明。</summary>
    public string ThresholdSummary =>
        $"判定规则：首个字超过 {Seconds(FirstTokenLimitMs)} 秒、流式停顿超过 {Seconds(StallLimitMs)} 秒、输出低于 3 字/秒，记为「偏慢」；"
        + (IsLocalTarget
            ? $"本机/局域网模型首字超过 {Seconds(FirstTokenLimitMs)} 秒直接判「不可用」（留足冷启动时间）。"
            : "请求失败或超时记为「不可用」。");

    private static string Seconds(double ms) => (ms / 1000.0).ToString(ms % 1000 == 0 ? "0" : "0.#");

    /// <summary>本次请求里已经发生的停顿次数（流式输出中途断断续续）。</summary>
    public int StallEpisodes => _stallEpisodes;

    public IReadOnlyList<HealthSample> Recent => _recent;

    /// <summary>状态变化时触发（在 UI 线程上被调用）。</summary>
    public event EventHandler? Changed;

    public string Tooltip => $"模型状态：{Title} · {Detail}（点击查看）";

    public static string LevelText(HealthLevel level) => level switch
    {
        HealthLevel.Healthy => "正常",
        HealthLevel.Slow => "偏慢",
        HealthLevel.Error => "不可用",
        HealthLevel.Checking => "检测中",
        _ => "未知",
    };

    public static string FormatMs(long ms)
    {
        if (ms <= 0) return "—";
        if (ms < 1000) return $"{ms} ms";
        return $"{ms / 1000.0:0.0} s";
    }

    // ---------------------------------------------------------------- 状态迁移

    /// <summary>切换服务 / 模型后重新开始统计（不会覆盖正在进行的检测）。</summary>
    public void SyncTarget(string providerName, string model, bool isLocal = false)
    {
        providerName ??= "";
        model ??= "";
        if (Provider == providerName && Model == model && IsLocalTarget == isLocal) return;

        Provider = providerName;
        Model = model;
        IsLocalTarget = isLocal;
        LastFirstTokenMs = 0;
        LastTotalMs = 0;
        LastStalls = 0;
        LastCallAt = null;
        ResetStallTracking();

        if (Level == HealthLevel.Checking) return;   // 正在检测就不打断它

        if (model.Length == 0)
            Set(HealthLevel.Unknown, "没有选择模型", "在「翻译设置」里启用模型后才能看到状态。");
        else
            Set(HealthLevel.Unknown, "模型状态未知", $"还没有调用过 {model}。点一下可以立即检测。");
    }

    private void ResetStallTracking()
    {
        _stallEpisodes = 0;
        _stallOpen = false;
    }

    /// <summary>没有配置任何可用模型。</summary>
    public void MarkUnconfigured()
    {
        if (Level == HealthLevel.Checking) return;
        Set(HealthLevel.Unknown, "没有可用的模型",
            "在「翻译设置」里填 Base URL 和 API Key，再启用至少一个模型。");
    }

    /// <summary>一次请求开始。</summary>
    public void Begin(string providerName, string model, bool isLocal = false)
    {
        Provider = providerName ?? "";
        Model = model ?? "";
        IsLocalTarget = isLocal;
        LastCallAt = DateTime.Now;
        LastFirstTokenMs = 0;
        LastTotalMs = 0;
        LastStalls = 0;
        ResetStallTracking();
        Set(HealthLevel.Checking, "正在请求…", $"正在请求 {Model}…");
    }

    /// <summary>还在等首字 / 等响应（每 400 ms 调一次，只更新文字）。</summary>
    public void Waiting(long elapsedMs, bool streaming)
    {
        if (Level != HealthLevel.Checking && Level != HealthLevel.Slow) return;
        if (Level == HealthLevel.Slow) return;   // 已经判定为慢了就别退回「等待」
        Detail = streaming
            ? $"等待首个字… 已 {FormatMs(elapsedMs)}"
            : $"等待响应… 已 {FormatMs(elapsedMs)}";
        Raise();
    }

    /// <summary>
    /// 等到超过首字阈值还没出字。
    /// 公网服务：只是慢 → 黄灯；本机/局域网模型：冷启动给了 15 秒还不起来 → 直接红灯，不再黄灯。
    /// </summary>
    public void FirstTokenTimeout(long elapsedMs)
    {
        if (IsLocalTarget)
            Set(HealthLevel.Error, "本地模型加载超时",
                $"等了 {FormatMs(elapsedMs)} 还没有第一个字。本地模型给了 {Seconds(FirstTokenLimitMs)} 秒冷启动时间仍然没起来："
                + "可能是显存/内存不够或模型文件损坏；冷启动成功后再次翻译通常会快很多。");
        else
            Set(HealthLevel.Slow, "首字迟迟不来",
                $"等了 {FormatMs(elapsedMs)} 还没有第一个字（阈值 {Seconds(FirstTokenLimitMs)} 秒）。");
    }

    /// <summary>非流式请求整段等待过久：公网 → 黄；本地 → 直接红。</summary>
    public void ResponseTimeout(long elapsedMs)
    {
        if (IsLocalTarget)
            Set(HealthLevel.Error, "本地模型响应超时",
                $"已等待 {FormatMs(elapsedMs)} 模型还没有返回（本地阈值 {Seconds(ResponseLimitMs)} 秒）。");
        else
            Set(HealthLevel.Slow, "响应偏慢",
                $"已等待 {FormatMs(elapsedMs)}，模型还没有返回。");
    }

    /// <summary>流式输出停顿（同一次停顿只计一次）。</summary>
    public void Stall(long idleMs)
    {
        if (!_stallOpen)
        {
            _stallOpen = true;
            _stallEpisodes++;
        }
        Set(HealthLevel.Slow, "输出卡顿",
            $"流式输出停顿了 {FormatMs(idleMs)}（{(_stallEpisodes > 1 ? $"第 {_stallEpisodes} 次" : "本次请求")}）。");
    }

    /// <summary>停顿后重新开始出字。</summary>
    public void Recovered(long firstTokenMs)
    {
        if (Level != HealthLevel.Slow || !_stallOpen) return;
        _stallOpen = false;
        Set(HealthLevel.Healthy, "输出恢复",
            $"卡顿后已恢复出字 · 首字 {FormatMs(firstTokenMs)}。");
    }

    /// <summary>请求成功结束：按首字延迟 / 停顿次数 / 输出速度给最终颜色。</summary>
    public void FinishSuccess(long totalMs, long firstTokenMs, int stalls, int outputChars)
    {
        if (firstTokenMs <= 0) firstTokenMs = totalMs;
        LastFirstTokenMs = firstTokenMs;
        LastTotalMs = totalMs;
        LastStalls = stalls;
        _stallOpen = false;
        _stallEpisodes = stalls;
        LastCallAt = DateTime.Now;

        double charsPerSecond = totalMs > 0 ? outputChars * 1000.0 / totalMs : 0;
        bool slowFirst = firstTokenMs > FirstTokenLimitMs;   // 本地模型按 15 秒算，冷启动不算「慢」
        bool slowRate = outputChars >= 40 && charsPerSecond < MinCharsPerSecond;
        bool slow = slowFirst || stalls > 0 || slowRate;

        var parts = new List<string>
        {
            $"首字 {FormatMs(firstTokenMs)}",
            $"总耗时 {FormatMs(totalMs)}",
            $"{outputChars} 字",
        };
        if (stalls > 0) parts.Add($"停顿 {stalls} 次");
        if (slowRate) parts.Add($"{charsPerSecond:0.0} 字/秒");

        string reason;
        if (slowFirst) reason = "首个字太慢";
        else if (stalls > 0) reason = "输出过程有停顿";
        else if (slowRate) reason = "输出速度偏慢";
        else reason = "响应正常";

        Set(slow ? HealthLevel.Slow : HealthLevel.Healthy,
            slow ? $"响应偏慢 · {reason}" : "模型正常",
            string.Join(" · ", parts));

        AddSample(Level);
    }

    /// <summary>请求失败（网络 / 鉴权 / 5xx / 超时）。</summary>
    public void FinishFailure(string message, int statusCode = 0)
    {
        _stallOpen = false;
        LastCallAt = DateTime.Now;
        message = (message ?? "").Trim();
        if (message.Length > 220) message = message[..220] + "…";
        Set(HealthLevel.Error, "服务不可用",
            statusCode > 0 ? $"HTTP {statusCode}：{message}" : message);
        AddSample(HealthLevel.Error);
    }

    /// <summary>用户手动停止：不算失败。</summary>
    public void Cancelled(string detail = "已手动停止，本次不计入失败。")
    {
        _stallOpen = false;
        if (Level is HealthLevel.Checking or HealthLevel.Slow)
            Set(HealthLevel.Unknown, "已停止", detail);
    }

    /// <summary>把面板里的「立即检测」结果写回来。</summary>
    public void ProbeResult(bool ok, long latencyMs, string detail)
    {
        LastCallAt = DateTime.Now;
        if (ok)
        {
            FinishSuccess(latencyMs, latencyMs, 0, 0);
            // 检测的副标题只保留耗时，模型的原话（可能很长）放在标题下会喧宾夺主
            Detail = $"检测通过 · {FormatMs(latencyMs)}";
            Raise();
        }
        else
        {
            FinishFailure(detail);
        }
    }

    private void AddSample(HealthLevel level)
    {
        _recent.Insert(0, new HealthSample
        {
            At = DateTime.Now,
            Level = level,
            Title = Title,
            Detail = Detail,
            FirstTokenMs = LastFirstTokenMs,
            TotalMs = LastTotalMs,
            Stalls = LastStalls,
            Model = Model,
        });

        while (_recent.Count > RecentLimit) _recent.RemoveAt(_recent.Count - 1);
    }

    private void Set(HealthLevel level, string title, string detail)
    {
        Level = level;
        Title = title;
        Detail = detail;
        Raise();
    }

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);
}
