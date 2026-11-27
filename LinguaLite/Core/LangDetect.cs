using System.Text;

namespace LinguaLite.Core;

public sealed record DetectionResult(string Code, double Confidence, string Reason);

/// <summary>
/// 纯本地算法的语言检测（零依赖、零内存开销），用于“自动检测源语言”和双向翻译。
/// 两级判定：先看文字体系（汉字 / 假名 / 谚文 / 西里尔 / 阿拉伯 / 天城文 / 泰米尔文 …），
/// 同一文字体系内再用该语种独有的字母和常用词细分；拉丁字母则靠特征词 + 独有变音符号。
/// 覆盖范围与 <see cref="Languages"/> 的语言表一致（Hy-MT3 的 102 种语言）。
/// </summary>
public static class LangDetect
{
    // ---------------------------------------------------------------- 拉丁字母语言特征词

    private sealed class LatinProfile
    {
        public required string Code;
        public required HashSet<string> Words;
        public required string[] Prefixes;
    }

    /// <summary>词条一律小写；Prefixes 用来吃掉屈折变化（例如 translat*）。</summary>
    private static readonly (string Code, string[] Words, string[] Prefixes)[] LatinTable =
    {
        ("en", new[] { "the", "and", "you", "for", "with", "that", "this", "have", "from", "they", "what", "which", "will", "there", "their", "about", "would", "could", "should", "because", "after", "before", "write", "text", "translate", "please", "thanks", "http", "https", "com", "is", "are", "was", "not", "but", "of", "to", "in", "it" },
            new[] { "translat" }),
        ("fr", new[] { "les", "des", "une", "vous", "nous", "avec", "pour", "que", "dans", "est", "cette", "mais", "comme", "aussi", "être", "français", "merci", "bonjour", "très", "peut", "sur", "comment", "pas", "plus", "je", "il", "elle", "qui", "au", "aux", "du", "le", "la", "tout", "s'il" }, Array.Empty<string>()),
        ("de", new[] { "und", "der", "die", "das", "sie", "nicht", "mit", "für", "auch", "dann", "wenn", "aber", "sprache", "bitte", "danke", "ist", "von", "oder", "über", "ich", "du", "auf", "ein", "eine", "zu", "den", "dem", "sich", "schön", "diesen", "ins" }, new[] { "übersetz" }),
        ("es", new[] { "los", "las", "una", "usted", "pero", "porque", "está", "también", "como", "mucho", "gracias", "bueno", "traducir", "traduce", "idioma", "español", "para", "sobre", "este", "cuando", "hola", "que", "con", "por", "más", "del", "muy", "buenos", "buenas", "días", "noches", "chino" }, Array.Empty<string>()),
        ("pt", new[] { "não", "está", "você", "também", "português", "obrigado", "obrigada", "muito", "porque", "sobre", "como", "isso", "mais", "uma", "para", "idioma", "olá", "com", "que", "por", "dos", "das", "é", "traduza", "traduzir", "chinês", "são", "foi", "tem", "aqui", "agora" }, Array.Empty<string>()),
        ("it", new[] { "che", "non", "per", "sono", "questo", "anche", "come", "molto", "grazie", "lingua", "tradurre", "italiano", "però", "nella", "della", "ciao", "con", "una", "gli", "dei", "è", "più", "mille", "favore", "questo" }, Array.Empty<string>()),
        ("nl", new[] { "het", "een", "van", "niet", "maar", "ook", "voor", "met", "zijn", "wordt", "deze", "dat", "nederlands", "als", "nog", "wel", "kan", "ik", "je", "hallo", "bedankt", "taal", "op", "alsjeblieft", "kun", "vertalen" }, Array.Empty<string>()),
        ("id", new[] { "yang", "dan", "untuk", "dengan", "tidak", "ini", "adalah", "bahasa", "terima", "kasih", "anda", "pada", "dari", "karena", "bisa", "sudah", "juga", "saya", "dalam", "tolong" }, new[] { "terjemah" }),
        ("ms", new[] { "yang", "dan", "untuk", "dengan", "tidak", "ini", "adalah", "bahasa", "terima", "kasih", "anda", "pada", "dari", "kerana", "boleh", "ialah", "daripada", "saya", "dalam", "sila" }, new[] { "terjemah" }),
        ("vi", new[] { "đây", "không", "và", "với", "bạn", "tiếng", "việt", "xin", "cảm", "ơn", "rất", "hoặc", "khi", "để", "cho", "một", "những", "được", "người", "của", "là", "có", "nhiều", "nhé" }, Array.Empty<string>()),
        ("tl", new[] { "ang", "mga", "hindi", "ito", "para", "siya", "ako", "ikaw", "salamat", "kumusta", "paano", "wika", "tagalog", "filipino", "ng", "sa", "na", "ay", "pakisalin", "teksto" }, Array.Empty<string>()),
        ("tr", new[] { "bir", "bu", "ve", "için", "ile", "değil", "ama", "çok", "teşekkür", "merhaba", "nasıl", "dil", "türkçe", "olarak", "gibi", "daha", "var", "yok", "ben", "sen", "mi", "mı", "da", "de", "lütfen", "ederim", "metni" }, new[] { "çevir" }),
        ("pl", new[] { "nie", "jest", "się", "oraz", "dla", "który", "przez", "jak", "tak", "tylko", "bardzo", "dziękuję", "cześć", "język", "polski", "witaj", "proszę", "aby", "może", "już", "tego", "jestem", "w", "z", "na", "to" }, new[] { "przetłumacz" }),
        ("cs", new[] { "je", "se", "na", "to", "že", "pro", "ale", "jak", "tak", "velmi", "děkuji", "ahoj", "jazyk", "český", "není", "který", "jsem", "bylo", "také", "nebo", "při", "podle", "v", "s", "z", "prosím", "přeložte", "tento", "čeština", "díky", "text" }, Array.Empty<string>()),
        ("sk", new[] { "je", "sa", "na", "to", "že", "pre", "ale", "ako", "tak", "veľmi", "ďakujem", "ahoj", "jazyk", "slovenský", "nie", "ktorý", "som", "bolo", "tiež", "alebo", "pri", "v", "s", "z", "prosím", "preložte", "tento", "slovenčina", "text" }, Array.Empty<string>()),
        ("sl", new[] { "je", "se", "na", "to", "da", "za", "ali", "kot", "tako", "zelo", "hvala", "zdravo", "jezik", "slovenski", "ni", "ki", "sem", "bilo", "tudi", "pri", "v", "z", "prosim", "besedilo", "prevedite" }, Array.Empty<string>()),
        ("hr", new[] { "je", "se", "na", "to", "da", "za", "ali", "kao", "tako", "vrlo", "hvala", "bok", "jezik", "hrvatski", "nije", "koji", "sam", "bilo", "također", "u", "s", "molim", "prevedi" }, Array.Empty<string>()),
        ("sr", new[] { "je", "se", "na", "to", "da", "za", "ili", "kao", "tako", "veoma", "hvala", "zdravo", "jezik", "srpski", "nije", "koji", "sam", "bio", "takođe", "u", "s", "molim", "prevedi" }, Array.Empty<string>()),
        ("ro", new[] { "este", "sunt", "nu", "și", "pentru", "care", "dar", "mai", "foarte", "mulțumesc", "salut", "limba", "română", "acest", "sau", "din", "unde", "cum", "un", "o", "frumos", "rog", "traduci" }, Array.Empty<string>()),
        ("hu", new[] { "van", "nem", "és", "hogy", "egy", "az", "de", "még", "nagyon", "köszönöm", "szia", "nyelv", "magyar", "ez", "vagy", "mint", "csak", "minden", "lesz", "a", "szépen", "kérlek", "fordítsd" }, new[] { "fordít" }),
        ("fi", new[] { "on", "ja", "ei", "että", "se", "tämä", "mutta", "myös", "kiitos", "hei", "kieli", "suomi", "suomalainen", "kun", "voi", "mitä", "hyvin", "niin", "olen", "onko", "paljon", "päivää" }, Array.Empty<string>()),
        ("et", new[] { "on", "ja", "ei", "et", "see", "aga", "ka", "väga", "aitäh", "tere", "keel", "eesti", "kui", "või", "mis", "nii", "olen", "kas", "palun" }, Array.Empty<string>()),
        ("lv", new[] { "ir", "un", "nav", "ka", "bet", "arī", "ļoti", "paldies", "sveiki", "valoda", "latviešu", "kas", "vai", "tā", "es", "tu", "to", "lūdzu" }, Array.Empty<string>()),
        ("lt", new[] { "yra", "ir", "ne", "kad", "bet", "labai", "ačiū", "labas", "kalba", "lietuvių", "kaip", "arba", "šis", "aš", "tu", "tai", "prašau" }, Array.Empty<string>()),
        ("sv", new[] { "och", "att", "det", "som", "är", "inte", "för", "med", "på", "den", "ett", "jag", "du", "mycket", "tack", "hej", "språk", "svenska", "kan", "ska", "också", "översätt" }, Array.Empty<string>()),
        ("nb", new[] { "og", "at", "det", "som", "er", "ikke", "for", "med", "på", "den", "et", "jeg", "du", "veldig", "takk", "hei", "språk", "norsk", "kan", "skal", "også", "vennligst", "oversett" }, Array.Empty<string>()),
        ("da", new[] { "og", "at", "det", "som", "er", "ikke", "for", "med", "på", "den", "et", "jeg", "du", "mange", "meget", "tak", "hej", "sprog", "dansk", "kan", "skal", "også", "hedder", "oversæt" }, Array.Empty<string>()),
        ("nn", new[] { "ikkje", "og", "det", "som", "er", "for", "med", "på", "eg", "du", "svært", "takk", "hei", "språk", "nynorsk", "kan", "skal", "noreg", "sette", "om" }, Array.Empty<string>()),
        ("is", new[] { "og", "að", "er", "það", "sem", "ekki", "fyrir", "með", "en", "ég", "þú", "mjög", "takk", "halló", "tungumál", "íslenska", "getur", "þakka", "þér", "vinsamlegast" }, Array.Empty<string>()),
        ("ga", new[] { "agus", "an", "ar", "na", "go", "níl", "bhí", "mé", "tú", "seo", "sin", "chun", "leis", "dia", "duit", "teanga", "gaeilge", "tá", "aistrigh", "thoil" }, Array.Empty<string>()),
        ("gd", new[] { "agus", "an", "air", "gu", "chan", "eil", "bha", "mi", "thu", "seo", "sin", "airson", "tapadh", "leat", "cànan", "gàidhlig", "tha", "teacsa" }, Array.Empty<string>()),
        ("cy", new[] { "mae", "ac", "ar", "bod", "wedi", "cymraeg", "iaith", "helo", "diolch", "dwi", "rwy", "gyda", "am", "yn", "yr", "o", "i", "a", "y", "gyfieithu", "testun" }, Array.Empty<string>()),
        ("ca", new[] { "els", "les", "una", "amb", "això", "és", "molt", "gràcies", "hola", "llengua", "català", "pots", "per", "que", "de", "la", "el", "i", "en", "tradueix", "aquest" }, Array.Empty<string>()),
        ("gl", new[] { "unha", "isto", "moi", "grazas", "ola", "lingua", "galego", "podes", "para", "con", "que", "de", "o", "a", "os", "as", "e", "é", "traduce", "este" }, Array.Empty<string>()),
        ("eu", new[] { "eta", "ez", "dira", "bat", "hau", "baina", "oso", "kaixo", "hizkuntza", "euskara", "du", "zara", "naiz", "da", "zer", "mesedez" }, Array.Empty<string>()),
        ("af", new[] { "die", "van", "is", "nie", "vir", "met", "op", "het", "ek", "jy", "baie", "dankie", "hallo", "taal", "afrikaans", "kan", "sal", "ook", "en", "asseblief", "vertaal" }, Array.Empty<string>()),
        ("sw", new[] { "na", "ya", "kwa", "ni", "wa", "katika", "hii", "lakini", "sana", "asante", "habari", "lugha", "kiswahili", "unaweza", "mimi", "wewe", "za", "tafadhali" }, Array.Empty<string>()),
        ("so", new[] { "iyo", "waa", "in", "ka", "ku", "la", "oo", "aan", "waxaan", "mahadsanid", "salaam", "luqadda", "soomaali", "ah", "ma", "kuwa", "fadlan" }, Array.Empty<string>()),
        ("mg", new[] { "sy", "ny", "ao", "dia", "fa", "tsy", "tena", "misaotra", "salama", "fiteny", "malagasy", "aho", "ianao", "izany", "amin", "azafady" }, Array.Empty<string>()),
        ("ht", new[] { "ak", "nan", "pou", "se", "ki", "la", "li", "mwen", "ou", "sa", "anpil", "mèsi", "bonjou", "lang", "kreyòl", "kapab", "tanpri", "tradwi" }, Array.Empty<string>()),
        ("eo", new[] { "la", "kaj", "de", "en", "estas", "ne", "por", "kun", "mi", "vi", "tre", "dankon", "saluton", "lingvo", "esperanto", "povas", "ke", "oni", "multe" }, Array.Empty<string>()),
        ("sq", new[] { "dhe", "të", "në", "për", "një", "është", "nuk", "me", "shumë", "faleminderit", "përshëndetje", "gjuha", "shqip", "mund", "si", "ju", "lutem" }, Array.Empty<string>()),
        ("mt", new[] { "il", "ta", "fi", "hu", "ma", "dan", "mhux", "ħafna", "grazzi", "bonġu", "lingwa", "malti", "tista", "kif", "u", "jogħġbok" }, Array.Empty<string>()),
        ("lb", new[] { "an", "de", "den", "ass", "net", "fir", "mat", "op", "ech", "du", "vill", "merci", "moien", "sprooch", "lëtzebuergesch", "kann", "d", "glift", "iwwersetze" }, Array.Empty<string>()),
        ("jv", new[] { "lan", "ing", "kang", "sing", "iku", "karo", "ora", "dhewe", "banget", "matur", "nuwun", "sugeng", "basa", "jawa", "bisa", "aku", "kowe", "tulung" }, Array.Empty<string>()),
        ("su", new[] { "jeung", "anu", "di", "ka", "teu", "pisan", "hatur", "nuhun", "sampurasun", "basa", "sunda", "abdi", "anjeun", "tiasa", "punten" }, Array.Empty<string>()),
        ("ceb", new[] { "ang", "sa", "nga", "ug", "kay", "mga", "hindi", "ako", "ikaw", "salamat", "kumusta", "pinulongan", "cebuano", "unsaon", "palihog" }, Array.Empty<string>()),
        ("war", new[] { "an", "ha", "ngan", "nga", "ka", "mga", "diri", "akon", "ikaw", "salamat", "kumusta", "pinulongan", "waray", "alayon" }, Array.Empty<string>()),
        ("ku", new[] { "di", "ku", "bi", "ev", "ne", "ji", "bo", "pir", "spas", "silav", "ziman", "kurdî", "ez", "tu", "dikarim", "û", "kerema" }, Array.Empty<string>()),
        ("az", new[] { "və", "bir", "bu", "üçün", "ilə", "deyil", "amma", "çox", "təşəkkür", "salam", "dil", "azərbaycan", "ola", "mən", "sən", "necə", "sağ", "ol", "zəhmət" }, new[] { "tərcüm" }),
        ("uz", new[] { "va", "bir", "bu", "uchun", "bilan", "emas", "lekin", "juda", "rahmat", "salom", "til", "oʻzbek", "men", "siz", "qanday", "iltimos" }, Array.Empty<string>()),
        ("tk", new[] { "we", "bir", "bu", "üçin", "bilen", "däl", "hem", "örän", "sag", "bol", "salam", "dil", "türkmen", "men", "sen", "nähili" }, Array.Empty<string>()),
    };

