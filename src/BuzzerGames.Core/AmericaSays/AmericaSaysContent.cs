using System.Text.Json;
using BuzzerGames.Core.Pyramid;

namespace BuzzerGames.Core.AmericaSays;

/// <summary>
/// A fill-in-the-blank survey puzzle. A round puzzle has seven answers, the most popular first, and a level from 1 (easy) to 3 (hard).
/// A bonus puzzle has level <see cref="AmericaSaysRules.BonusLevel"/> and one to four answers.
/// </summary>
public sealed record AmsPuzzle(string Id, int Level, string Question, IReadOnlyList<string> Answers, bool Practice = false);

public readonly record struct AmsOpResult(bool Ok, string? Error = null, bool Duplicate = false)
{
    public static AmsOpResult Success => new(true);
    public static AmsOpResult Fail(string error, bool duplicate = false) => new(false, error, duplicate);
}

public sealed record AmsImportReport(int Added, int Duplicates, IReadOnlyList<string> Problems);

public interface IAmericaSaysContent
{
    int Count { get; }

    /// <summary>A puzzle not in <paramref name="exclude"/>: an unused one of this level if there is one, then the nearest level. Null if none is left.</summary>
    AmsPuzzle? Take(Random rng, int level, ICollection<string> exclude);

    void MarkUsed(string id);

    /// <summary>A bonus puzzle with exactly this many answers, unused ones first. Null if the bank has none, and a round puzzle stands in.</summary>
    AmsPuzzle? TakeBonus(Random rng, int answers, ICollection<string> exclude) => null;
}

/// <summary>
/// The bank, kept in <c>americasays/puzzles.json</c> inside the data folder (the Volume on Railway). It starts empty: the puzzles are written on
/// the questions page. A handful of practice puzzles can be loaded to try the game out, and removed again.
/// </summary>
public sealed class FolderAmericaSaysContent : IAmericaSaysContent
{
    private sealed class Bank
    {
        public List<AmsPuzzle> Puzzles { get; set; } = [];
        public List<string> Used { get; set; } = [];
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _path;
    private Bank _bank = new();

