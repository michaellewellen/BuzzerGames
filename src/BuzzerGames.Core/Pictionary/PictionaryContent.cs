using System.Reflection;
using System.Text.Json;

namespace BuzzerGames.Core.Pictionary;

/// <summary>The word bank: five lists, and a memory of which words have been drawn so they don't come round again too soon.</summary>
public interface IPictionaryContent
{
    /// <summary>A random word of this kind that hasn't been drawn yet. When every word has been drawn, they all become fresh again.</summary>
    string Pick(Random rng, PictCategory category, ICollection<string>? avoid = null);

    /// <summary>A word was actually drawn, so it stays out until the rest have had their turn. (Words that only appeared on a card go back in the shuffle.)</summary>
    void MarkUsed(PictCategory category, string word);
}

/// <summary>
/// The bank, kept in <c>pictionary/bank.json</c> in the data folder (the Volume on Railway) once it has been edited, and until then the
/// starter words that ship with the program. Which words have been drawn is kept in <c>pictionary/used.json</c>.
/// </summary>
public sealed class FolderPictionaryContent : IPictionaryContent
{
    public const int WordMaxLength = 40;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private readonly object _gate = new();
    private readonly string _folder;
    private Dictionary<string, List<string>> _bank = new();
    private Dictionary<string, HashSet<string>> _used = new();

    public FolderPictionaryContent(string dataFolder)
    {
        _folder = Path.Combine(dataFolder, "pictionary");
        lock (_gate)
        {
            _bank = ReadFile<Dictionary<string, List<string>>>(BankPath) is { Count: > 0 } saved ? Normalize(saved) : Starters();
            var used = ReadFile<Dictionary<string, List<string>>>(UsedPath) ?? new();
            _used = used.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value, StringComparer.OrdinalIgnoreCase));
        }
    }

    private string BankPath => Path.Combine(_folder, "bank.json");
    private string UsedPath => Path.Combine(_folder, "used.json");

    public IReadOnlyList<string> Words(PictCategory category)
    {
        lock (_gate) return [.. _bank.GetValueOrDefault(PictCategories.Key(category)) ?? []];
    }

    public int UsedCount(PictCategory category)
    {
        lock (_gate)
        {
            var key = PictCategories.Key(category);
            var words = _bank.GetValueOrDefault(key) ?? [];
            return _used.TryGetValue(key, out var used) ? words.Count(w => used.Contains(w)) : 0;
        }
    }

    public string Pick(Random rng, PictCategory category, ICollection<string>? avoid = null)
    {
        lock (_gate)
        {
            var key = PictCategories.Key(category);
            var words = _bank.GetValueOrDefault(key) ?? [];
            if (words.Count == 0) return PictCategories.Name(category);

            var used = _used.TryGetValue(key, out var u) ? u : [];
            var fresh = words.Where(w => !used.Contains(w) && (avoid is null || !avoid.Contains(w, StringComparer.OrdinalIgnoreCase))).ToList();
            if (fresh.Count == 0)
            {
                // Every word has had its turn: start the list over (keeping the previous few out if there are enough to choose from).
                _used[key] = [];
                SaveUsed();
                fresh = words.Where(w => avoid is null || !avoid.Contains(w, StringComparer.OrdinalIgnoreCase)).ToList();
                if (fresh.Count == 0) fresh = [.. words];
            }
            return fresh[rng.Next(fresh.Count)];
        }
    }

    public void MarkUsed(PictCategory category, string word)
    {
        lock (_gate)
        {
            var key = PictCategories.Key(category);
            if (!_used.TryGetValue(key, out var used)) _used[key] = used = new(StringComparer.OrdinalIgnoreCase);
            if (used.Add(word)) SaveUsed();
        }
    }

    // ---- the word-bank page ----

    /// <summary>Adds words (one per line, or separated by commas). Returns how many were new.</summary>
    public int Add(PictCategory category, string text)
    {
        lock (_gate)
        {
            var list = ListFor(category);
            var added = 0;
            foreach (var raw in (text ?? "").Split(['\n', '\r', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
            {
                var word = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (word.Length == 0 || word.Length > WordMaxLength) continue;
                if (_bank.Values.Any(l => l.Contains(word, StringComparer.OrdinalIgnoreCase))) continue;   // a word lives in one list only
                list.Add(word);
                added++;
            }
            if (added > 0) SaveBank();
            return added;
        }
    }

    public bool Remove(PictCategory category, string word)
    {
        lock (_gate)
        {
            var list = ListFor(category);
            var removed = list.RemoveAll(w => string.Equals(w, word, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) SaveBank();
            return removed;
        }
    }

    public void ResetUsed()
    {
        lock (_gate)
        {
            _used = new();
            SaveUsed();
        }
    }

    /// <summary>Throws away every edit and goes back to the words that came with the program.</summary>
    public void ResetToStarters()
    {
        lock (_gate)
        {
            _bank = Starters();
            _used = new();
            SaveBank();
            SaveUsed();
        }
    }

    private List<string> ListFor(PictCategory category)
    {
        var key = PictCategories.Key(category);
        if (!_bank.TryGetValue(key, out var list)) _bank[key] = list = [];
        return list;
    }

    // ---- files ----

    private static Dictionary<string, List<string>> Normalize(Dictionary<string, List<string>> bank)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in PictCategories.All)
            result[PictCategories.Key(c)] = bank.TryGetValue(PictCategories.Key(c), out var l) ? [.. l.Where(w => !string.IsNullOrWhiteSpace(w))] : [];
        return result;
    }

    private static Dictionary<string, List<string>> Starters()
    {
        var assembly = typeof(FolderPictionaryContent).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("Pictionary.words.json", StringComparison.OrdinalIgnoreCase))
                   ?? throw new InvalidOperationException("The starter Pictionary words are missing from the program.");
        using var stream = assembly.GetManifestResourceStream(name)!;
        return Normalize(JsonSerializer.Deserialize<Dictionary<string, List<string>>>(stream, Json) ?? new());
    }

    private static T? ReadFile<T>(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : default;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return default;
        }
    }

    private void SaveBank() => Write(BankPath, _bank);

    private void SaveUsed() => Write(UsedPath, _used.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()));

    private void Write(string path, object value)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep playing; the change just won't survive a restart.
        }
    }
}