    private static readonly LatinProfile[] LatinProfiles = BuildLatinProfiles();

    private static LatinProfile[] BuildLatinProfiles()
    {
        var list = new List<LatinProfile>(LatinTable.Length);
        foreach (var (code, words, prefixes) in LatinTable)
            list.Add(new LatinProfile
            {
                Code = code,
                Words = new HashSet<string>(words, StringComparer.Ordinal),
                Prefixes = prefixes,
            });
        return list.ToArray();
    }

    // ---------------------------------------------------------------- 同文字体系内的细分特征

    /// <summary>西里尔字母里各语种独有的字母 + 常用词（独有字母权重 3，常用词按词长计权重）。</summary>
    private static readonly (string Code, string Markers, string[] Words)[] CyrillicTable =
    {
        ("ru", "", new[] { "и", "в", "не", "на", "что", "это", "как", "для", "его", "она", "они", "было", "если", "только", "очень", "спасибо", "привет", "язык", "русский", "переведите", "пожалуйста" }),
        ("uk", "їєґ", new[] { "будь", "ласка", "перекладіть", "цей", "текст", "українською", "дякую", "та", "що", "це", "як", "для", "але", "дуже", "привіт", "мова", "українська", "якщо", "тільки" }),
        ("bg", "ъ", new[] { "че", "това", "как", "за", "но", "много", "благодаря", "здравей", "език", "български", "той", "беше", "ако", "само", "моля", "преведете" }),
        ("sr", "ђћљњџ", new[] { "је", "у", "не", "на", "да", "то", "као", "за", "али", "веома", "хвала", "здраво", "језик", "српски", "није", "који", "сам", "био", "такође", "молим" }),
        ("mk", "ѓќѕ", new[] { "во", "не", "на", "дека", "тоа", "како", "за", "но", "многу", "благодарам", "здраво", "јазик", "македонски", "кој", "сум", "беше", "ве", "молам" }),
        ("be", "ў", new[] { "калі", "ласка", "перакладзіце", "гэты", "тэкст", "мову", "беларускую", "дзякуй", "што", "гэта", "як", "для", "але", "вельмі", "мова", "беларуская" }),
        ("kk-Cyr1", "әғқңұһ", new[] { "және", "бұл", "үшін", "қазақ", "мен", "емес", "бірақ", "өте", "рахмет", "сәлем", "тіл", "мәтінді", "аударыңыз" }),
        ("ky", "ң", new[] { "жана", "бул", "үчүн", "кыргыз", "менен", "эмес", "бирок", "абдан", "рахмат", "салам", "тил", "которуңуз" }),
        ("mn-Cyr1", "", new[] { "болон", "энэ", "монгол", "гэж", "сайн", "баярлалаа", "хэл", "байна", "өөр", "орчуулна", "текстийг" }),
        ("tg", "ҳҷӣ", new[] { "ва", "ин", "ба", "барои", "тоҷик", "нест", "аммо", "хеле", "ташаккур", "салом", "забон", "матнро", "тарҷума" }),
        ("tt", "җ", new[] { "һәм", "бу", "өчен", "татар", "мин", "син", "түгел", "бик", "рәхмәт", "салам", "тел", "текстны", "тәрҗемә" }),
        ("ba", "ҫҙ", new[] { "һәм", "был", "өсөн", "башҡорт", "мин", "һин", "түгел", "бик", "рәхмәт", "һаумы", "тексты", "тәржемә" }),
        ("uz", "ўқғҳ", new[] { "ва", "бу", "учун", "ўзбек", "мен", "сен", "эмас", "лекин", "раҳмат", "салом", "тил", "матнни", "таржима" }),
    };

