using System.Text.Json;

namespace BuzzerGames.Core.CardSharks;

public sealed record CardStoredQuestion(string Id, string Text, int Answer, bool Placeholder, bool Used);
public sealed record CardOpResult(bool Ok, string? Error = null)
{
    public static CardOpResult Success { get; } = new(true);
    public static CardOpResult Fail(string error) => new(false, error);
}
public sealed record CardImportReport(int Added, int Duplicates, IReadOnlyList<string> Problems);

/// <summary>
/// The Card Sharks survey bank, kept in <c>cardsharks/bank.json</c> in the app's data folder so questions added on the questions page survive a restart.
/// The first run fills it with the built-in questions, marked as <b>placeholders</b> because their results were made up; they can be removed in one click
/// once real surveys are in. It also remembers which questions have been asked: none is dealt again (in any game, in any room) until the list is
/// reset, unless the bank has nothing fresh left.
/// </summary>
public sealed class FolderCardSharksContent : ICardSharksContent
{
    public const int TextMaxLength = 300;

    private sealed class StoredQuestion
    {
        public string Id { get; set; } = "";
        public string Text { get; set; } = "";
        public int Answer { get; set; }
        public bool Placeholder { get; set; }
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

    public FolderCardSharksContent(string dataDirectory, bool seedPlaceholders = true)
    {
        var folder = Path.Combine(Path.GetFullPath(dataDirectory), "cardsharks");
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

        if (seedPlaceholders)
            _bank.Questions = new JsonCardSharksContent().Questions
                .Select(q => new StoredQuestion { Id = NewId(), Text = q.Text, Answer = q.Answer, Placeholder = true }).ToList();
        Save();
    }

    public string FilePath => _path;

    // ---- ICardSharksContent --------------------------------------------------------------

    public IReadOnlyList<CardQuestion> CreateQuestions(Random rng, int count)
    {
        lock (_gate)
        {
            if (_bank.Questions.Count == 0) throw new InvalidOperationException("The Card Sharks bank has no questions.");
            var used = _bank.Used.ToHashSet();
            var all = _bank.Questions.Select(q => new CardQuestion(q.Text, q.Answer, q.Id)).ToList();
            var result = new List<CardQuestion>();
            // Fresh questions first (shuffled); asked ones only if the fresh ones run out, and a very small bank just goes around again.
            result.AddRange(all.Where(q => !used.Contains(q.Id)).OrderBy(_ => rng.Next()));
            while (result.Count < count)
            {
                var again = all.Where(q => used.Contains(q.Id)).ToList();
                result.AddRange((again.Count > 0 ? again : all).OrderBy(_ => rng.Next()));
            }
            return result.Take(count).ToList();
        }
    }

    public void MarkAsked(CardQuestion question)
    {
        if (question.Id.Length == 0) return;
        lock (_gate)
        {
            if (!_bank.Questions.Any(q => q.Id == question.Id) || _bank.Used.Contains(question.Id)) return;
            _bank.Used.Add(question.Id);
            Save();
        }
    }

    public CardPool Pool()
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

    public IReadOnlyList<CardStoredQuestion> Questions()
    {
        lock (_gate)
        {
            var used = _bank.Used.ToHashSet();
            return _bank.Questions.Select(q => new CardStoredQuestion(q.Id, q.Text, q.Answer, q.Placeholder, used.Contains(q.Id))).ToList();
        }
    }

    // ---- Adding and removing -------------------------------------------------------------

    /// <summary>A survey question and its real result: how many out of 100 said yes (0 to 100).</summary>
    public CardOpResult Add(string? text, int answer)
    {
        lock (_gate)
        {
            var result = TryAdd(text, answer);
            if (result.Ok) Save();
            return result;
        }
    }

    /// <summary>Adds many at once, one per line: <c>Question | answer</c> (the answer is the last part, 0 to 100). Blank lines and lines starting with # are skipped.</summary>
    public CardImportReport Import(string? text)
    {
        lock (_gate)
        {
            int added = 0, dups = 0, number = 0;
            var problems = new List<string>();
            foreach (var raw in (text ?? "").Split('\n'))
            {
                number++;
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var bar = line.LastIndexOf('|');
                if (bar < 0 || !int.TryParse(line[(bar + 1)..].Trim().TrimEnd('%'), out var answer))
                {
                    problems.Add($"Line {number}: needs the question, then | and the answer (0 to 100).");
                    continue;
                }
                var result = TryAdd(line[..bar], answer);
                if (result.Ok) added++;
                else if (result.Error == Duplicate) dups++;
                else problems.Add($"Line {number}: {result.Error}");
            }
            if (added > 0) Save();
            return new(added, dups, problems);
        }
    }

    private const string Duplicate = "That question is already in the bank.";

    private CardOpResult TryAdd(string? text, int answer)
    {
        var clean = Clean(text);
        if (clean.Length == 0) return CardOpResult.Fail("Type the question.");
        if (clean.Length > TextMaxLength) return CardOpResult.Fail($"Questions are at most {TextMaxLength} characters.");
        if (answer is < 0 or > 100) return CardOpResult.Fail("The answer is how many out of 100, from 0 to 100.");
        if (_bank.Questions.Any(q => string.Equals(q.Text, clean, StringComparison.OrdinalIgnoreCase))) return CardOpResult.Fail(Duplicate);
        _bank.Questions.Add(new StoredQuestion { Id = NewId(), Text = clean, Answer = answer });
        return CardOpResult.Success;
    }

    public CardOpResult Delete(string id)
    {
        lock (_gate)
        {
            if (_bank.Questions.RemoveAll(q => q.Id == id) == 0) return CardOpResult.Fail("That question isn't in the bank.");
            _bank.Used.Remove(id);
            Save();
            return CardOpResult.Success;
        }
    }

    /// <summary>Removes every built-in question (the ones with made-up results) and leaves the ones you wrote. Returns how many went.</summary>
    public int DeletePlaceholders()
    {
        lock (_gate)
        {
            var ids = _bank.Questions.Where(q => q.Placeholder).Select(q => q.Id).ToHashSet();
            if (ids.Count == 0) return 0;
            _bank.Questions.RemoveAll(q => ids.Contains(q.Id));
            _bank.Used.RemoveAll(ids.Contains);
            Save();
            return ids.Count;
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
