using System.Text.Json;
using BuzzerGames.Core.Floor;

namespace BuzzerGames.Core.OnePercent;

/// <summary>
/// One puzzle. <see cref="Percent"/> is its rung on the ladder. With <see cref="Choices"/>, players tap one; without, they type.
/// <see cref="Picture"/> is the key of an uploaded picture. <see cref="Why"/> is shown with the answer.
/// <see cref="ChoicePictures"/>, when present, lines up with the choices: a picture key, or null for a choice that is only words.
/// </summary>
public sealed record OpQuestion(
    string Id, int Percent, string Text, string Answer, IReadOnlyList<string> Accept, IReadOnlyList<string> Choices,
    string Why = "", string? Picture = null, bool Starter = false, IReadOnlyList<string?>? ChoicePictures = null)
{
    public string? ChoicePicture(int index) => ChoicePictures is { } p && index < p.Count ? p[index] : null;
}

public sealed record OpDraft(
    int Percent, string? Text, string? Answer, IReadOnlyList<string> Accept, IReadOnlyList<string> Choices, string? Why = null,
    IReadOnlyList<string?>? ChoicePictures = null);

public readonly record struct OpOpResult(bool Ok, string? Error = null, string? Id = null, bool Duplicate = false)
{
    public static OpOpResult Success(string id) => new(true, null, id);
    public static OpOpResult Fail(string error, bool duplicate = false) => new(false, error, null, duplicate);
}

public sealed record OpImportReport(int Added, int Duplicates, IReadOnlyList<string> Problems);

public interface IOnePercentContent
{
    int Count { get; }

    /// <summary>A question for this rung, not in <paramref name="exclude"/>: an unused one first, from the nearest rung if need be. Null if none is left.</summary>
    OpQuestion? Take(Random rng, int percent, ICollection<string> exclude);

    bool IsUsed(string id);

    void MarkUsed(string id);
}

/// <summary>
/// The bank, kept in <c>onepercent/questions.json</c> in the data folder (the Volume on Railway), with its pictures in
/// <c>onepercent/pictures/</c>. It starts empty; the starter puzzles can be loaded from the questions page.
/// </summary>
public sealed class FolderOnePercentContent : IOnePercentContent
{
    private sealed class Bank
    {
        public List<OpQuestion> Questions { get; set; } = [];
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
    private readonly string _pictures;
    private Bank _bank = new();

    public FolderOnePercentContent(string dataDirectory)
    {
        var folder = Path.Combine(Path.GetFullPath(dataDirectory), "onepercent");
        _pictures = Path.Combine(folder, "pictures");
        Directory.CreateDirectory(_pictures);
        _path = Path.Combine(folder, "questions.json");
        if (!File.Exists(_path)) return;
        try { _bank = JsonSerializer.Deserialize<Bank>(File.ReadAllText(_path), Json) ?? new Bank(); }
        catch (JsonException) { File.Move(_path, _path + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss")); }
    }

    public int Count { get { lock (_gate) return _bank.Questions.Count; } }
    public IReadOnlyList<OpQuestion> Questions() { lock (_gate) return [.. _bank.Questions]; }
    public bool IsUsed(string id) { lock (_gate) return _bank.Used.Contains(id); }

    public (int Total, int Fresh) Counts(int percent)
    {
        lock (_gate)
        {
            var all = _bank.Questions.Where(q => q.Percent == percent).ToList();
            return (all.Count, all.Count(q => !_bank.Used.Contains(q.Id)));
        }
    }

    public OpOpResult Add(OpDraft draft)
    {
        lock (_gate)
        {
            var result = TryBuild(draft, null, out var question);
            if (!result.Ok) return result;
            _bank.Questions.Add(question!);
            Save();
            return result;
        }
    }

    /// <summary>Rewrite a question, keeping its picture. Choice pictures not named in the draft are thrown away. An edited question counts as fresh again.</summary>
    public OpOpResult Update(string id, OpDraft draft)
    {
        lock (_gate)
        {
            var at = _bank.Questions.FindIndex(q => q.Id == id);
            if (at < 0) return OpOpResult.Fail("That question is gone.");
            var result = TryBuild(draft, _bank.Questions[at], out var question);
            if (!result.Ok) return result;
            foreach (var dropped in (_bank.Questions[at].ChoicePictures ?? []).Except(question!.ChoicePictures ?? []))
                DeletePictureFile(dropped);
            _bank.Questions[at] = question;
            _bank.Used.Remove(id);
            Save();
            return result;
        }
    }

    /// <summary>
    /// One puzzle per line: <c>percent | question | answer | also accept | choices | why</c>. The last three are optional; separate several
    /// accepted answers or choices with semicolons. Write <c>\n</c> in a question for a new line.
    /// </summary>
    public OpImportReport Import(string? pasted) => Import(pasted, starter: false);

    private OpImportReport Import(string? pasted, bool starter)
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
                if (parts.Length < 3 || !int.TryParse(parts[0].TrimEnd('%'), out var percent))
                {
                    problems.Add($"Line {lineNumber}: use percent | question | answer.");
                    continue;
                }
                var draft = new OpDraft(percent, parts[1].Replace("\\n", "\n"), parts[2], List(parts, 3), List(parts, 4), parts.Length > 5 ? parts[5] : "");
                var result = TryBuild(draft, null, out var question);
                if (result.Ok)
                {
                    _bank.Questions.Add(question! with { Starter = starter });
                    added++;
                }
                else if (result.Duplicate) duplicates++;
                else problems.Add($"Line {lineNumber}: {result.Error}");
            }
            if (added > 0) Save();
        }
        return new OpImportReport(added, duplicates, problems);