    /// <summary>阿拉伯字母里的独有字母 + 常用词。</summary>
    private static readonly (string Code, string Markers, string[] Words)[] ArabicTable =
    {
        ("ar", "", new[] { "و", "في", "من", "على", "هذا", "أن", "لا", "مع", "لكن", "جدا", "شكرا", "مرحبا", "اللغة", "العربية", "النص", "ترجم" }),
        ("ur", "ٹڈڑںھےہ", new[] { "اور", "ہے", "کے", "میں", "نہیں", "کیا", "یہ", "سے", "لیکن", "بہت", "شکریہ", "سلام", "زبان", "اردو", "ترجمہ" }),
        ("ps", "ځڅږښګڼټډړ", new[] { "او", "چې", "د", "په", "نه", "دا", "لپاره", "ډېر", "مننه", "سلام", "ژبه", "پښتو", "متن" }),
        ("sd", "ٺٻڀڄڃڪ", new[] { "۽", "آهي", "جي", "۾", "نه", "هي", "لاء", "گهڻو", "مهرباني", "سلام", "ٻولي", "سنڌي", "ترجمو" }),
        ("ckb", "ڵێڕ", new[] { "و", "لە", "کە", "ئەم", "بۆ", "نییە", "بەڵام", "زۆر", "سوپاس", "سڵاو", "زمان", "کوردی", "دەقە" }),
        ("ug", "ۆۈېڭە", new[] { "ۋە", "بۇ", "ئۈچۈن", "ئۇيغۇر", "مەن", "سىز", "ئەمەس", "رەھمەت", "سالام", "تىل", "تېكىستنى" }),
        ("fa", "پچژگک", new[] { "و", "در", "که", "این", "را", "با", "است", "برای", "نه", "اما", "بسیار", "ممنون", "سلام", "زبان", "فارسی", "متن" }),
    };

