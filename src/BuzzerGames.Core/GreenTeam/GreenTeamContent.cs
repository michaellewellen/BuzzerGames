using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuzzerGames.Core.GreenTeam;

/// <summary>
/// The question cards in play: the built-in ones plus any you add, minus any you take out, and a memory of which cards have been dealt so they
/// don't come round again until you reset it. With a data folder (the Volume on Railway) the additions, removals and the used list survive
/// restarts; without one (the checks) it all lives in memory.
/// </summary>
public sealed class GtContent
{
    public const int PromptMaxLength = 120;
    public const int OptionMaxLength = 40;
    public const string Blank = "____";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private sealed class SavedBank
    {
        public List<SavedCard> Custom { get; set; } = [];
        public List<string> Removed { get; set; } = [];
    }

    private sealed class SavedCard
    {
        public string Id { get; set; } = "";
        public GtKind Kind { get; set; }
        public string Prompt { get; set; } = "";
        public List<string> Options { get; set; } = [];
    }

    private readonly object _gate = new();
    private readonly string? _folder;
    private readonly List<GtQuestion> _custom = [];
    private readonly HashSet<string> _removed = [];
    private readonly HashSet<string> _used = [];

    public GtContent(string? dataFolder = null)
    {
        _folder = dataFolder;
        if (_folder is null) return;
        lock (_gate)
        {
            if (ReadFile<SavedBank>(BankPath) is { } bank)
            {
                foreach (var c in bank.Custom)
                    if (!string.IsNullOrWhiteSpace(c.Id) && !string.IsNullOrWhiteSpace(c.Prompt))
                        _custom.Add(new GtQuestion(c.Id, c.Kind, c.Prompt, [.. c.Options]));
                foreach (var id in bank.Removed) _removed.Add(id);
            }
            foreach (var id in ReadFile<List<string>>(UsedPath) ?? []) _used.Add(id);
        }
    }

    private string BankPath => Path.Combine(_folder ?? "", "bank.json");
    private string UsedPath => Path.Combine(_folder ?? "", "used.json");

    // ----------------------------------------------------------------------------------- reading

    public IReadOnlyList<GtQuestion> All()
    {
        lock (_gate) return Active();
    }

    public IReadOnlyList<GtQuestion> Cards(GtKind kind)
    {
        lock (_gate) return [.. Active().Where(q => q.Kind == kind)];
    }

    public int Total(GtKind kind) => Cards(kind).Count;

    public int FreshCount(GtKind kind)
    {
        lock (_gate) return Active().Count(q => q.Kind == kind && !_used.Contains(q.Id));
    }

    public bool IsUsed(string id)
    {
        lock (_gate) return _used.Contains(id);
    }

    public bool IsCustom(string id)
    {
        lock (_gate) return _custom.Any(q => q.Id == id);
    }

    public int RemovedBuiltInCount
    {
        get { lock (_gate) return GtBank.All.Count(q => _removed.Contains(q.Id)); }
    }

    private List<GtQuestion> Active() => [.. GtBank.All.Where(q => !_removed.Contains(q.Id)), .. _custom];

    // ----------------------------------------------------------------------------------- dealing

    /// <summary>
    /// Five cards of each kind that haven't been dealt yet (in any game, until the reset), in random order within a kind. If a kind has run out of fresh
    /// cards, the used ones fill the gap, only as many as needed. Every card dealt is remembered.
    /// </summary>
    public List<GtQuestion> Deal(Random rng, int perKind)
    {
        lock (_gate)
        {
            var active = Active();
            var deal = new List<GtQuestion>();
            foreach (var kind in Enum.GetValues<GtKind>())
            {
                var ofKind = active.Where(q => q.Kind == kind).ToList();
                var fresh = ofKind.Where(q => !_used.Contains(q.Id)).OrderBy(_ => rng.Next()).ToList();
                if (fresh.Count < perKind)
                    fresh.AddRange(ofKind.Where(q => _used.Contains(q.Id)).OrderBy(_ => rng.Next()));
                deal.AddRange(fresh.Take(perKind));
            }
            foreach (var q in deal) _used.Add(q.Id);
            SaveUsed();
            return deal;
        }
    }

    public void ResetUsed()
    {
        lock (_gate)
        {
            _used.Clear();
            SaveUsed();
        }
    }

    // ----------------------------------------------------------------------------------- the questions page

