using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BuzzerGames.Core.Catch21;

public sealed record C21Question(string Text, string Answer, IReadOnlyList<string> Wrong);
public sealed record C21StoredQuestion(string Id, string Question, string Answer, IReadOnlyList<string> Wrong, bool BuiltIn, bool Used);
public sealed record C21Pool(int Total, int Fresh);
public sealed record C21ImportReport(int Added, int Duplicates, IReadOnlyList<string> Problems);

public interface ICatch21QuestionSource
{
    C21Question Next(Random rng);
    C21Pool Pool() => new(0, 0);
    void ResetUsed() { }
}

/// <summary>
/// The Catch 21 question bank: the built-in questions (Data/Catch21/questions.txt) plus the ones added on the questions page. Only the
/// page's changes are saved, in <c>catch21/bank.json</c> in the data folder, so more built-in questions can be shipped later.
/// A question isn't asked again, in any game, until the list is reset (or the bank runs dry).
/// </summary>
public sealed class Catch21Content : ICatch21QuestionSource
{
    public const int TextMaxLength = 200;
    public const int AnswerMaxLength = 60;

    private sealed class Entry
    {
        public string Question { get; set; } = "";
        public string Answer { get; set; } = "";
        public List<string> Wrong { get; set; } = [];
    }

    private sealed class Saved
    {
        public List<Entry> Added { get; set; } = [];
        public HashSet<string> Removed { get; set; } = [];
        public HashSet<string> Used { get; set; } = [];
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<Entry> _builtIn = BuiltIn();
    private Saved _saved = new();

    public Catch21Content(string dataDirectory)
    {
        var folder = Path.Combine(Path.GetFullPath(dataDirectory), "catch21");
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "bank.json");
        if (!File.Exists(_path)) return;
        try { _saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path), Json) ?? new(); }
        catch (JsonException) { File.Move(_path, _path + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss")); }
    }

    /// <summary>The lines of Data/Catch21/questions.txt: Question | Right | Wrong | Wrong.</summary>
    public static List<string> BuiltInLines()
    {
        var assembly = typeof(Catch21Content).Assembly;
        var name = assembly.GetManifestResourceNames().First(n => n.EndsWith(".Catch21.questions.txt", StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
    }

    private static List<Entry> BuiltIn() => BuiltInLines().Select(l => l.Split('|').Select(p => p.Trim()).ToArray())
        .Select(p => new Entry { Question = p[0], Answer = p[1], Wrong = [p[2], p[3]] }).ToList();

    private static string Id(string question) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(question.ToUpperInvariant())))[..12];

    private IEnumerable<(string Id, Entry E, bool BuiltIn)> All() =>
        _builtIn.Select(e => (Id(e.Question), e, true)).Where(t => !_saved.Removed.Contains(t.Item1))
            .Concat(_saved.Added.Select(e => (Id(e.Question), e, false)));

    public C21Question Next(Random rng)
    {
        lock (_gate)
        {
            var all = All().ToList();
            if (all.Count == 0) return new("The question bank is empty. Which page adds more?", "The questions page", ["The TV", "The lobby"]);
            var fresh = all.Where(t => !_saved.Used.Contains(t.Id)).ToList();
            if (fresh.Count == 0) { _saved.Used.Clear(); fresh = all; }
            var pick = fresh[rng.Next(fresh.Count)];
            _saved.Used.Add(pick.Id);
            Save();
            return new(pick.E.Question, pick.E.Answer, [.. pick.E.Wrong]);
        }
    }

    public C21Pool Pool()
    {
        lock (_gate)
        {
            var all = All().ToList();
            return new(all.Count, all.Count(t => !_saved.Used.Contains(t.Id)));
        }
    }

    public void ResetUsed()
    {
        lock (_gate) { _saved.Used.Clear(); Save(); }
    }

    public IReadOnlyList<C21StoredQuestion> Questions()
    {
        lock (_gate) return All().Select(t => new C21StoredQuestion(t.Id, t.E.Question, t.E.Answer, [.. t.E.Wrong], t.BuiltIn, _saved.Used.Contains(t.Id))).ToList();
    }

    public string? Add(string? question, string? answer, string? wrong1, string? wrong2)
    {
        lock (_gate)
        {
            var problem = TryAdd(question, answer, wrong1, wrong2);
            if (problem is null) Save();
            return problem;
        }
    }

    /// <summary>Replaces a question. A built-in one is hidden and your version added. Returns what's wrong, or null.</summary>
    public string? Edit(string id, string? question, string? answer, string? wrong1, string? wrong2)
    {
        lock (_gate)
        {
            var old = All().FirstOrDefault(t => t.Id == id);
            if (old.E is null) return "That question isn't in the bank.";
            var wasUsed = _saved.Used.Contains(id);
            Remove(id, old.BuiltIn);
            var problem = TryAdd(question, answer, wrong1, wrong2);
            if (problem is not null)
            {
                // Put the old one back exactly as it was.
                if (old.BuiltIn) _saved.Removed.Remove(id);
                else _saved.Added.Add(old.E);
            }
            if (wasUsed) _saved.Used.Add(problem is null ? Id(Clean(question)) : id);
            Save();
            return problem;
        }
    }

    public string? Delete(string id)
    {
        lock (_gate)
        {
            var old = All().FirstOrDefault(t => t.Id == id);
            if (old.E is null) return "That question isn't in the bank.";
            Remove(id, old.BuiltIn);
            _saved.Used.Remove(id);
            Save();
            return null;
        }
    }

    /// <summary>One per line: <c>Question | Right answer | Wrong answer | Wrong answer</c>. Blank lines and # lines are skipped.</summary>
    public C21ImportReport Import(string? text)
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
                var p = line.Split('|');
                if (p.Length != 4) { problems.Add($"Line {number}: needs Question | Right | Wrong | Wrong."); continue; }
                var problem = TryAdd(p[0], p[1], p[2], p[3]);
                if (problem is null) added++;
                else if (problem == Duplicate) dups++;
                else problems.Add($"Line {number}: {problem}");
            }
            if (added > 0) Save();
            return new(added, dups, problems);
        }
    }

    private const string Duplicate = "That question is already in the bank.";

    private void Remove(string id, bool builtIn)
    {
        if (builtIn) _saved.Removed.Add(id);
        else _saved.Added.RemoveAll(e => Id(e.Question) == id);
    }

    private string? TryAdd(string? question, string? answer, string? wrong1, string? wrong2)
    {
        var q = Clean(question);
        string[] choices = [Clean(answer), Clean(wrong1), Clean(wrong2)];
        if (q.Length == 0) return "Type the question.";
        if (q.Length > TextMaxLength) return $"Questions are at most {TextMaxLength} characters.";
        if (choices.Any(c => c.Length == 0)) return "It needs the right answer and two wrong answers.";
        if (choices.Any(c => c.Length > AnswerMaxLength)) return $"Answers are at most {AnswerMaxLength} characters.";
        if (choices.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3) return "All three answers must be different.";
        if (All().Any(t => string.Equals(t.E.Question, q, StringComparison.OrdinalIgnoreCase))) return Duplicate;
        // Adding back a removed built-in just adds it as your own.
        _saved.Added.Add(new Entry { Question = q, Answer = choices[0], Wrong = [choices[1], choices[2]] });
        return null;
    }

    private static string Clean(string? raw) =>
        string.Join(' ', new string((raw ?? "").Where(c => !char.IsControl(c)).ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private void Save()
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_saved, Json));
        File.Move(temp, _path, overwrite: true);
    }
}