    /// <summary>天城文：印地语 / 马拉地语 / 尼泊尔语。</summary>
    private static readonly (string Code, string[] Words)[] DevanagariTable =
    {
        ("hi", new[] { "है", "और", "के", "में", "नहीं", "यह", "से", "लेकिन", "बहुत", "धन्यवाद", "नमस्ते", "भाषा", "हिंदी", "हैं", "का", "की", "कृपया" }),
        ("mr", new[] { "आहे", "आणि", "नाही", "मराठी", "मध्ये", "पण", "खूप", "धन्यवाद", "नमस्कार", "साठी", "हे", "आहेत", "च्या", "कृपया", "मजकूर" }),
        ("ne", new[] { "छ", "छन्", "होइन", "गर्न", "लाई", "पनि", "नेपाल", "र", "मा", "छैन", "धेरै", "धन्यवाद", "नमस्ते", "भाषा", "कृपया", "पाठ" }),
    };

    /// <summary>希伯来字母：意第绪语靠 װ ױ ײ 和几个高频词区分。</summary>
    private static readonly (string Code, string Markers, string[] Words)[] HebrewTable =
    {
        ("he", "", new[] { "אנא", "תרגם", "הטקסט", "הזה", "לעברית", "תודה", "שלום", "בבקשה", "אני", "אתה", "מה", "איך", "רבה" }),
        ("yi", "װױײ", new[] { "ביטע", "איבערזעצן", "דעם", "אויף", "יידיש", "דאנק", "און", "איז", "ניט", "מיט", "די", "פון", "אַ" }),
    };

