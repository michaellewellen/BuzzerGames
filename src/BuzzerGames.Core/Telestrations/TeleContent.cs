using System.Text.Json;

namespace BuzzerGames.Core.Telestrations;

public interface ITeleContent
{
    /// <summary>This many different words, unused ones first.</summary>
    IReadOnlyList<string> Deal(Random rng, int count);

    /// <summary>A word that somebody actually got: it won't be dealt again until the rest have had a turn.</summary>
    void MarkUsed(string word);
}

/// <summary>
/// The word bank, kept in <c>telestrations/words.json</c> in the data folder once it has been edited, and until then the words that
/// ship with the program. Used words are kept in <c>telestrations/used.json</c>.
/// </summary>
public sealed class FolderTeleContent : ITeleContent
{
    public const int WordMaxLength = 40;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _folder;
    private readonly List<string> _words;
    private readonly HashSet<string> _used;

    public FolderTeleContent(string dataFolder)
    {
        _folder = Path.Combine(dataFolder, "telestrations");
        _words = Read(BankPath) is { Count: > 0 } saved ? saved : Starters();
        _used = new HashSet<string>(Read(UsedPath) ?? [], StringComparer.OrdinalIgnoreCase);
    }

    private string BankPath => Path.Combine(_folder, "words.json");
    private string UsedPath => Path.Combine(_folder, "used.json");

    public IReadOnlyList<string> Words
    {
        get { lock (_gate) return [.. _words.Order(StringComparer.OrdinalIgnoreCase)]; }
    }

    public int UsedCount
    {
        get { lock (_gate) return _words.Count(_used.Contains); }
    }

    public IReadOnlyList<string> Deal(Random rng, int count)
    {
        lock (_gate)
        {
            // Too few fresh words for this table: start the bank over.
            if (_words.Count(w => !_used.Contains(w)) < count) { _used.Clear(); Write(UsedPath, _used.ToList()); }
            var pool = _words.Where(w => !_used.Contains(w)).ToArray();
            rng.Shuffle(pool);
            if (pool.Length >= count) return pool[..count];
            return [.. Enumerable.Range(0, count).Select(i => pool.Length == 0 ? "Mystery" : pool[i % pool.Length])];
        }
    }

    public void MarkUsed(string word)
    {
        lock (_gate)
        {
            if (_used.Add(word)) Write(UsedPath, _used.ToList());
        }
    }

    public void ResetUsed()
    {
        lock (_gate) { _used.Clear(); Write(UsedPath, _used.ToList()); }
    }

    /// <summary>Returns why not, or null when the word was added.</summary>
    public string? Add(string text)
    {
        var word = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (word.Length == 0) return "Type a word.";
        if (word.Length > WordMaxLength) return $"Keep it under {WordMaxLength} letters.";
        lock (_gate)
        {
            var clash = _words.FirstOrDefault(w => Key(w) == Key(word));
            if (clash is not null) return $"“{clash}” is already in the bank.";
            _words.Add(word);
            Write(BankPath, _words);
            return null;
        }
    }

    public void Remove(string word)
    {
        lock (_gate)
        {
            if (_words.RemoveAll(w => Key(w) == Key(word)) > 0) Write(BankPath, _words);
        }
    }

    /// <summary>Letters and digits only, ignoring case, so "Snow-man" and "snowman" are one word.</summary>
    public static string Key(string word) => new([.. word.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

    private static List<string> Starters()
    {
        var assembly = typeof(FolderTeleContent).Assembly;
        var name = assembly.GetManifestResourceNames().First(n => n.EndsWith("Telestrations.words.json", StringComparison.OrdinalIgnoreCase));
        using var stream = assembly.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<List<string>>(stream) ?? [];
    }

    private static List<string>? Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private void Write(string path, object value)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Json));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep playing; the change just won't survive a restart.
        }
    }
}
