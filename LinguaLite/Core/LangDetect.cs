using System.Text;

namespace LinguaLite.Core;

public sealed record DetectionResult(string Code, double Confidence, string Reason);

/// <summary>
/// 纯本地算法的语言检测（零依赖、零内存开销），用于“自动检测源语言”和双向翻译。
/// 先按文字体系（Han / Kana / Hangul / Cyrillic / Arabic / Thai …）判定，
/// 拉丁字母再用常见词与变音符号做轻量打分。
/// </summary>
public static class LangDetect
{
    private static readonly string[][] StopwordSets =
    {
        new[] { "the", "and", "you", "for", "with", "that", "this", "have", "from", "they", "what", "which", "will", "there", "their", "about", "would", "could", "should", "because", "after", "before", "write", "text", "translate", "please", "thanks", "http", "https", "com" },
        new[] { "les", "des", "une", "vous", "nous", "avec", "pour", "que", "dans", "est", "cette", "mais", "comme", "aussi", "être", "français", "merci", "bonjour", "très", "peut", "sur", "comment" },
        new[] { "und", "der", "die", "das", "sie", "nicht", "mit", "für", "auch", "dann", "wenn", "aber", "sprache", "bitte", "danke", "ist", "von", "oder", "über", "ich", "du", "auf" },
        new[] { "los", "las", "una", "usted", "pero", "porque", "está", "también", "como", "mucho", "gracias", "bueno", "traducir", "idioma", "español", "para", "sobre", "este", "cuando" },
        new[] { "não", "está", "você", "também", "português", "obrigado", "muito", "porque", "sobre", "como", "isso", "mais", "uma", "para", "translate", "idioma" },
        new[] { "che", "non", "per", "sono", "questo", "anche", "come", "molto", "grazie", "lingua", "tradurre", "italiano", "pero", "nella", "della", "pero" },
        new[] { "yang", "dan", "untuk", "dengan", "tidak", "ini", "adalah", "bahasa", "terjemah", "terima", "kasih", "anda", "pada", "dari", "yang" },
        new[] { "đây", "không", "và", "với", "bạn", "tiếng", "việt", "xin", "cảm", " ơn", "rất", "hoặc", "khi", "để", "cho", "một" },
    };

    private static readonly string[] Codes =
    {
        Languages.En, "fr", "de", "es", "pt", "it", "id", "vi"
    };

    public static DetectionResult Detect(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new DetectionResult(Languages.Other, 0, "空文本");

        int total = 0, han = 0, kana = 0, hangul = 0, cyrillic = 0, arabic = 0, hebrew = 0, thai = 0, devanagari = 0, greek = 0, latin = 0;
        var diacritics = 0;

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || char.IsSymbol(ch) || char.IsDigit(ch))
                continue;

            total++;
            int cp = ch;