    /// <summary>拉丁字母里只属于某一个语种的变音符号（短文本兜底用）。</summary>
    private static readonly (string Code, string Chars, string Reason)[] DiacriticHints =
    {
        ("eo", "ĉĝĥĵŝŭ", "世界语特有字母"),
        ("az", "ə", "阿塞拜疆语特有字母"),
        ("cs", "ěřů", "捷克语特有字母"),
        ("hu", "őű", "匈牙利语特有字母"),
        ("ro", "șț", "罗马尼亚语特有字母"),
        ("tr", "ğış", "土耳其语特有字母"),
        ("vi", "đơư", "越南语特有字母"),
        ("de", "ß", "德语特有字母"),
        ("mt", "ċġħż", "马耳他语特有字母"),
        ("cy", "ŵŷ", "威尔士语特有字母"),
        ("is", "ðþ", "冰岛语特有字母"),
        ("lv", "āēīūģķļņ", "拉脱维亚语特有字母"),
        ("lt", "ėįų", "立陶宛语特有字母"),
        ("pl", "ąęłńśź", "波兰语特有字母"),
        ("pt", "ãõ", "葡萄牙语特有字母"),
        ("es", "ñ", "西班牙语特有字母"),
        ("fr", "œ", "法语特有字母"),
        ("et", "õ", "爱沙尼亚语特有字母"),
        ("sq", "ë", "阿尔巴尼亚语特有字母"),
    };

    /// <summary>简繁异体字对：每个字符串的第 0 个是繁体，第 1 个是简体。</summary>
    private static readonly string[] ChineseVariantPairs =
    {
        "這这", "說说", "們们", "個个", "時时", "會会", "對对", "開开", "關关", "與与", "為为",
        "來来", "後后", "麼么", "樣样", "嗎吗", "誰谁", "現现", "學学", "國国", "語语", "讀读",
        "寫写", "臺台", "灣湾", "體体", "裡里", "點点", "應应", "該该", "經经", "濟济", "產产",
        "業业", "電电", "腦脑", "網网", "資资", "訊讯", "軟软", "還还", "給给", "讓让", "從从",
        "沒没", "過过", "見见", "覺觉", "錢钱", "車车", "門门", "問问", "題题", "間间", "東东",
        "書书", "錯错", "誤误", "譯译", "檔档", "設设", "確确", "認认", "選选", "擇择", "請请",
        "謝谢", "歡欢", "樂乐", "愛爱", "傳传", "統统", "觀观", "聽听", "舊旧", "難难", "際际",
        "標标", "準准", "機机", "構构", "數数", "據据", "團团", "隊队", "員员", "報报", "紙纸",
        "筆笔", "計计", "劃划", "場场", "廠厂", "廣广", "義义", "議议", "護护", "醫医", "藥药",
        "養养", "習习", "練练", "證证", "試试", "驗验", "價价", "買买", "賣卖", "貨货", "規规",
    };

    private static readonly HashSet<char> TraditionalChars = BuildVariantSet(0);
    private static readonly HashSet<char> SimplifiedChars = BuildVariantSet(1);

    private static HashSet<char> BuildVariantSet(int index)
    {
        var set = new HashSet<char>();
        foreach (var pair in ChineseVariantPairs)
            if (pair.Length >= 2) set.Add(pair[index]);
        return set;
    }