    public FolderAmericaSaysContent(string dataDirectory)
    {
        var folder = Path.Combine(Path.GetFullPath(dataDirectory), "americasays");
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "puzzles.json");
        if (!File.Exists(_path)) return;
        try { _bank = JsonSerializer.Deserialize<Bank>(File.ReadAllText(_path), Json) ?? new Bank(); }
        catch (JsonException) { File.Move(_path, _path + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss")); }
    }

    /// <summary>The round puzzles; bonus puzzles are counted apart.</summary>
    public int Count { get { lock (_gate) return _bank.Puzzles.Count(p => p.Level != AmericaSaysRules.BonusLevel); } }
    public IReadOnlyList<AmsPuzzle> Puzzles() { lock (_gate) return [.. _bank.Puzzles]; }
    public bool IsUsed(string id) { lock (_gate) return _bank.Used.Contains(id); }

    public (int Total, int Fresh) Counts(int level)
    {
        lock (_gate)
        {
            var all = _bank.Puzzles.Where(p => p.Level == level).ToList();
            return (all.Count, all.Count(p => !_bank.Used.Contains(p.Id)));
        }
    }

    public AmsOpResult Add(int level, string? question, IEnumerable<string?> answers)
    {
        lock (_gate)
        {
            var result = TryAdd(level, question, answers, practice: false);
            if (result.Ok) Save();
            return result;
        }
    }

    /// <summary>
    /// One puzzle per line: <c>level | question | seven answers</c>, most popular first, or <c>B | question | one to four answers</c> for the bonus.
    /// </summary>
    public AmsImportReport Import(string? pasted) => Import(pasted, practice: false);

    private AmsImportReport Import(string? pasted, bool practice)
    {
        var problems = new List<string>();
        int added = 0, duplicates = 0, lineNumber = 0;
        lock (_gate)
        {
            foreach (var raw in (pasted ?? "").Split('\n'))
            {
                lineNumber++;
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;

                var parts = line.Split('|', StringSplitOptions.TrimEntries);
                var level = AmericaSaysRules.BonusLevel;
                if (parts.Length < 3 || (!parts[0].Equals("B", StringComparison.OrdinalIgnoreCase) && (!int.TryParse(parts[0], out level) || level == AmericaSaysRules.BonusLevel)))
                {
                    problems.Add($"Line {lineNumber}: use level | question | seven answers, or B | question | one to four answers.");
                    continue;
                }
                var result = TryAdd(level, parts[1], parts.Skip(2), practice);
                if (result.Ok) added++;
                else if (result.Duplicate) duplicates++;
                else problems.Add($"Line {lineNumber}: {result.Error}");
            }
            if (added > 0) Save();
        }
        return new AmsImportReport(added, duplicates, problems);
    }

    public AmsImportReport LoadPractice()
    {
        var assembly = typeof(FolderAmericaSaysContent).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".practice.txt", StringComparison.OrdinalIgnoreCase) && n.Contains("AmericaSays"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return Import(reader.ReadToEnd(), practice: true);
    }

    public int RemovePractice()
    {
        lock (_gate)
        {
            var gone = _bank.Puzzles.Where(p => p.Practice).Select(p => p.Id).ToHashSet();
            _bank.Puzzles.RemoveAll(p => gone.Contains(p.Id));
            _bank.Used.RemoveAll(gone.Contains);
            if (gone.Count > 0) Save();
            return gone.Count;
        }
    }

    public void Delete(string id)
    {
        lock (_gate)
        {
            _bank.Puzzles.RemoveAll(p => p.Id == id);
            _bank.Used.Remove(id);
            Save();
        }
    }

    public void ClearUsed()
    {
        lock (_gate)
        {
            _bank.Used.Clear();
            Save();
        }
    }

    public AmsPuzzle? Take(Random rng, int level, ICollection<string> exclude)
    {
        lock (_gate)
        {
            // Fresh before used; within that, the asked-for level, then the closest one.
            return _bank.Puzzles
                .Where(p => p.Level != AmericaSaysRules.BonusLevel && !exclude.Contains(p.Id))
                .OrderBy(p => _bank.Used.Contains(p.Id))
                .ThenBy(p => Math.Abs(p.Level - level))
                .ThenBy(_ => rng.Next())
                .FirstOrDefault();
        }
    }

    public AmsPuzzle? TakeBonus(Random rng, int answers, ICollection<string> exclude)
    {
        lock (_gate)
        {
            return _bank.Puzzles
                .Where(p => p.Level == AmericaSaysRules.BonusLevel && p.Answers.Count == answers && !exclude.Contains(p.Id))
                .OrderBy(p => _bank.Used.Contains(p.Id))
                .ThenBy(_ => rng.Next())
                .FirstOrDefault();
        }
    }

    public void MarkUsed(string id)
    {
        lock (_gate)
        {
            if (_bank.Used.Contains(id)) return;
            _bank.Used.Add(id);
            Save();
        }
    }

    private AmsOpResult TryAdd(int level, string? rawQuestion, IEnumerable<string?> rawAnswers, bool practice)
    {
        if (level is < AmericaSaysRules.BonusLevel or > AmericaSaysRules.Levels) return AmsOpResult.Fail("The level is 1, 2 or 3, or B for the bonus.");
        var question = PyramidContentRules.Clean(rawQuestion, AmericaSaysRules.QuestionMaxLength, keepCommas: true);
        if (question.Length == 0) return AmsOpResult.Fail("Give it a question.");
        var answers = rawAnswers
            .Select(a => PyramidContentRules.Clean(a, AmericaSaysRules.AnswerMaxLength, keepCommas: true))
            .Where(a => a.Length > 0)
            .ToList();
        if (level == AmericaSaysRules.BonusLevel)
        {
            if (answers.Count is < 1 or > AmericaSaysRules.BonusPuzzles) return AmsOpResult.Fail($"A bonus puzzle has one to four answers; this has {answers.Count}.");
        }
        else if (answers.Count != AmericaSaysRules.Answers) return AmsOpResult.Fail($"A puzzle needs exactly {AmericaSaysRules.Answers} answers; this has {answers.Count}.");
        if (answers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != answers.Count) return AmsOpResult.Fail("An answer appears twice.");
        if (_bank.Puzzles.Any(p => string.Equals(p.Question, question, StringComparison.OrdinalIgnoreCase)))
            return AmsOpResult.Fail("That question is already in the bank.", duplicate: true);

        _bank.Puzzles.Add(new AmsPuzzle(Guid.NewGuid().ToString("N")[..8], level, question, answers, practice));
        return AmsOpResult.Success;
    }

    private void Save()
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_bank, Json));
        File.Move(temp, _path, overwrite: true);
    }
}