        static string[] List(string[] parts, int i) =>
            parts.Length > i ? parts[i].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
    }

    public OpImportReport LoadStarters()
    {
        var assembly = typeof(FolderOnePercentContent).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.Contains("OnePercent") && n.EndsWith(".starter.txt", StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return Import(reader.ReadToEnd(), starter: true);
    }

    public int RemoveStarters()
    {
        lock (_gate)
        {
            var gone = _bank.Questions.Where(q => q.Starter).ToList();
            foreach (var q in gone) Remove(q);
            if (gone.Count > 0) Save();
            return gone.Count;
        }
    }

    public void Delete(string id)
    {
        lock (_gate)
        {
            if (_bank.Questions.FirstOrDefault(q => q.Id == id) is not { } question) return;
            Remove(question);
            Save();
        }
    }

    private void Remove(OpQuestion question)
    {
        _bank.Questions.Remove(question);
        _bank.Used.Remove(question.Id);
        DeletePictureFile(question.Picture);
        foreach (var key in question.ChoicePictures ?? []) DeletePictureFile(key);
    }

    // ---- Pictures --------------------------------------------------------------------------

    /// <summary>Attach a picture to a question, replacing any it had. The file is checked by its contents, not its name.</summary>
    public OpOpResult SetPicture(string id, byte[] data)
    {
        lock (_gate)
        {
            var at = _bank.Questions.FindIndex(q => q.Id == id);
            if (at < 0) return OpOpResult.Fail("That question is gone.");
            var result = Store(data, out var key);
            if (!result.Ok) return result;
            DeletePictureFile(_bank.Questions[at].Picture);
            _bank.Questions[at] = _bank.Questions[at] with { Picture = key };
            Save();
            return OpOpResult.Success(id);
        }
    }

    /// <summary>Put a picture on one of a question's choices, replacing any it had.</summary>
    public OpOpResult SetChoicePicture(string id, int index, byte[] data)
    {
        lock (_gate)
        {
            var at = _bank.Questions.FindIndex(q => q.Id == id);
            if (at < 0) return OpOpResult.Fail("That question is gone.");
            var question = _bank.Questions[at];
            if (index < 0 || index >= question.Choices.Count) return OpOpResult.Fail("There's no such choice.");
            var result = Store(data, out var key);
            if (!result.Ok) return result;
            var pictures = Enumerable.Range(0, question.Choices.Count).Select(question.ChoicePicture).ToArray();
            DeletePictureFile(pictures[index]);
            pictures[index] = key;
            _bank.Questions[at] = question with { ChoicePictures = pictures };
            Save();
            return OpOpResult.Success(id);
        }
    }

    // A new key each time, so no screen shows a stale copy, and the address says nothing about the answer.
    private OpOpResult Store(byte[] data, out string? key)
    {
        key = null;
        if (data.Length > OnePercentRules.MaxPictureBytes) return OpOpResult.Fail("That picture is too big (6 MB is the limit).");
        var extension = FloorText.DetectImageExtension(data);
        if (extension is null) return OpOpResult.Fail("That isn't a picture this can show. Use JPG, PNG, WEBP or GIF.");
        key = Guid.NewGuid().ToString("N")[..16];
        File.WriteAllBytes(Path.Combine(_pictures, key + extension), data);
        return OpOpResult.Success(key);
    }

    public void RemovePicture(string id)
    {
        lock (_gate)
        {
            var at = _bank.Questions.FindIndex(q => q.Id == id);
            if (at < 0) return;
            DeletePictureFile(_bank.Questions[at].Picture);
            _bank.Questions[at] = _bank.Questions[at] with { Picture = null };
            Save();
        }
    }

    public bool TryGetPicture(string key, out string path, out string contentType)
    {
        path = contentType = "";
        if (key.Length != 16 || !key.All(Uri.IsHexDigit)) return false;
        var found = Directory.EnumerateFiles(_pictures, key + ".*").FirstOrDefault();
        if (found is null) return false;
        (path, contentType) = (found, FloorText.ContentTypeFor(found));
        return true;
    }

    private void DeletePictureFile(string? key)
    {
        if (key is not null && TryGetPicture(key, out var path, out _)) File.Delete(path);
    }

    // ---- Playing -----------------------------------------------------------------------------

    public OpQuestion? Take(Random rng, int percent, ICollection<string> exclude)
    {
        lock (_gate)
        {
            var rung = Array.IndexOf(OnePercentRules.Ladder, percent);
            return _bank.Questions
                .Where(q => !exclude.Contains(q.Id))
                .OrderBy(q => _bank.Used.Contains(q.Id))
                .ThenBy(q => Math.Abs(Array.IndexOf(OnePercentRules.Ladder, q.Percent) - rung))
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

    public void ClearUsed()
    {
        lock (_gate)
        {
            _bank.Used.Clear();
            Save();
        }
    }

    private OpOpResult TryBuild(OpDraft draft, OpQuestion? replacing, out OpQuestion? question)
    {
        question = null;
        if (!OnePercentRules.Ladder.Contains(draft.Percent))
            return OpOpResult.Fail($"The percent has to be one of {string.Join(", ", OnePercentRules.Ladder)}.");
        var text = Clip((draft.Text ?? "").Replace("\r", "").Trim(), OnePercentRules.QuestionMaxLength);
        if (text.Length == 0) return OpOpResult.Fail("Write the question.");
        var answer = Clip(draft.Answer, OnePercentRules.AnswerMaxLength);
        if (answer.Length == 0) return OpOpResult.Fail("Give the answer.");
        var accept = draft.Accept.Select(a => Clip(a, OnePercentRules.AnswerMaxLength)).Where(a => a.Length > 0).ToList();
        var choices = draft.Choices.Select(a => Clip(a, OnePercentRules.AnswerMaxLength)).Where(a => a.Length > 0).ToList();
        if (choices.Count == 1 || choices.Count > OnePercentRules.MaxChoices)
            return OpOpResult.Fail($"Give two to {OnePercentRules.MaxChoices} choices, or none so players type.");
        if (choices.Distinct(StringComparer.OrdinalIgnoreCase).Count() != choices.Count)
            return OpOpResult.Fail("Two of the choices are the same.");

        // Only pictures this question already has can be carried over; new ones arrive through SetChoicePicture.
        var pictures = choices.Select((_, i) => draft.ChoicePictures is { } p && i < p.Count && replacing?.ChoicePictures?.Contains(p[i]) == true ? p[i] : null).ToArray();
        if (choices.Count > 0)
        {
            var right = choices.FirstOrDefault(c => string.Equals(c, answer, StringComparison.OrdinalIgnoreCase));
            if (right is null) return OpOpResult.Fail("The answer has to be one of the choices, spelled the same.");
            answer = right;
            accept = [];
        }
        // Picture choices are often just labelled A, B, C, so two of those puzzles can share words and answer.
        if (pictures.All(p => p is null) && _bank.Questions.Any(q => q.Id != replacing?.Id && q.ChoicePictures is null && q.Picture is null && string.Equals(q.Text, text, StringComparison.OrdinalIgnoreCase)
                                     && string.Equals(q.Answer, answer, StringComparison.OrdinalIgnoreCase)))
            return OpOpResult.Fail("That question is already in the bank.", duplicate: true);

        question = new OpQuestion(replacing?.Id ?? Guid.NewGuid().ToString("N")[..8], draft.Percent, text, answer, accept, choices,
            Clip(draft.Why, OnePercentRules.WhyMaxLength), replacing?.Picture,
            ChoicePictures: pictures.Any(p => p is not null) ? pictures : null);
        return OpOpResult.Success(question.Id);

        static string Clip(string? raw, int max)
        {
            var s = (raw ?? "").Trim();
            return s.Length > max ? s[..max].Trim() : s;
        }
    }

    private void Save()
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_bank, Json));
        File.Move(temp, _path, overwrite: true);
    }
}