    /// <summary>粤语特有字：前一组出现一个就基本可以确定（唔、嘅、咗…），后一组要凑够两个。</summary>
    private const string CantoneseHardChars = "唔嘅咗喺啲嗰乜佢哋";
    private const string CantoneseSoftChars = "睇嚟咁攞冇咩嗮晒嘢";

    /// <summary>双向翻译时要「反着译」的拉丁文字语种：目标是英文、源文是这些语种时，翻成中文更符合直觉。</summary>
    private static readonly HashSet<string> LatinEuropean = new(StringComparer.OrdinalIgnoreCase)
    {
        "en", "fr", "de", "es", "pt", "it", "nl", "sv", "da", "nb", "nn", "fi", "is", "pl", "cs", "sk",
        "sl", "hr", "sr", "hu", "ro", "tr", "id", "ms", "vi", "tl", "ca", "gl", "eu", "et", "lv", "lt",
        "ga", "gd", "cy", "af", "sw", "eo", "sq", "mt", "lb", "az", "uz", "tk", "jv", "su", "ceb", "war", "ht",
    };

    public static DetectionResult Detect(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new DetectionResult(Languages.Other, 0, "空文本");

        int total = 0;
        int han = 0, kana = 0, hangul = 0, cyrillic = 0, arabic = 0, hebrew = 0, thai = 0, lao = 0;
        int devanagari = 0, bengali = 0, gurmukhi = 0, gujarati = 0, oriya = 0, tamil = 0;
        int telugu = 0, kannada = 0, malayalam = 0, sinhala = 0, tibetan = 0, myanmar = 0, khmer = 0;
        int georgian = 0, armenian = 0, ethiopic = 0, greek = 0, latin = 0;
        int diacritics = 0;

        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || char.IsSymbol(ch) || char.IsDigit(ch))
                continue;

            total++;
            int cp = ch;

