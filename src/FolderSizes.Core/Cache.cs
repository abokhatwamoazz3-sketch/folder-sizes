using System.Text.Json;

namespace FolderSizes.Core;

/// <summary>
/// Keeps the last results so reopening a folder shows its sizes at once,
/// marked with their age, while a fresh scan is one click away.
/// </summary>
public sealed class ResultCache
{
    public const int MaxEntries = 40;
    private readonly string _file;
    private Dictionary<string, ScanResult> _items = new(StringComparer.OrdinalIgnoreCase);

    public ResultCache(string file)
    {
        _file = file;
        Load();
    }

    public static string DefaultFile(string localAppData) => Path.Combine(localAppData, "FolderSizes", "cache.json");

    public static string Key(string path) => path.TrimEnd('\\', '/') is var t && t.Length > 0 ? t : path;

    public ScanResult? Get(string path) => _items.TryGetValue(Key(path), out var r) ? r : null;

    public void Put(ScanResult r)
    {
        if (r.Cancelled) return;
        _items[Key(r.Root)] = r;
        if (_items.Count > MaxEntries)
            foreach (var old in _items.OrderBy(kv => kv.Value.Finished).Take(_items.Count - MaxEntries).Select(kv => kv.Key).ToList())
                _items.Remove(old);
        Save();
    }

    public int Count => _items.Count;

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var list = JsonSerializer.Deserialize<List<ScanResult>>(File.ReadAllText(_file));
            if (list == null) return;
            foreach (var r in list) _items[Key(r.Root)] = r;
        }
        catch (JsonException) { _items.Clear(); } // a damaged cache is simply rebuilt
        catch (IOException) { }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items.Values.ToList()));
            File.Move(tmp, _file, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static string Age(DateTime finishedUtc, DateTime nowUtc)
    {
        var a = nowUtc - finishedUtc;
        if (a.TotalMinutes < 1) return "just now";
        if (a.TotalHours < 1) return $"{(int)a.TotalMinutes} min ago";
        if (a.TotalDays < 1) return $"{(int)a.TotalHours} h ago";
        return $"{(int)a.TotalDays} day(s) ago";
    }
}
