using System.Text.Json;

namespace BuzzerGames.Core.Taboo;

/// <summary>The two halves of the deck. A game is played with one of them.</summary>
public enum TabooColor { Pink, Blue }

/// <summary>One card: the word to guess, the five words that can't be said, and which half of the deck it belongs to.</summary>
public sealed record TabooCard(string Word, IReadOnlyList<string> Taboo, TabooColor Color);

public interface ITabooContent
{
    /// <summary>A random card of this color that hasn't been used, and marks it used. Null when there are none left: cards only come back on a reset.</summary>
    TabooCard? Draw(Random rng, TabooColor color);

    int Fresh(TabooColor color);
    int Total(TabooColor color);

    /// <summary>Makes the used cards of one color (or of both) fresh again.</summary>
    void ResetUsed(TabooColor? color = null);
}

/// <summary>
/// The card bank, kept in <c>taboo/bank.json</c> in the data folder (the Volume on Railway) once it has been edited, and until then the
/// cards that ship with the program. Which cards have been used is kept in <c>taboo/used.json</c>.
/// </summary>
public sealed class FolderTabooContent : ITabooContent
{
    public const int WordMaxLength = 40;
    public const int TabooCount = 5;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private readonly object _gate = new();
    private readonly string _folder;
    private List<TabooCard> _cards;
    private HashSet<string> _used;

    public FolderTabooContent(string dataFolder)
    {
        _folder = Path.Combine(dataFolder, "taboo");
        _cards = ReadFile<List<TabooCard>>(BankPath) is { Count: > 0 } saved ? saved : Starters();
        _used = [.. ReadFile<List<string>>(UsedPath) ?? []];
    }

    private string BankPath => Path.Combine(_folder, "bank.json");
    private string UsedPath => Path.Combine(_folder, "used.json");

    public IReadOnlyList<TabooCard> Cards
    {
        get { lock (_gate) return [.. _cards.OrderBy(c => c.Word, StringComparer.OrdinalIgnoreCase)]; }
    }

    public int Total(TabooColor color)
    {
        lock (_gate) return _cards.Count(c => c.Color == color);
    }

    public int Fresh(TabooColor color)
    {
        lock (_gate) return _cards.Count(c => c.Color == color && !_used.Contains(Key(c.Word)));
    }

    public TabooCard? Draw(Random rng, TabooColor color)
    {
        lock (_gate)
        {
            var fresh = _cards.Where(c => c.Color == color && !_used.Contains(Key(c.Word))).ToList();
            if (fresh.Count == 0) return null;
            var card = fresh[rng.Next(fresh.Count)];
            _used.Add(Key(card.Word));
            SaveUsed();
            return card;
        }
    }

    public void ResetUsed(TabooColor? color = null)
    {
        lock (_gate)
        {
            if (color is null) _used.Clear();
            else foreach (var c in _cards.Where(c => c.Color == color)) _used.Remove(Key(c.Word));
            SaveUsed();
        }
    }

    // ---- the card editor ----

    /// <summary>
    /// What two spellings of the same answer have in common: letters and digits only, ignoring case and a plural "s".
    /// So "Brownie", "BROWNIES" and "brown-ie" are all one card.
    /// </summary>
    public static string Key(string word)
    {
        var key = new string([.. (word ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
        return key.Length > 3 && key.EndsWith('S') && !key.EndsWith("SS") ? key[..^1] : key;
    }

    /// <summary>The card that already answers to this word, if there is one.</summary>
    public TabooCard? Find(string word)
    {
        var key = Key(word);
        if (key.Length == 0) return null;
        lock (_gate) return _cards.FirstOrDefault(c => Key(c.Word) == key);
    }

    /// <summary>
    /// Adds a card, or rewrites the card <paramref name="replacing"/>. Returns why not, or null when it was saved.
    /// With no color given, a new card goes to whichever half of the deck is smaller.
    /// </summary>
    public string? Save(string word, IEnumerable<string> taboo, TabooColor? color = null, string? replacing = null)
    {
        var answer = Tidy(word).ToUpperInvariant();
        var words = (taboo ?? []).Select(Tidy).Where(t => t.Length > 0).ToList();
        if (Key(answer).Length == 0) return "Type the word to guess.";
        if (answer.Length > WordMaxLength || words.Any(t => t.Length > WordMaxLength)) return $"Keep each word under {WordMaxLength} letters.";
        if (words.Count != TabooCount) return $"A card needs exactly {TabooCount} taboo words ({words.Count} so far).";
        if (words.Select(Key).Distinct().Count() != words.Count) return "Two of the taboo words are the same.";
        var wasted = words.FirstOrDefault(t => GivesAway(answer, t));
        if (wasted is not null) return $"“{wasted}” is part of the answer, so it's already off limits. Pick a different word.";

        lock (_gate)
        {
            var old = replacing is null ? null : _cards.FirstOrDefault(c => Key(c.Word) == Key(replacing));
            var clash = _cards.FirstOrDefault(c => !ReferenceEquals(c, old) && Key(c.Word) == Key(answer));
            if (clash is not null) return $"There's already a card for {clash.Word}.";
            var half = color ?? old?.Color ?? (Total(TabooColor.Pink) <= Total(TabooColor.Blue) ? TabooColor.Pink : TabooColor.Blue);
            var card = new TabooCard(answer, words, half);
            if (old is null) _cards.Add(card);
            else
            {
                _cards[_cards.IndexOf(old)] = card;
                if (_used.Remove(Key(old.Word))) { _used.Add(Key(answer)); SaveUsed(); }
            }
            SaveBank();
            return null;
        }
    }

    /// <summary>True when a taboo word is a word of the answer, or the front or back of one (Rain for RAINBOW).</summary>
    public static bool GivesAway(string answer, string taboo)
    {
        var t = Key(taboo);
        if (t == Key(answer)) return true;
        return answer.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Select(Key)
            .Any(part => part == t || (t.Length >= 3 && (part.StartsWith(t) || part.EndsWith(t))));
    }

    /// <summary>
    /// Adds many cards, one per line: <c>WORD | taboo | taboo | taboo | taboo | taboo</c> (commas work too).
    /// Returns how many went in, and a reason for each line that didn't.
    /// </summary>
    public (int Added, IReadOnlyList<string> Skipped) Import(string text)
    {
        var added = 0;
        var skipped = new List<string>();
        foreach (var line in (text ?? "").Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(line.Contains('|') ? '|' : ',', StringSplitOptions.TrimEntries);
            var error = Save(parts[0], parts.Skip(1));
            if (error is null) added++;
            else skipped.Add($"{parts[0]}: {error}");
        }
        return (added, skipped);
    }

    public bool Remove(string word)
    {
        lock (_gate)
        {
            var removed = _cards.RemoveAll(c => Key(c.Word) == Key(word)) > 0;
            if (removed) SaveBank();
            return removed;
        }
    }

    private static string Tidy(string? text) => string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // ---- files ----

    private static List<TabooCard> Starters()
    {
        var assembly = typeof(FolderTabooContent).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("Taboo.cards.json", StringComparison.OrdinalIgnoreCase))
                   ?? throw new InvalidOperationException("The starter Taboo cards are missing from the program.");
        using var stream = assembly.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<List<TabooCard>>(stream, Json) ?? [];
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

    private void SaveBank() => Write(BankPath, _cards);

    private void SaveUsed() => Write(UsedPath, _used.ToList());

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
