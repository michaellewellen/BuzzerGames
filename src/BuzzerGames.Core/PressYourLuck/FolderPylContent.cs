using System.Text.Json;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.PressYourLuck;

public sealed record PylStoredQuestion(string Id, string Category, string Question, string Answer, IReadOnlyList<string> Wrong, int Level, bool Holiday, bool Used);
public sealed record PylOpResult(bool Ok, string? Error = null)
{
    public static PylOpResult Success { get; } = new(true);
    public static PylOpResult Fail(string error) => new(false, error);
}
public sealed record PylImportReport(int Added, int Duplicates, IReadOnlyList<string> Problems);

/// <summary>
/// The Press Your Luck question bank, kept in <c>pyl/bank.json</c> in the app's data folder so questions added on the questions page survive a restart.
/// The first time it runs it is filled with the built-in questions. It also remembers which questions have been asked: a question isn't dealt again
/// (in any game, in any room) until the emcee resets the list, unless the bank has nothing fresh left to fill a slot.
/// </summary>
public sealed class FolderPylContent : IPylQuestionSource
{
    public const int TextMaxLength = 200;
    public const int AnswerMaxLength = 60;
    public const int CategoryMaxLength = 24;

    private sealed class StoredQuestion
    {
        public string Id { get; set; } = "";
        public string Category { get; set; } = "";
        public string Question { get; set; } = "";
        public string Answer { get; set; } = "";
        public List<string> Wrong { get; set; } = [];
        public int Level { get; set; } = 1;
        public bool Holiday { get; set; }
    }

    private sealed class Bank
    {
        public List<StoredQuestion> Questions { get; set; } = [];
        public List<string> Used { get; set; } = [];
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly object _gate = new();
    private readonly string _path;
    private Bank _bank = new();

    public FolderPylContent(string dataDirectory, bool seedStarters = true)
    {
        var folder = Path.Combine(Path.GetFullPath(dataDirectory), "pyl");
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "bank.json");

        if (File.Exists(_path))
        {
            try
            {
                _bank = JsonSerializer.Deserialize<Bank>(File.ReadAllText(_path), Json) ?? new Bank();
                return;
            }
            catch (JsonException)
            {
                File.Move(_path, _path + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
            }
        }

        if (seedStarters)
        {
            _bank.Questions = JsonPylQuestionSource.LoadBank().Select(q => new StoredQuestion
            {
                Id = NewId(), Category = q.Category, Question = q.Question, Answer = q.Answer,
                Wrong = [.. q.Wrong], Level = q.Level, Holiday = q.Holiday
            }).ToList();
        }
        Save();
    }

    public string FilePath => _path;

    // ---- IPylQuestionSource --------------------------------------------------------------

    public IReadOnlyList<PylQuestion> CreateQuestions(Random rng, int rounds, int perRound, GameOptions? options = null)
    {
        lock (_gate)
        {
            var records = _bank.Questions.Select(q => new PylQuestionRecord(q.Category, q.Question, q.Answer, [.. q.Wrong], q.Level, q.Holiday, q.Id)).ToList();
            var used = _bank.Used.ToHashSet();
            var picked = PylDealer.Deal(records, q => used.Contains(q.Id), rng, rounds, perRound, options ?? GameOptions.Default);
            foreach (var q in picked) _bank.Used.Add(q.Id);
            Save();
            return picked.Select(q => new PylQuestion(q.Category, q.Question, q.Answer, q.Wrong)).ToList();
        }
    }

    public PylPool Pool()
    {
        lock (_gate)
        {
            var used = _bank.Used.ToHashSet();
            return new(_bank.Questions.Count, _bank.Questions.Count(q => !used.Contains(q.Id)));
        }
    }

    public void ResetUsed()
    {
        lock (_gate)
        {
            _bank.Used.Clear();
            Save();
        }
    }

    // ---- Reading for the questions page --------------------------------------------------

    public IReadOnlyList<PylStoredQuestion> Questions()
    {
        lock (_gate)
        {
            var used = _bank.Used.ToHashSet();
            return _bank.Questions.Select(q => new PylStoredQuestion(q.Id, q.Category, q.Question, q.Answer, [.. q.Wrong], q.Level, q.Holiday, used.Contains(q.Id))).ToList();
        }
    }

    public IReadOnlyList<string> Categories()
    {
        lock (_gate) return _bank.Questions.Where(q => !q.Holiday).Select(q => q.Category).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
    }

    // ---- Adding and removing -------------------------------------------------------------

