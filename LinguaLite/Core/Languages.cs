namespace LinguaLite.Core;

/// <summary>旗帜用极简单的色块方案绘制（不依赖任何字体/emoji），保证在任何系统上都一致。</summary>
public sealed record FlagSpec(string Kind, string[] Colors, string? Accent = null)
{
    // Kind: plain | stripesH | stripesV | canton | circle | crescent | star | roc | kr | us | ptv
}

/// <summary>
/// 一种可翻译的语言。
/// <para><c>Common = true</c> 的语言出现在「译为」菜单主列表里；<c>false</c> 的收进「其他语言」，
/// 平时不占地方，但一样能选、能识别、能翻译（搜索框里直接能搜到）。</para>
/// <para><c>EnglishName</c> 只做两件事：搜索时的英文匹配，以及写进系统提示词
/// （冷门语种的中文名容易让模型猜偏，给它英文名更稳）。</para>
/// <para>Aliases 只用于「译为」菜单里的搜索匹配（中英文别名都支持），不会显示在界面上。</para>
/// </summary>
public sealed record LanguageInfo(
    string Code,
    string Name,
    string? CodeHint,
    FlagSpec Flag,
    string[]? Aliases = null,
    bool Common = true,
    string? EnglishName = null)
{
    /// <summary>写进提示词的语言名：有英文名就用英文名，否则用界面上的中文名（保持老语种的提示词一字不变）。</summary>
    public string PromptName => string.IsNullOrWhiteSpace(EnglishName) ? Name : EnglishName!;
}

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
    private static FlagSpec Circle(string a, string b) => new("circle", new[] { a, b });
    private static FlagSpec Crescent(string a, string b) => new("crescent", new[] { a, b });

    /// <summary>「其他语言」里的条目：不显示在主列表，但在「其他语言」分组和搜索里都能选到。</summary>
    private static LanguageInfo L(string code, string name, string english, FlagSpec flag, params string[] aliases)
        => new(code, name, code, flag, aliases.Length == 0 ? null : aliases, Common: false, EnglishName: english);

    /// <summary>
    /// 语言表与腾讯混元 Hy-MT3 的 102 种语言对齐（Hy-MT2 的 38 种 + Hy-MT3 新增的 64 种）。
    /// 主列表保留原来那批常用语言；其余 80 种放在「其他语言」里，默认折叠。
    /// 想把它提到主列表，把 Common 改成 true 即可。
    /// </summary>
    public static readonly List<LanguageInfo> All = new()
    {
        new(Auto, "自动检测", null, Plain("#DDE1E6")),

        // ---------------------------------------------------------------- 主列表（常用）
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

        // ---------------------------------------------------------------- 其他语言（默认折叠）
        // 东南亚 / 南亚
        L("tl", "菲律宾语", "Filipino", H("#0038A8", "#CE1126"), "tagalog", "塔加洛语"),
        L("km", "高棉语", "Khmer", H("#032EA1", "#E00025", "#032EA1"), "柬埔寨语", "cambodian"),
        L("my", "缅甸语", "Burmese", H("#FECB00", "#34B233", "#EA2839"), "缅语", "myanmar"),
        L("lo", "老挝语", "Lao", V("#CE1126", "#002868", "#CE1126"), "寮语"),
        L("jv", "爪哇语", "Javanese", H("#FF0000", "#FFFFFF"), "java"),
        L("su", "巽他语", "Sundanese", H("#FF0000", "#FFFFFF")),
        L("ceb", "宿务语", "Cebuano", H("#0038A8", "#CE1126"), "cebuano"),
        L("war", "瓦瑞语", "Waray", H("#0038A8", "#CE1126"), "waray-waray"),
        L("bn", "孟加拉语", "Bengali", Circle("#006A4E", "#F42A41"), "bangla", "孟加拉文"),
        L("gu", "古吉拉特语", "Gujarati", H("#FF9933", "#FFFFFF", "#138808")),
        L("pa", "旁遮普语", "Punjabi", H("#FF9933", "#FFFFFF", "#138808"), "panjabi"),
        L("mr", "马拉地语", "Marathi", H("#FF9933", "#FFFFFF", "#138808")),
        L("te", "泰卢固语", "Telugu", H("#FF9933", "#FFFFFF", "#138808")),
        L("ta", "泰米尔语", "Tamil", H("#FF9933", "#FFFFFF", "#138808")),
        L("kn", "卡纳达语", "Kannada", H("#FF9933", "#FFFFFF", "#138808")),
        L("ml", "马拉雅拉姆语", "Malayalam", H("#FF9933", "#FFFFFF", "#138808")),
        L("or", "奥里亚语", "Odia", H("#FF9933", "#FFFFFF", "#138808"), "oriya", "奥迪亚语"),
        L("as", "阿萨姆语", "Assamese", H("#FF9933", "#FFFFFF", "#138808")),
        L("si", "僧伽罗语", "Sinhala", H("#8D153A", "#FFB700", "#8D153A"), "斯里兰卡语", "sinhalese"),
        L("ne", "尼泊尔语", "Nepali", Plain("#DC143C"), "nepalese"),
        L("sd", "信德语", "Sindhi", Crescent("#01411C", "#FFFFFF")),
        L("ur", "乌尔都语", "Urdu", Crescent("#01411C", "#FFFFFF")),
        L("ps", "普什图语", "Pashto", H("#000000", "#D32011", "#007A36"), "pushto", "afghan"),
        L("sa", "梵语", "Sanskrit", H("#FF9933", "#FFFFFF", "#138808")),
        L("bo", "藏语", "Tibetan", Plain("#C8102E"), "西藏语"),
        L("ug", "维吾尔语", "Uyghur", Crescent("#0066B3", "#FFFFFF"), "回鹘语"),
        L("yue", "粤语", "Cantonese", Plain("#DE2910"), "广东话", "cantonese", "粤文"),

        // 中亚 / 高加索 / 中东
        L("mn", "传统蒙古语", "Traditional Mongolian", H("#C4272E", "#0066B3", "#F9CF02"), "蒙古语", "mongolian"),
        L("mn-Cyr1", "西里尔蒙古语", "Cyrillic Mongolian", H("#C4272E", "#0066B3", "#F9CF02"), "蒙古语西里尔"),
        L("kk", "阿拉伯字母哈萨克语", "Arabic Kazakh", Circle("#00AFCA", "#FEC50C"), "哈萨克语"),
        L("kk-Cyr1", "西里尔哈萨克语", "Cyrillic Kazakh", Circle("#00AFCA", "#FEC50C"), "哈萨克语西里尔"),
        L("ky", "吉尔吉斯语", "Kyrgyz", Circle("#E8112D", "#FFEF00"), "柯尔克孜语", "kirghiz"),
        L("uz", "乌兹别克语", "Uzbek", H("#0099B5", "#FFFFFF", "#1EB53A"), "uzbek"),
        L("tk", "土库曼语", "Turkmen", Crescent("#00843D", "#FFFFFF"), "turkoman"),
        L("tg", "塔吉克语", "Tajik", H("#CC0000", "#FFFFFF", "#006600"), "tadjik"),
        L("tt", "鞑靼语", "Tatar", H("#FFFFFF", "#009245", "#D52B1E"), "tartar"),
        L("ba", "巴什基尔语", "Bashkir", H("#0066B3", "#FFFFFF", "#00A86B"), "bashkir"),
        L("ka", "格鲁吉亚语", "Georgian", H("#FFFFFF", "#FF0000"), "georgian"),
        L("hy", "亚美尼亚语", "Armenian", H("#D90012", "#0033A0", "#F2A800"), "armenian"),
        L("az", "阿塞拜疆语", "Azerbaijani", H("#0092BC", "#E4002B", "#00AF66"), "azerbaijani"),
        L("fa", "波斯语", "Persian", H("#239F40", "#FFFFFF", "#DA0000"), "farsi", "伊朗语"),
        L("ku", "库尔德语", "Kurdish", H("#ED2024", "#FFFFFF", "#278E43"), "kurmanji"),
        L("ckb", "中库尔德语", "Central Kurdish", H("#ED2024", "#FFFFFF", "#278E43"), "sorani", "索拉尼语"),

        // 欧洲
        L("el", "希腊语", "Greek", H("#0D5EAF", "#FFFFFF", "#0D5EAF", "#FFFFFF", "#0D5EAF"), "greece"),
        L("cs", "捷克语", "Czech", H("#11457E", "#FFFFFF", "#D7141A"), "czech"),
        L("sk", "斯洛伐克语", "Slovak", H("#FFFFFF", "#0B4EA2", "#EE1C25"), "slovak"),
        L("sl", "斯洛文尼亚语", "Slovenian", H("#FFFFFF", "#0B4EA2", "#ED1C24"), "slovene"),
        L("hr", "克罗地亚语", "Croatian", H("#FF0000", "#FFFFFF", "#171796"), "croat"),
        L("sr", "塞尔维亚语", "Serbian", H("#C6363C", "#0C4076", "#FFFFFF"), "serb"),
        L("bg", "保加利亚语", "Bulgarian", H("#FFFFFF", "#00966E", "#D62612")),
        L("ro", "罗马尼亚语", "Romanian", V("#002B7F", "#FCD116", "#CE1126"), "rumanian"),
        L("hu", "匈牙利语", "Hungarian", H("#CE2939", "#FFFFFF", "#477050"), "magyar"),
        L("fi", "芬兰语", "Finnish", H("#FFFFFF", "#003580", "#FFFFFF"), "suomi"),
        L("et", "爱沙尼亚语", "Estonian", H("#0072CE", "#000000", "#FFFFFF")),
        L("lv", "拉脱维亚语", "Latvian", H("#9E3039", "#FFFFFF", "#9E3039"), "lettish"),
        L("lt", "立陶宛语", "Lithuanian", H("#FDB913", "#006A44", "#C1272D")),
        L("sv", "瑞典语", "Swedish", H("#006AA7", "#FECC00"), "svenska"),
        L("da", "丹麦语", "Danish", H("#C8102E", "#FFFFFF"), "dansk"),
        L("nb", "挪威语", "Norwegian", H("#BA0C2F", "#FFFFFF", "#00205B"), "bokmål", "norwegian bokmal"),
        L("nn", "新挪威语", "Norwegian Nynorsk", H("#BA0C2F", "#FFFFFF", "#00205B"), "nynorsk"),
        L("is", "冰岛语", "Icelandic", H("#02529C", "#FFFFFF", "#DC1E35")),
        L("ga", "爱尔兰语", "Irish", V("#169B62", "#FFFFFF", "#FF883E"), "irish gaelic"),
        L("gd", "苏格兰盖尔语", "Scottish Gaelic", Plain("#005EB8"), "gaelic"),
        L("cy", "威尔士语", "Welsh", H("#FFFFFF", "#00AB39"), "welsh"),
        L("ca", "加泰罗尼亚语", "Catalan", H("#FCDD09", "#DA121A"), "català", "catalan"),
        L("gl", "加利西亚语", "Galician", V("#FFFFFF", "#0B4EA2"), "galego"),
        L("eu", "巴斯克语", "Basque", Plain("#D52B1E"), "euskara"),
        L("sq", "阿尔巴尼亚语", "Albanian", Plain("#E41E20"), "shqip"),
        L("mt", "马耳他语", "Maltese", V("#FFFFFF", "#CF142B"), "malti"),
        L("lb", "卢森堡语", "Luxembourgish", H("#EA141D", "#FFFFFF", "#00A1DE"), "letzeburgesch"),
        L("mk", "马其顿语", "Macedonian", Circle("#D20000", "#FFE600"), "macedonian"),
        L("be", "白俄罗斯语", "Belarusian", H("#C8313E", "#FFFFFF", "#4AA657"), "belarus"),
        L("eo", "世界语", "Esperanto", Plain("#009B48")),
        L("yi", "意第绪语", "Yiddish", H("#FFFFFF", "#0038B8"), "yiddish"),

        // 非洲 / 其他
        L("af", "南非荷兰语", "Afrikaans", H("#007A4D", "#FFB612", "#DE3831"), "南非语", "afrikaans"),
        L("sw", "斯瓦希里语", "Swahili", V("#1EB53A", "#FCD116", "#00A3DD"), "kiswahili", "swahili"),
        L("am", "阿姆哈拉语", "Amharic", H("#078930", "#FCDD09", "#DA121A"), "amharic"),
        L("so", "索马里语", "Somali", H("#4189DD", "#FFFFFF"), "somali"),
        L("mg", "马达加斯加语", "Malagasy", V("#FFFFFF", "#FC3D32", "#007E3A"), "malagasy"),
        L("ht", "海地克里奥尔语", "Haitian Creole", H("#00209F", "#D21034"), "creole", "kreyòl"),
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

    /// <summary>「译为」菜单主列表：常用语言（不含自动检测 / 外文）。</summary>
    public static List<LanguageInfo> Targets()
    {
        var list = new List<LanguageInfo>();
        foreach (var l in All)
            if (l.Common && l.Code != Auto && l.Code != Other)
                list.Add(l);
        return list;
    }

    /// <summary>「其他语言」分组：不占主列表，但能选、能搜、能翻译。</summary>
    public static List<LanguageInfo> Optionals()
    {
        var list = new List<LanguageInfo>();
        foreach (var l in All)
            if (!l.Common && l.Code != Auto && l.Code != Other)
                list.Add(l);
        return list;
    }

    /// <summary>搜索用：常用 + 其他语言全部参与匹配。</summary>
    public static List<LanguageInfo> Everything()
    {
        var list = new List<LanguageInfo>(Targets());
        list.AddRange(Optionals());
        return list;
    }

    public static bool IsOptional(string? code)
    {
        var info = Find(code);
        return info is not null && !info.Common && info.Code != Auto && info.Code != Other;
    }

    /// <summary>「译为」菜单的搜索：语言名、代码、英文名、别名任一命中即可。</summary>
    public static bool Matches(LanguageInfo language, string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        keyword = keyword.Trim();

        if (language.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        if (language.Code.Contains(keyword, StringComparison.OrdinalIgnoreCase)) return true;
        if (language.CodeHint?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true) return true;
        if (language.EnglishName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) == true) return true;

        if (language.Aliases is not null)
            foreach (var alias in language.Aliases)
                if (alias.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    return true;

        return false;
    }
}
