using System.Text.Json;

namespace BuzzerGames.Core.Zinger;

/// <summary>
/// The setups in play: the built-in ones plus yours, with edits and removals, and a memory of which have been used so they don't come
/// round again until reset. With a data folder (the Railway Volume) all of it survives restarts.
/// </summary>
public sealed class ZgContent
{
    public const int PromptMaxLength = 140;
    public const int AnswerMaxLength = ZingerGame.AnswerMaxLength;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private sealed class SavedBank
    {
        public List<ZgPrompt> Custom { get; set; } = [];     // added, or a built-in that was edited (same id)
        public List<string> Removed { get; set; } = [];
    }

    private readonly object _gate = new();
    private readonly string? _folder;
    private readonly List<ZgPrompt> _custom = [];
    private readonly HashSet<string> _removed = [];
    private readonly HashSet<string> _used = [];

    public ZgContent(string? dataFolder = null)
    {
        _folder = dataFolder;
        if (_folder is null) return;
        if (ReadFile<SavedBank>(BankPath) is { } bank)
        {
            _custom.AddRange(bank.Custom.Where(c => !string.IsNullOrWhiteSpace(c.Id) && !string.IsNullOrWhiteSpace(c.Prompt)));
            _removed.UnionWith(bank.Removed);
        }
        _used.UnionWith(ReadFile<List<string>>(UsedPath) ?? []);
    }

    private string BankPath => Path.Combine(_folder ?? "", "bank.json");
    private string UsedPath => Path.Combine(_folder ?? "", "used.json");

    public IReadOnlyList<ZgPrompt> All() { lock (_gate) return Active(); }
    public int FreshCount { get { lock (_gate) return Active().Count(p => !_used.Contains(p.Id)); } }
    public bool IsUsed(string id) { lock (_gate) return _used.Contains(id); }
    public int RemovedBuiltInCount { get { lock (_gate) return ZgBank.All.Count(p => _removed.Contains(p.Id)); } }

    private List<ZgPrompt> Active()
    {
        var edited = _custom.ToDictionary(p => p.Id);
        var builtIn = ZgBank.All.Where(p => !_removed.Contains(p.Id)).Select(p => edited.GetValueOrDefault(p.Id, p)).ToList();
        var ids = ZgBank.All.Select(p => p.Id).ToHashSet();
        return [.. builtIn, .. _custom.Where(p => !ids.Contains(p.Id))];
    }

    /// <summary>
    /// <paramref name="count"/> setups, unused ones first. If they run out, used ones fill the gap; a very big crowd with a tiny bank
    /// repeats setups rather than failing.
    /// </summary>
    public List<ZgPrompt> Deal(Random rng, int count)
    {
        lock (_gate)
        {
            var active = Active();
            var deal = active.Where(p => !_used.Contains(p.Id)).OrderBy(_ => rng.Next()).Take(count).ToList();
            if (deal.Count < count)
                deal.AddRange(active.Where(p => !deal.Contains(p)).OrderBy(_ => rng.Next()).Take(count - deal.Count));
            while (deal.Count < count) deal.Add(active[rng.Next(active.Count)]);
            foreach (var p in deal) _used.Add(p.Id);
            SaveUsed();
            return deal;
        }
    }

    public void ResetUsed() { lock (_gate) { _used.Clear(); SaveUsed(); } }

    /// <summary>Adds a setup, or changes the one with <paramref name="id"/>. Returns an error message, or null when saved.</summary>
    public string? Save(string? id, string? prompt, string? botA, string? botB)
    {
        var text = Collapse(prompt);
        var a = Collapse(botA);
        var b = Collapse(botB);
        if (text.Length == 0) return "Write the setup.";
        if (a.Length == 0 || b.Length == 0) return "Give both computer answers.";
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return "The two computer answers need to be different.";
        if (text.Length > PromptMaxLength) return $"The setup is too long ({PromptMaxLength} characters at most).";
        if (a.Length > AnswerMaxLength || b.Length > AnswerMaxLength) return $"An answer is too long ({AnswerMaxLength} characters at most).";
        lock (_gate)
        {
            if (Active().Any(p => p.Id != id && p.Prompt.Equals(text, StringComparison.OrdinalIgnoreCase))) return "That setup is already there.";
            var saved = new ZgPrompt(id ?? "c" + Guid.NewGuid().ToString("N")[..8], text, a, b);
            var at = _custom.FindIndex(p => p.Id == saved.Id);
            if (at >= 0) _custom[at] = saved; else _custom.Add(saved);
            SaveBank();
            return null;
        }
    }

    /// <summary>Many at once, one per line: <c>setup | answer | answer</c>.</summary>
    public (int Added, List<string> Problems) Import(string? text)
    {
        var added = 0;
        var problems = new List<string>();
        foreach (var raw in (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split('|');
            var error = parts.Length == 3 ? Save(null, parts[0], parts[1], parts[2]) : "Use: setup | answer | answer";
            if (error is null) added++; else problems.Add($"“{(line.Length <= 40 ? line : line[..40] + "…")}”: {error}");
        }
        return (added, problems);
    }

    public string? Remove(string id)
    {
        lock (_gate)
        {
            if (!Active().Any(p => p.Id == id)) return null;
            if (Active().Count <= 10) return "Keep at least 10 setups.";
            _custom.RemoveAll(p => p.Id == id);
            if (ZgBank.All.Any(p => p.Id == id)) _removed.Add(id);
            _used.Remove(id);
            SaveBank();
            SaveUsed();
            return null;
        }
    }

    public void RestoreBuiltIns() { lock (_gate) { _removed.Clear(); SaveBank(); } }

    private static string Collapse(string? s) => string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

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

    private void SaveBank() => Write(BankPath, new SavedBank { Custom = [.. _custom], Removed = [.. _removed] });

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