    /// <summary>One question with its right answer and two wrong answers that people might really say. Level 1 is easy, level 2 is harder (round 2 favors them).</summary>
    public PylOpResult Add(string? category, string? question, string? answer, string? wrong1, string? wrong2, int level = 1, bool holiday = false)
    {
        lock (_gate)
        {
            var result = TryAdd(category, question, answer, wrong1, wrong2, level, holiday);
            if (result.Ok) Save();
            return result;
        }
    }

    /// <summary>
    /// Adds many at once, one per line: <c>Category | Question | Answer | Wrong answer | Wrong answer | level</c>. The level (1 or 2) is optional.
    /// Put <c>holiday</c> after it to make it a holiday question. Blank lines and lines starting with # are skipped.
    /// </summary>
    public PylImportReport Import(string? text)
    {
        lock (_gate)
        {
            int added = 0, dups = 0;
            var problems = new List<string>();
            var number = 0;
            foreach (var raw in (text ?? "").Split('\n'))
            {
                number++;
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var parts = line.Split('|').Select(p => p.Trim()).ToArray();
                if (parts.Length < 5)
                {
                    problems.Add($"Line {number}: needs Category | Question | Answer | Wrong | Wrong.");
                    continue;
                }
                var level = 1;
                if (parts.Length > 5 && !int.TryParse(parts[5], out level))
                {
                    problems.Add($"Line {number}: the level must be 1 or 2.");
                    continue;
                }
                var holiday = parts.Skip(5).Any(p => string.Equals(p, "holiday", StringComparison.OrdinalIgnoreCase));
                var result = TryAdd(parts[0], parts[1], parts[2], parts[3], parts[4], level, holiday);
                if (result.Ok) added++;
                else if (result.Error == Duplicate) dups++;
                else problems.Add($"Line {number}: {result.Error}");
            }
            if (added > 0) Save();
            return new(added, dups, problems);
        }
    }

    private const string Duplicate = "That question is already in the bank.";

    private PylOpResult TryAdd(string? category, string? question, string? answer, string? wrong1, string? wrong2, int level, bool holiday)
    {
        var cat = Clean(category).ToUpperInvariant();
        var q = Clean(question);
        var a = Clean(answer);
        var w = new[] { Clean(wrong1), Clean(wrong2) };
        if (holiday && cat.Length == 0) cat = "HOLIDAYS";
        if (cat.Length == 0) return PylOpResult.Fail("Give it a category, like SCIENCE or MOVIES.");
        if (cat.Length > CategoryMaxLength) return PylOpResult.Fail($"Categories are at most {CategoryMaxLength} characters.");
        if (q.Length == 0) return PylOpResult.Fail("Type the question.");
        if (q.Length > TextMaxLength) return PylOpResult.Fail($"Questions are at most {TextMaxLength} characters.");
        if (a.Length == 0 || w.Any(x => x.Length == 0)) return PylOpResult.Fail("It needs the right answer and two wrong answers.");
        if (new[] { a, w[0], w[1] }.Any(x => x.Length > AnswerMaxLength)) return PylOpResult.Fail($"Answers are at most {AnswerMaxLength} characters.");
        if (new[] { a, w[0], w[1] }.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3) return PylOpResult.Fail("The right answer and the two wrong answers must all be different.");
        if (level is not (1 or 2)) return PylOpResult.Fail("The level must be 1 (easy) or 2 (harder).");
        if (_bank.Questions.Any(x => string.Equals(x.Question, q, StringComparison.OrdinalIgnoreCase))) return PylOpResult.Fail(Duplicate);
        _bank.Questions.Add(new StoredQuestion { Id = NewId(), Category = cat, Question = q, Answer = a, Wrong = [.. w], Level = level, Holiday = holiday });
        return PylOpResult.Success;
    }

    public PylOpResult Delete(string id)
    {
        lock (_gate)
        {
            if (_bank.Questions.RemoveAll(q => q.Id == id) == 0) return PylOpResult.Fail("That question isn't in the bank.");
            _bank.Used.Remove(id);
            Save();
            return PylOpResult.Success;
        }
    }

    // ---- Plumbing ------------------------------------------------------------------------

    private static string NewId() => Guid.NewGuid().ToString("N")[..8];

    private static string Clean(string? raw)
    {
        var chars = (raw ?? "").Where(c => !char.IsControl(c)).ToArray();
        return string.Join(' ', new string(chars).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private void Save()
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_bank, Json));
        File.Move(temp, _path, overwrite: true);
    }
}