            if (cp is (>= 0x3040 and <= 0x30FF) or (>= 0x31F0 and <= 0x31FF)) kana++;
            else if (cp is (>= 0xAC00 and <= 0xD7AF) or (>= 0x1100 and <= 0x11FF) or (>= 0x3130 and <= 0x318F)) hangul++;
            else if (cp is >= 0x0400 and <= 0x04FF) cyrillic++;
            else if (cp is (>= 0x0600 and <= 0x06FF) or (>= 0x0750 and <= 0x077F) or (>= 0xFB50 and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF)) arabic++;
            else if (cp is >= 0x0590 and <= 0x05FF) hebrew++;
            else if (cp is >= 0x0E00 and <= 0x0E7F) thai++;
            else if (cp is >= 0x0900 and <= 0x097F) devanagari++;
            else if (cp is >= 0x0370 and <= 0x03FF) greek++;
            else if (cp is (>= 0x4E00 and <= 0x9FFF) or (>= 0x3400 and <= 0x4DBF) or (>= 0xF900 and <= 0xFAFF) or (>= 0x20000 and <= 0x2A6DF)) han++;
            else if (char.IsLetter(ch))
            {
                latin++;
                if (IsStrongDiacritic(ch)) diacritics++;
            }
        }

        if (total == 0)
            return new DetectionResult(Languages.Other, 0, "没有可识别的文字");

        double r(int n) => total == 0 ? 0 : (double)n / total;

        if (r(hangul) > 0.15) return new("ko", r(hangul), "谚文字母");
        if (r(cyrillic) > 0.25) return new("ru", r(cyrillic), "西里尔字母");
        if (r(arabic) > 0.25) return new("ar", r(arabic), "阿拉伯字母");
        if (r(hebrew) > 0.25) return new("he", r(hebrew), "希伯来字母");
        if (r(thai) > 0.25) return new("th", r(thai), "泰文字母");
        if (r(devanagari) > 0.25) return new("hi", r(devanagari), "天城文");
        if (r(greek) > 0.25) return new("Other", r(greek), "希腊字母");

        if (kana > 0 && (r(kana) > 0.05 || (r(han) > 0.2 && r(kana) > 0.01)))
            return new("ja", Math.Max(r(kana), 0.4), "假名");

        if (r(han) > 0.3) return new(Languages.ZhCN, r(han), "中日韩文字");

        if (r(latin) > 0.3)
        {
            var byWords = ScoreLatin(text, out int hits);
            if (byWords.Confidence > 0) return byWords;

            double dRatio = latin == 0 ? 0 : (double)diacritics / latin;
            if (dRatio > 0.06) return new("Other", dRatio, "含变音符号的拉丁文本");

            return new(Languages.En, r(latin), "拉丁字母（默认按英文处理）");
        }

        return new(Languages.Other, 0, "无法判定");
    }

    private static DetectionResult ScoreLatin(string text, out int hits)
    {
        var tokens = Tokenize(text);
        hits = 0;
        if (tokens.Count == 0) return new(Languages.Other, 0, "无词");

        double best = 0;
        int bestIdx = -1;
        var scores = new double[StopwordSets.Length];

        for (int i = 0; i < StopwordSets.Length; i++)
        {
            var set = StopwordSets[i];
            foreach (var t in tokens)
            {
                foreach (var w in set)
                {
                    if (t == w || t.StartsWith(w, StringComparison.Ordinal) && w.Length >= 3)
                    {
                        scores[i]++;
                        hits++;
                        break;
                    }
                }
            }
        }

        for (int i = 0; i < scores.Length; i++)
        {
            var ratio = scores[i] / Math.Max(6, tokens.Count);
            if (ratio > best) { best = ratio; bestIdx = i; }
        }

        if (bestIdx < 0 || best < 0.06) return new(Languages.Other, 0, "拉丁文本未匹配到特征词");
        return new(Codes[bestIdx], Math.Min(best, 0.95), "拉丁文本特征词");
    }

    private static List<string> Tokenize(string text)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetter(ch)) sb.Append(char.ToLowerInvariant(ch));
            else
            {
                if (sb.Length > 1) list.Add(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length > 1) list.Add(sb.ToString());
        if (list.Count > 400) list.RemoveRange(400, list.Count - 400);
        return list;
    }

    private static bool IsStrongDiacritic(char ch)
    {
        const string set = "ãõçìíîòóùúâêôûëïüáéđșțğıİąęłżźńćươữặằắẳầẩẫậèéẻêềếểễệìíỉĩòóỏõồộổờởỡợùúủũừứửữỳýỷỹ";
        return set.IndexOf(ch) >= 0;
    }

    /// <summary>
    /// 双向翻译的目标语言：当源语言与目标语言明显相同（中英之间）时，切换到另一种。
    /// </summary>
    public static string? BidirectionalTarget(string detectedCode, string targetCode)
    {
        bool targetIsZh = targetCode == Languages.ZhCN || targetCode == Languages.ZhTW;
        bool sourceIsZh = detectedCode == Languages.ZhCN || detectedCode == Languages.ZhTW;

        if (targetIsZh && (sourceIsZh || detectedCode == "ja" || detectedCode == "ko"))
            return Languages.En;
        if (targetCode == Languages.En && (detectedCode == Languages.En || detectedCode == "fr" || detectedCode == "de" || detectedCode == "es" || detectedCode == "pt" || detectedCode == "it"))
            return Languages.ZhCN;
        if (!targetIsZh && targetCode != Languages.En && detectedCode == targetCode)
            return Languages.ZhCN;

        return null;
    }
}
