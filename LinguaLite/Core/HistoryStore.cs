using System.Text.Encodings.Web;
using System.Text.Json;

using System.IO;

namespace LinguaLite.Core;

public sealed class HistoryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public string SourceLang { get; set; } = Languages.Auto;
    public string TargetLang { get; set; } = Languages.ZhCN;
    public string SourceText { get; set; } = "";
    public string TranslatedText { get; set; } = "";
    public string Model { get; set; } = "";
    public DateTime At { get; set; } = DateTime.Now;
    public bool Starred { get; set; }
    public int LatencyMs { get; set; }
}

public sealed class HistoryStore
{
    private const int MaxItems = 400;

    private readonly string _path = AppPaths.HistoryFile;
    private readonly List<HistoryItem> _items = new();
    private bool _loaded;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public List<HistoryItem> Items
    {
        get
        {
            EnsureLoaded();
            return _items;
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;

        try
        {
            if (!File.Exists(_path)) return;
            var text = File.ReadAllText(_path);
            if (string.IsNullOrWhiteSpace(text)) return;

            var list = JsonSerializer.Deserialize<List<HistoryItem>>(text, JsonOptions);
            if (list is null) return;

            list.RemoveAll(x => string.IsNullOrEmpty(x.SourceText) && string.IsNullOrEmpty(x.TranslatedText));
            foreach (var item in list)
                if (string.IsNullOrEmpty(item.Id)) item.Id = Guid.NewGuid().ToString("n");

            _items.AddRange(list);
            Trim();
        }
        catch
        {
            _items.Clear();
        }
    }

    public void Add(HistoryItem item)
    {
        EnsureLoaded();
        _items.Insert(0, item);
        Trim();
        Save();
    }

    public void ToggleStar(HistoryItem item)
    {
        EnsureLoaded();
        item.Starred = !item.Starred;
        Save();
    }

    public void Remove(HistoryItem item)
    {
        EnsureLoaded();
        _items.RemoveAll(x => x.Id == item.Id);
        Save();
    }

    public void ClearUnstarred()
    {
        EnsureLoaded();
        _items.RemoveAll(x => !x.Starred);
        Save();
    }

    public void ClearAll()
    {
        EnsureLoaded();
        _items.Clear();
        Save();
    }

    public List<HistoryItem> Search(string? query, bool starredOnly = false)
    {
        var items = Items;
        IEnumerable<HistoryItem> q = items;
        if (starredOnly) q = q.Where(x => x.Starred);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var needle = query.Trim();
            q = q.Where(x => Contain(x.SourceText, needle) || Contain(x.TranslatedText, needle) || Contain(x.Model, needle));
        }

        return q.Take(200).ToList();
    }

    private static bool Contain(string? haystack, string needle) =>
        haystack is not null && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private void Trim()
    {
        if (_items.Count <= MaxItems) return;

        // 优先保留收藏项
        var keep = _items.Where(x => x.Starred).Take(MaxItems).ToList();
        if (keep.Count < MaxItems)
            keep.AddRange(_items.Where(x => !x.Starred).Take(MaxItems - keep.Count));

        _items.Clear();
        _items.AddRange(keep);
    }

    private void Save()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items, JsonOptions));
            if (File.Exists(_path)) File.Delete(_path);
            File.Move(tmp, _path);
        }
        catch { /* 历史写失败不影响翻译功能 */ }
    }
}