            if (cp is (>= 0x3040 and <= 0x30FF) or (>= 0x31F0 and <= 0x31FF)) kana++;
            else if (cp is (>= 0xAC00 and <= 0xD7AF) or (>= 0x1100 and <= 0x11FF) or (>= 0x3130 and <= 0x318F)) hangul++;
            else if (cp is (>= 0x0400 and <= 0x052F)) cyrillic++;
            else if (cp is (>= 0x0600 and <= 0x06FF) or (>= 0x0750 and <= 0x077F) or (>= 0x08A0 and <= 0x08FF)
                     or (>= 0xFB50 and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF)) arabic++;
            else if (cp is >= 0x0590 and <= 0x05FF) hebrew++;
            else if (cp is >= 0x0E00 and <= 0x0E7F) thai++;
            else if (cp is >= 0x0E80 and <= 0x0EFF) lao++;
            else if (cp is >= 0x0900 and <= 0x097F) devanagari++;
            else if (cp is >= 0x0980 and <= 0x09FF) bengali++;
            else if (cp is >= 0x0A00 and <= 0x0A7F) gurmukhi++;
            else if (cp is >= 0x0A80 and <= 0x0AFF) gujarati++;
            else if (cp is >= 0x0B00 and <= 0x0B7F) oriya++;
            else if (cp is >= 0x0B80 and <= 0x0BFF) tamil++;
            else if (cp is >= 0x0C00 and <= 0x0C7F) telugu++;
            else if (cp is >= 0x0C80 and <= 0x0CFF) kannada++;
            else if (cp is >= 0x0D00 and <= 0x0D7F) malayalam++;
            else if (cp is >= 0x0D80 and <= 0x0DFF) sinhala++;
            else if (cp is >= 0x0F00 and <= 0x0FFF) tibetan++;
            else if (cp is (>= 0x1000 and <= 0x109F) or (>= 0xAA60 and <= 0xAA7F)) myanmar++;
            else if (cp is (>= 0x1780 and <= 0x17FF) or (>= 0x19E0 and <= 0x19FF)) khmer++;
            else if (cp is (>= 0x10A0 and <= 0x10FF) or (>= 0x2D00 and <= 0x2D2F)) georgian++;
            else if (cp is >= 0x0530 and <= 0x058F) armenian++;
            else if (cp is (>= 0x1200 and <= 0x139F)) ethiopic++;
            else if (cp is (>= 0x0370 and <= 0x03FF) or (>= 0x1F00 and <= 0x1FFF)) greek++;
            else if (cp is (>= 0x4E00 and <= 0x9FFF) or (>= 0x3400 and <= 0x4DBF)
                     or (>= 0xF900 and <= 0xFAFF) or (>= 0x20000 and <= 0x2A6DF)) han++;
            else if (char.IsLetter(ch))
            {
                latin++;
                if (IsStrongDiacritic(ch)) diacritics++;
            }
        }

        if (total == 0)
            return new DetectionResult(Languages.Other, 0, "没有可识别的文字");

        double R(int n) => total == 0 ? 0 : (double)n / total;

        // 1) 一望即知的独立文字体系（彼此不重叠，命中即结论）
        if (kana > 0 && (R(kana) > 0.05 || (R(han) > 0.2 && R(kana) > 0.01)))
            return new("ja", Math.Max(R(kana), 0.4), "假名");
        if (R(hangul) > 0.15) return new("ko", R(hangul), "谚文字母");
        if (R(tibetan) > 0.25) return new("bo", R(tibetan), "藏文字母");
        if (R(myanmar) > 0.25) return new("my", R(myanmar), "缅甸文字母");
        if (R(khmer) > 0.25) return new("km", R(khmer), "高棉文字母");
        if (R(thai) > 0.25) return new("th", R(thai), "泰文字母");
        if (R(lao) > 0.25) return new("lo", R(lao), "老挝文字母");
        if (R(sinhala) > 0.25) return new("si", R(sinhala), "僧伽罗文字母");
        if (R(tamil) > 0.25) return new("ta", R(tamil), "泰米尔文字母");
        if (R(telugu) > 0.25) return new("te", R(telugu), "泰卢固文字母");
        if (R(kannada) > 0.25) return new("kn", R(kannada), "卡纳达文字母");
        if (R(malayalam) > 0.25) return new("ml", R(malayalam), "马拉雅拉姆文字母");
        if (R(gujarati) > 0.25) return new("gu", R(gujarati), "古吉拉特文字母");
        if (R(gurmukhi) > 0.25) return new("pa", R(gurmukhi), "果鲁穆奇文字母");
        if (R(oriya) > 0.25) return new("or", R(oriya), "奥里亚文字母");
        if (R(georgian) > 0.25) return new("ka", R(georgian), "格鲁吉亚文字母");
        if (R(armenian) > 0.25) return new("hy", R(armenian), "亚美尼亚文字母");
        if (R(ethiopic) > 0.25) return new("am", R(ethiopic), "埃塞俄比亚文字母");
        if (R(greek) > 0.25) return new("el", R(greek), "希腊字母");

        // 2) 需要细分的共享文字体系
        if (R(hebrew) > 0.25) return PickByScript(text, R(hebrew), HebrewTable, "he", "希伯来字母");
        if (R(bengali) > 0.25) return PickBengali(text, R(bengali));
        if (R(devanagari) > 0.25) return PickByScript(text, R(devanagari), DevanagariTable, "hi", "天城文字母");
        if (R(cyrillic) > 0.25) return PickByScript(text, R(cyrillic), CyrillicTable, "ru", "西里尔字母");
        if (R(arabic) > 0.25) return PickByScript(text, R(arabic), ArabicTable, "ar", "阿拉伯字母");
        if (R(han) > 0.3) return PickHan(text, R(han));

        // 3) 拉丁字母（也兜住少量混排的欧洲语言）
        if (R(latin) > 0.3) return PickLatin(text, R(latin), latin, diacritics);

        return new DetectionResult(Languages.Other, 0, "无法判定");
    }

    // ---------------------------------------------------------------- 各文字体系的细分

    /// <summary>孟加拉文同时用于孟加拉语和阿萨姆语：阿萨姆语有独有的 ৰ / ৱ。</summary>
    private static DetectionResult PickBengali(string text, double conf)
    {
        if (text.IndexOfAny(new[] { 'ৰ', 'ৱ' }) >= 0)
            return new("as", Math.Max(conf, 0.5), "阿萨姆语特有字母");
        return new("bn", conf, "孟加拉文字母");
    }

    /// <summary>同一文字体系内：独有字母（权重 3）+ 常用词（按词长计权重），得分最高的语种胜出。</summary>
    private static DetectionResult PickByScript(
        string text, double conf, (string Code, string Markers, string[] Words)[] table, string fallback, string scriptName)
    {
        var tokens = Tokenize(text);
        string bestCode = fallback;
        double bestScore = 0;

        foreach (var (code, markers, words) in table)
        {
            double score = 0;
            foreach (var m in markers)
                if (text.IndexOf(m) >= 0 || text.IndexOf(char.ToUpperInvariant(m)) >= 0) score += 3;

            score += ScoreTokens(tokens, words);

            if (score > bestScore) { bestScore = score; bestCode = code; }
        }

        if (bestScore < 1) return new(fallback, conf, scriptName + "（未细分）");
        return new(bestCode, Math.Max(conf, Math.Min(0.95, bestScore / 12)), scriptName + "特征");
    }

    private static DetectionResult PickByScript(
        string text, double conf, (string Code, string[] Words)[] table, string fallback, string scriptName)
    {
        var tokens = Tokenize(text);
        string bestCode = fallback;
        double bestScore = 0;

        foreach (var (code, words) in table)
        {
            double score = ScoreTokens(tokens, words);
            if (score > bestScore) { bestScore = score; bestCode = code; }
        }

        if (bestScore < 1) return new(fallback, conf, scriptName + "（未细分）");
        return new(bestCode, Math.Max(conf, Math.Min(0.95, bestScore / 12)), scriptName + "特征");
    }

    /// <summary>汉字：先看粤语特有字，再看繁体 / 简体。</summary>
    private static DetectionResult PickHan(string text, double conf)
    {
        int hard = 0, soft = 0, trad = 0, simp = 0;
        foreach (var ch in text)
        {
            if (CantoneseHardChars.IndexOf(ch) >= 0) hard++;
            else if (CantoneseSoftChars.IndexOf(ch) >= 0) soft++;
            else if (TraditionalChars.Contains(ch)) trad++;
            else if (SimplifiedChars.Contains(ch)) simp++;
        }

        if (hard >= 1 || soft >= 2)
            return new("yue", Math.Max(conf, 0.5), "粤语特有字");

        if (trad >= 2 && trad > simp)
            return new(Languages.ZhTW, Math.Max(conf, 0.5), "繁体中文字");

        return new(Languages.ZhCN, conf, "中日韩文字");
    }

    private static DetectionResult PickLatin(string text, double conf, int latinLetters, int diacritics)
    {
        var tokens = Tokenize(text);
        if (tokens.Count > 0)
        {
            LatinProfile? best = null;
            double bestScore = 0;

            foreach (var p in LatinProfiles)
            {
                double score = ScoreTokens(tokens, p);
                if (score > bestScore) { bestScore = score; best = p; }
            }

            if (best is not null && bestScore >= 3)
            {
                double ratio = Math.Min(0.95, bestScore / Math.Max(6, tokens.Count));
                return new(best.Code, Math.Max(0.35, ratio), "拉丁文本特征词");
            }
        }

        // 词的证据不够时，用「只属于某个语种的变音符号」兜底（短文本、单词输入时特别有用）
        if (latinLetters > 0)
        {
            foreach (var (code, chars, reason) in DiacriticHints)
            {
                int hits = 0;
                foreach (var ch in text)
                    if (chars.IndexOf(ch) >= 0) hits++;
                if (hits == 0) continue;

                double ratio = (double)hits / latinLetters;
                if (ratio >= 0.02 || (hits >= 2 && ratio >= 0.008))
                    return new(code, Math.Min(0.9, 0.4 + ratio * 3), reason);
            }
        }

        double dRatio = latinLetters == 0 ? 0 : (double)diacritics / latinLetters;
        if (dRatio > 0.06) return new(Languages.Other, dRatio, "含变音符号的拉丁文本，未能判定语种");

        return new(Languages.En, conf, "拉丁字母（默认按英文处理）");
    }

    /// <summary>词表打分：长词比短词可信，所以按词长给权重（2 个字母的词几乎不算分）。</summary>
    private static int ScoreTokens(List<string> tokens, string[] words)
    {
        int score = 0;
        foreach (var t in tokens)
        {
            foreach (var w in words)
            {
                if (t == w) { score += Math.Max(1, w.Length - 2); break; }
                if (w.Length >= 4 && t.Length > w.Length && t.StartsWith(w, StringComparison.Ordinal))
                {
                    score += Math.Max(1, w.Length - 4);
                    break;
                }
            }
        }
        return score;
    }

    private static int ScoreTokens(List<string> tokens, LatinProfile profile)
    {
        int score = 0;
        foreach (var t in tokens)
        {
            if (profile.Words.Contains(t)) { score += Math.Max(1, t.Length - 2); continue; }

            foreach (var prefix in profile.Prefixes)
                if (t.Length > prefix.Length && t.StartsWith(prefix, StringComparison.Ordinal))
                {
                    score += Math.Max(1, prefix.Length - 3);
                    break;
                }
        }
        return score;
    }

    /// <summary>
    /// 分词：字母 + 组合符号算词内字符，空白 / 标点 / 数字算分隔。
    /// 天城文、阿拉伯文的元音符号是组合符号，必须跟着上一个字母走，否则词形就散了。
    /// </summary>
    private static List<string> Tokenize(string text)
    {
        var list = new List<string>();
        var sb = new StringBuilder();

        foreach (var ch in text)
        {
            var category = char.GetUnicodeCategory(ch);
            bool wordChar = char.IsLetter(ch)
                            || category == System.Globalization.UnicodeCategory.NonSpacingMark
                            || category == System.Globalization.UnicodeCategory.SpacingCombiningMark;

            if (wordChar)
            {
                if (sb.Length > 0 || char.IsLetter(ch)) sb.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                if (sb.Length > 1) list.Add(sb.ToString());
                sb.Clear();
            }
        }

        if (sb.Length > 1) list.Add(sb.ToString());
        if (list.Count > 300) list.RemoveRange(300, list.Count - 300);
        return list;
    }

    private static bool IsStrongDiacritic(char ch)
    {
        const string set = "ãõçìíîòóùúâêôûëïüáéđșțğıİąęłżźńćươữặằắẳầẩẫậèéẻêềếểễệìíỉĩòóỏõồộổờởỡợùúủũừứửữỳýỷỹňšžčřěůťďľĺŕôäöåæøċġħ";
        return set.IndexOf(ch) >= 0;
    }

    private static bool IsChinese(string? code)
        => code == Languages.ZhCN || code == Languages.ZhTW || code == "yue";

    /// <summary>
    /// 双向翻译的目标语言：当源语言与目标语言明显相同（中英之间）时，切换到另一种。
    /// </summary>
    public static string? BidirectionalTarget(string detectedCode, string targetCode)
    {
        bool targetIsZh = IsChinese(targetCode);
        bool sourceIsZh = IsChinese(detectedCode);

        if (targetIsZh && (sourceIsZh || detectedCode == "ja" || detectedCode == "ko"))
            return Languages.En;
        if (targetCode == Languages.En && LatinEuropean.Contains(detectedCode))
            return Languages.ZhCN;
        if (!targetIsZh && targetCode != Languages.En && detectedCode == targetCode)
            return Languages.ZhCN;

        return null;
    }
}
