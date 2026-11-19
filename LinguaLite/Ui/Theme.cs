using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using LinguaLite.Core;

namespace LinguaLite.Ui;

/// <summary>一套强调色：主色 / 按下更深 / 浅色底 / 压在浅底上的文字色。</summary>
public sealed record AccentPalette(string Id, string Name, string Accent, string AccentDark, string AccentSoft, string AccentText);

/// <summary>配色与字体（接近 CherryStudio 的浅灰白，强调色可切换）。</summary>
public static class Theme
{
    private static readonly Dictionary<string, SolidColorBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static SolidColorBrush Brush(string hex)
    {
        if (Cache.TryGetValue(hex, out var cached)) return cached;
        var brush = new SolidColorBrush(ParseHex(hex));
        brush.Freeze();
        Cache[hex] = brush;
        return brush;
    }

    public static SolidColorBrush Brush(string hex, byte alpha)
    {
        var key = hex + "|" + alpha;
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var color = ParseHex(hex);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        Cache[key] = brush;
        return brush;
    }

    private static Color ParseHex(string hex)
    {
        hex = hex.Trim();
        if (hex.StartsWith("#")) hex = hex[1..];

        try
        {
            if (hex.Length == 3)
            {
                byte r = (byte)(Convert.ToByte(hex[..1], 16) * 17);
                byte g = (byte)(Convert.ToByte(hex.Substring(1, 1), 16) * 17);
                byte b = (byte)(Convert.ToByte(hex.Substring(2, 1), 16) * 17);
                return Color.FromRgb(r, g, b);
            }
            if (hex.Length == 6)
                return Color.FromRgb(
                    Convert.ToByte(hex.Substring(0, 2), 16),
                    Convert.ToByte(hex.Substring(2, 2), 16),
                    Convert.ToByte(hex.Substring(4, 2), 16));
            if (hex.Length == 8)
                return Color.FromArgb(
                    Convert.ToByte(hex.Substring(0, 2), 16),
                    Convert.ToByte(hex.Substring(2, 2), 16),
                    Convert.ToByte(hex.Substring(4, 2), 16),
                    Convert.ToByte(hex.Substring(6, 2), 16));
        }
        catch { /* 配置写错时退回中性灰 */ }

        return Colors.Gray;
    }

    /// <summary>把 #RRGGBB / #AARRGGBB 解析成 Color（主题色色块也用它）。</summary>
    public static Color ToColor(string hex) => ParseHex(hex);

    // ---- 主题色（设置里可切换，存在 config.json 的 themeAccent）----
    public static readonly AccentPalette[] Palettes =
    {
        new("green",  "森林绿", "#12B76A", "#0EA15C", "#E6F7EF", "#0E9F5B"),
        new("blue",   "海水蓝", "#2E6BF0", "#2559CE", "#EAF1FE", "#2559CE"),
        new("violet", "藤蔓紫", "#7C5CFC", "#6644E0", "#F1ECFE", "#6547E6"),
        new("teal",   "青碧",   "#0E9AA7", "#0B818C", "#E3F6F8", "#0B818C"),
        new("orange", "蜜橙",   "#F08C00", "#D27900", "#FEF3E2", "#B4690E"),
        new("rose",   "玫瑰",   "#E8467C", "#CC2F63", "#FDECF2", "#CE2C67"),
        new("slate",  "石墨",   "#475569", "#334155", "#EEF1F5", "#334155"),
    };

    /// <summary>当前正在用的主题色。</summary>
    public static AccentPalette Current { get; private set; } = Palettes[0];

    // 这四个画刷是「活的」：换主题只改它们的 Color，所有引用同一份画刷的控件会自动重绘。
    // 注意：不能被 Freeze（冻结后就改不动了），所以 Icons 里给 Pen 上色时不要冻结画笔。
    private static readonly SolidColorBrush AccentBrush = new(ParseHex(Palettes[0].Accent));
    private static readonly SolidColorBrush AccentDarkBrush = new(ParseHex(Palettes[0].AccentDark));
    private static readonly SolidColorBrush AccentSoftBrush = new(ParseHex(Palettes[0].AccentSoft));
    private static readonly SolidColorBrush AccentTextBrush = new(ParseHex(Palettes[0].AccentText));

    public static AccentPalette Find(string? id)
        => Palettes.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Palettes[0];

    /// <summary>按 id 套用主题色；认不出来的 id 退回默认绿。</summary>
    public static void Apply(string? id) => Apply(Find(id));