    /// <summary>
    /// Adds a card. Multiple choice needs a question and exactly three different answers; this-or-that needs exactly two things (the card
    /// is "A or B?"); a fill-in needs a sentence with a blank (a "____" is added if it's missing). Returns an error message, or null when it was added.
    /// </summary>
    public string? Add(GtKind kind, string? prompt, IEnumerable<string?> options)
    {
        var opts = options.Select(Collapse).Where(o => o.Length > 0).ToList();
        string text;
        switch (kind)
        {
            case GtKind.ThisOrThat:
                if (opts.Count != 2 || opts[0].Equals(opts[1], StringComparison.OrdinalIgnoreCase)) return "A this-or-that card needs two different things.";
                text = $"{opts[0]} or {opts[1]}?";
                break;
            case GtKind.MultipleChoice:
                text = Collapse(prompt);
                if (text.Length == 0) return "Write the question.";
                if (opts.Count != 3 || opts.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3) return "A multiple-choice card needs exactly three different answers.";
                break;
            default:
                text = Collapse(prompt);
                if (text.Length == 0) return "Write the phrase with a blank, like Super ____.";
                if (!text.Contains(Blank)) text += " " + Blank;
                opts = [];
                break;
        }
        if (text.Length > PromptMaxLength) return $"That's too long ({PromptMaxLength} characters at most).";
        if (opts.Any(o => o.Length > OptionMaxLength)) return $"An answer is too long ({OptionMaxLength} characters at most).";

        lock (_gate)
        {
            if (Active().Any(q => string.Equals(q.Prompt, text, StringComparison.OrdinalIgnoreCase))) return "That card is already there.";
            _custom.Add(new GtQuestion("c" + Guid.NewGuid().ToString("N")[..8], kind, text, opts));
            SaveBank();
            return null;
        }
    }

    /// <summary>
    /// Adds many cards, one per line: <c>mc | question | answer | answer | answer</c>, <c>tt | this | that</c>, <c>fi | sentence with a blank</c>.
    /// Lines that don't work come back as messages.
    /// </summary>
    public (int Added, List<string> Problems) Import(string? text)
    {
        var added = 0;
        var problems = new List<string>();
        foreach (var raw in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split('|').Select(p => p.Trim()).ToList();
            var tag = parts[0].ToLowerInvariant();
            GtKind kind;
            if (tag.StartsWith("mc") || tag.StartsWith("multi")) kind = GtKind.MultipleChoice;
            else if (tag.StartsWith("tt") || tag.StartsWith("this")) kind = GtKind.ThisOrThat;
            else if (tag.StartsWith("fi") || tag.StartsWith("fill")) kind = GtKind.FillIn;
            else { problems.Add($"“{Short(line)}”: start the line with mc, tt or fi."); continue; }
            var rest = parts.Skip(1).ToList();
            var error = kind switch
            {
                GtKind.MultipleChoice when rest.Count >= 1 => Add(kind, rest[0], rest.Skip(1)),
                GtKind.ThisOrThat => Add(kind, null, rest),
                GtKind.FillIn when rest.Count >= 1 => Add(kind, rest[0], []),
                _ => "Not enough parts on that line.",
            };
            if (error is null) added++; else problems.Add($"“{Short(line)}”: {error}");
        }
        return (added, problems);
    }

    /// <summary>Takes a card out of play for good (built-in ones can be brought back). Each kind keeps at least five so a game can always be dealt.</summary>
    public string? Remove(string id)
    {
        lock (_gate)
        {
            var card = Active().FirstOrDefault(q => q.Id == id);
            if (card is null) return null;
            if (Active().Count(q => q.Kind == card.Kind) <= GreenTeamGame.PerKind) return $"Keep at least {GreenTeamGame.PerKind} cards of each kind.";
            if (_custom.RemoveAll(q => q.Id == id) == 0) _removed.Add(id);
            _used.Remove(id);
            SaveBank();
            SaveUsed();
            return null;
        }
    }

    /// <summary>Puts back every built-in card that was removed.</summary>
    public void RestoreBuiltIns()
    {
        lock (_gate)
        {
            _removed.Clear();
            SaveBank();
        }
    }

    private static string Collapse(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Short(string s) => s.Length <= 40 ? s : s[..40] + "…";

    // ----------------------------------------------------------------------------------- files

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

    private void SaveBank() => Write(BankPath, new SavedBank
    {
        Custom = [.. _custom.Select(q => new SavedCard { Id = q.Id, Kind = q.Kind, Prompt = q.Prompt, Options = [.. q.Options] })],
        Removed = [.. _removed],
    });

    private void SaveUsed() => Write(UsedPath, _used.ToList());

    private void Write(string path, object value)
    {
        if (_folder is null) return;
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
