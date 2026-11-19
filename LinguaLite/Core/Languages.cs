namespace LinguaLite.Core;

/// <summary>旗帜用极简单的色块方案绘制（不依赖任何字体/emoji），保证在任何系统上都一致。</summary>
public sealed record FlagSpec(string Kind, string[] Colors, string? Accent = null)
{
    // Kind: plain | stripesH | stripesV | canton | circle | crescent | star | roc | kr | us | ptv
}

/// <summary>Aliases 只用于「译为」菜单里的搜索匹配（中英文别名都支持），不会显示在界面上。</summary>
public sealed record LanguageInfo(string Code, string Name, string? CodeHint, FlagSpec Flag, string[]? Aliases = null);

public static class Languages
{
    public const string Auto = "auto";
    public const string ZhCN = "zh-CN";
    public const string ZhTW = "zh-TW";
    public const string En = "en";
    public const string Other = "other";

    private static FlagSpec Plain(string c) => new("plain", new[] { c });
    private static FlagSpec H(params string[] c) => new("stripesH", c);
    private static FlagSpec V(params string[] c) => new("stripesV", c);

    public static readonly List<LanguageInfo> All = new()
    {
        new(Auto, "自动检测", null, Plain("#DDE1E6")),

        new(ZhCN, "简体中文", "zh", new("star", new[] { "#DE2910" }, "#FFDE00"),
            new[] { "中文", "中国", "普通话", "汉语", "chinese", "mandarin", "zh-cn" }),
        new(ZhTW, "繁体中文", "zh-TW", new("roc", new[] { "#FE0000", "#000095", "#FFFFFF" }),
            new[] { "中文", "繁体", "台湾", "chinese", "traditional chinese", "taiwanese" }),
        new(En, "英文", "en", new("us", new[] { "#B42234", "#FFFFFF", "#3C3B6E" }),
            new[] { "英语", "英国", "美式", "英式", "english", "english (us)", "en-us" }),
        new("ja", "日文", "ja", new("circle", new[] { "#FFFFFF", "#BC002D" }),
            new[] { "日语", "日本", "japanese", "jp" }),
        new("ko", "韩文", "ko", new("kr", new[] { "#FFFFFF", "#BC002D", "#003479" }),
            new[] { "韩语", "韩国", "朝鲜", "korean" }),
        new("fr", "法文", "fr", V("#002395", "#FFFFFF", "#CD1124"),
            new[] { "法语", "法国", "french", "français" }),
        new("de", "德文", "de", H("#000000", "#DD0000", "#FFCE00"),
            new[] { "德语", "德国", "german", "deutsch" }),
        new("es", "西班牙文", "es", H("#AA151B", "#F1BF00", "#AA151B"),
            new[] { "西班牙语", "西语", "西班牙", "spanish", "español" }),
        new("pt", "葡萄牙文", "pt", new("ptv", new[] { "#006400", "#FF0000", "#FFCC00" }),
            new[] { "葡萄牙语", "葡萄牙", "portuguese", "português", "brazilian portuguese" }),
        new("ru", "俄文", "ru", H("#FFFFFF", "#0039A6", "#D52B1E"),
            new[] { "俄语", "俄罗斯", "russian", "русский" }),
        new("it", "意大利文", "it", V("#009246", "#FFFFFF", "#CE2B37"),
            new[] { "意大利语", "italian", "italiano" }),
        new("nl", "荷兰文", "nl", H("#AE1C28", "#FFFFFF", "#21468B"),
            new[] { "荷兰语", "dutch", "nederlands" }),
        new("pl", "波兰文", "pl", H("#FFFFFF", "#DC143C"),
            new[] { "波兰语", "polish", "polski" }),
        new("uk", "乌克兰文", "uk", H("#0057B7", "#FFD700"),
            new[] { "乌克兰语", "ukrainian", "українська" }),
        new("tr", "土耳其文", "tr", new("crescent", new[] { "#E30A17", "#FFFFFF" }),
            new[] { "土耳其语", "turkish", "türkçe" }),
        new("ar", "阿拉伯文", "ar", H("#007A5E", "#FFFFFF", "#007A5E"),
            new[] { "阿拉伯语", "arabic", "عربية" }),
        new("he", "希伯来文", "he", H("#FFFFFF", "#0034B8", "#FFFFFF"),
            new[] { "希伯来语", "hebrew", "עברית" }),
        new("th", "泰文", "th", H("#A51931", "#F4F5F8", "#412060", "#F4F5F8", "#A51931"),
            new[] { "泰语", "泰国", "thai" }),
        new("vi", "越南文", "vi", new("circle", new[] { "#DA251D", "#FFFF00" }),
            new[] { "越南语", "越南", "vietnamese" }),
        new("id", "印度尼西亚文", "id", H("#FF0000", "#FFFFFF"),
            new[] { "印尼语", "印度尼西亚", "indonesian", "indonesia" }),
        new("hi", "印地文", "hi", H("#FF9933", "#FFFFFF", "#138808"),
            new[] { "印地语", "印度", "hindi" }),
        new("ms", "马来文", "ms", H("#CC0000", "#FFFFFF"),
            new[] { "马来西亚", "马来语", "malay", "malaysian" }),
        new(Other, "外文", null, Plain("#9AA3AD")),
    };

    public static LanguageInfo? Find(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        foreach (var l in All)
            if (string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase))
                return l;
        return null;
    }

    public static string DisplayName(string? code) => Find(code)?.Name ?? (string.IsNullOrWhiteSpace(code) ? "未知" : code);

    public static List<LanguageInfo> Targets()
    {
        var list = new List<LanguageInfo>();
        foreach (var l in All)
            if (l.Code != Auto && l.Code != Other)
                list.Add(l);
        return list;
    }

    /// <summary>「译为」菜单的搜索：语言名、代码、别名任一命中即可。</summary>
    public static bool Matches(LanguageInfo language, string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        keyword = keyword.Trim();

        if (language.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        if (language.Code.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        if (language.CodeHint?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true) return true;

        if (language.Aliases is not null)
            foreach (var alias in language.Aliases)
                if (alias.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    return true;

        return false;
    }
}