    /// <summary>套用主题色。界面重建前调用一次即可；运行中换色还需要让自绘控件重画（见 MainWindow.ApplyAccent）。</summary>
    public static void Apply(AccentPalette palette)
    {
        if (!Palettes.Contains(palette)) palette = Palettes[0];

        Current = palette;
        AccentBrush.Color = ParseHex(palette.Accent);
        AccentDarkBrush.Color = ParseHex(palette.AccentDark);
        AccentSoftBrush.Color = ParseHex(palette.AccentSoft);
        AccentTextBrush.Color = ParseHex(palette.AccentText);
    }

    // ---- 颜色 ----
    public static readonly Brush WindowBg = Brush("#FFFFFF");
    public static readonly Brush PanelBg = Brush("#FAFBFC");
    public static readonly Brush CardBg = Brush("#FFFFFF");
    public static readonly Brush Scrim = Brush("#0B1020", 96);

    public static readonly Brush TextPrimary = Brush("#1F2329");
    public static readonly Brush TextSecondary = Brush("#6B7280");
    public static readonly Brush TextMuted = Brush("#A8AEB8");

    public static readonly Brush Line = Brush("#E7E9EC");
    public static readonly Brush LineSoft = Brush("#F1F2F4");
    public static readonly Brush Hover = Brush("#F4F6F8");
    public static readonly Brush Pressed = Brush("#E9EBEE");
    public static readonly Brush FieldBg = Brush("#F7F8FA");

    /// <summary>窗口最外圈的描边：白底窗口叠在别的白底软件上时，靠它和投影分清边界。</summary>
    public static readonly Brush WindowEdge = Brush("#D5DAE1");

    // 强调色（主题色）——引用的是上面那几个活画刷，所以换主题会立刻生效
    public static Brush Accent => AccentBrush;              // 主色：主按钮、胶囊、选中态
    public static Brush AccentDark => AccentDarkBrush;      // 悬停 / 按下
    public static Brush AccentSoft => AccentSoftBrush;      // 浅色底
    public static Brush AccentText => AccentTextBrush;      // 浅底上的文字

    public static readonly Brush Blue = Brush("#2E6BF0");
    public static readonly Brush Danger = Brush("#D93025");
    public static readonly Brush DangerSoft = Brush("#FDECEA");
    public static readonly Brush Warning = Brush("#B45309");
    public static readonly Brush WarningSoft = Brush("#FEF3E2");

    // ---- 模型健康状态（顶部那颗状态圆点用）----
    // 这几个是「语义色」，故意不跟主题色走：健康就该是绿的，换成紫主题也不该变紫。
    public static readonly Brush HealthWarn = Brush("#F0A020");          // 偏慢：琥珀
    public static readonly Brush HealthWarnSoft = Brush("#FEF4E2");
    public static readonly Brush HealthOk = Brush("#12B76A");            // 正常：绿
    public static readonly Brush HealthOkSoft = Brush("#E6F7EF");
    public static readonly Brush HealthBad = Danger;                     // 失效：红
    public static readonly Brush HealthIdle = TextMuted;                 // 未知 / 未检测：灰

    /// <summary>健康状态对应的实色（圆点芯、文字、图标都用它）。</summary>
    public static Brush HealthBrush(HealthLevel level) => level switch
    {
        HealthLevel.Healthy => HealthOk,
        HealthLevel.Slow => HealthWarn,
        HealthLevel.Error => HealthBad,
        HealthLevel.Checking => Blue,
        _ => HealthIdle,
    };

    /// <summary>健康状态对应的浅色底（面板里的圆角标签背景）。</summary>
    public static Brush HealthSoftBrush(HealthLevel level) => level switch
    {
        HealthLevel.Healthy => HealthOkSoft,
        HealthLevel.Slow => HealthWarnSoft,
        HealthLevel.Error => DangerSoft,
        _ => FieldBg,
    };

    public static readonly DropShadowEffect CardShadow = Freeze(new DropShadowEffect
    {
        Color = Color.FromRgb(15, 23, 42),
        BlurRadius = 26,
        ShadowDepth = 4,
        Opacity = 0.16,
        Direction = 270,
    });

    private static T Freeze<T>(T effect) where T : Freezable
    {
        effect.Freeze();
        return effect;
    }

    // ---- 字体 ----
    public static readonly FontFamily TextFont = new("Microsoft YaHei UI, PingFang SC, Segoe UI, sans-serif");
    public static readonly FontFamily UiFont = new("Microsoft YaHei UI, PingFang SC, Segoe UI, sans-serif");
}
