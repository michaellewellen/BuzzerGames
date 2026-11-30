using System.Text.Json;
using System.Text.Json.Serialization;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.PressYourLuck;

/// <summary>
/// One open-ended question. Decoys are plausible wrong answers, used to build the three-choice
/// follow-up that the other contestants pick from.
/// </summary>
public sealed record PylQuestion(
    string Category,
    string Text,
    string Answer,
    IReadOnlyList<string> Decoys,
    string? AlsoAccept = null);

/// <summary>Where Press Your Luck questions come from.</summary>
public interface IPylQuestionSource
{
    /// <summary>Returns rounds x perRound questions, round by round. Later rounds should be a bit harder.</summary>
    IReadOnlyList<PylQuestion> CreateQuestions(Random rng, int rounds, int perRound, GameOptions? options = null);

    /// <summary>How many questions are in the bank and how many of them haven't been asked yet. Sources that don't track this report 0 of 0.</summary>
    PylPool Pool() => new(0, 0);

    /// <summary>Forgets which questions have been asked, so all of them can come up again.</summary>
    void ResetUsed() { }
}

/// <summary>The size of the question bank and how many questions are still fresh (not asked since the last reset).</summary>
public sealed record PylPool(int Total, int Fresh);

/// <summary>One question as written in Data/PressYourLuck/questions.json.</summary>
public sealed record PylQuestionRecord(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("question")] string Question,
    [property: JsonPropertyName("answer")] string Answer,
    [property: JsonPropertyName("wrong")] string[] Wrong,
    [property: JsonPropertyName("level")] int Level = 1,
    [property: JsonPropertyName("holiday")] bool Holiday = false,
    [property: JsonPropertyName("id")] string Id = "");

/// <summary>
/// Deals Press Your Luck questions from its own bank, written for this game: general-knowledge questions with
/// one short spoken answer, and two wrong answers chosen by hand because people really might say them.
/// A game gets six questions, each from a different category. Round 1 uses the easier ones (level 1); round 2
/// leans toward the harder ones (level 2). Holiday questions only appear when the holiday option is on, and then
/// exactly one does.
/// </summary>
public sealed class JsonPylQuestionSource : IPylQuestionSource
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly IReadOnlyList<PylQuestionRecord> _bank;

    public JsonPylQuestionSource() : this(LoadBank()) { }

    public JsonPylQuestionSource(IReadOnlyList<PylQuestionRecord> bank) => _bank = bank;

    /// <summary>Reads Data/PressYourLuck/questions.json from inside the assembly.</summary>
    public static IReadOnlyList<PylQuestionRecord> LoadBank()
    {
        var assembly = typeof(JsonPylQuestionSource).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(".PressYourLuck.questions.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("The Press Your Luck question bank (questions.json) is missing.");
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return JsonSerializer.Deserialize<PylQuestionRecord[]>(reader.ReadToEnd(), Json) ?? [];
    }

    public IReadOnlyList<PylQuestion> CreateQuestions(Random rng, int rounds, int perRound, GameOptions? options = null) =>
        PylDealer.Deal(_bank, _ => false, rng, rounds, perRound, options ?? GameOptions.Default)
            .Select(q => new PylQuestion(q.Category, q.Question, q.Answer, q.Wrong)).ToList();
}

/// <summary>
/// The dealing rules, shared by the built-in bank and the editable one: six questions, each from a different category, easy ones first,
/// and questions that haven't been asked recently are preferred. A question that was already asked comes up again only when the bank has nothing
/// fresh left to fill the slot, so a small bank still plays.
/// </summary>
internal static class PylDealer
{
    public static IReadOnlyList<PylQuestionRecord> Deal(IReadOnlyList<PylQuestionRecord> bank, Func<PylQuestionRecord, bool> isUsed,
        Random rng, int rounds, int perRound, GameOptions options)
    {
        var total = rounds * perRound;
        var holidayIndex = options.Holiday && bank.Any(q => q.Holiday) ? rng.Next(total) : -1;
        var usedCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var picked = new List<PylQuestionRecord>();

        for (var round = 0; round < rounds; round++)
        {
            for (var i = 0; i < perRound; i++)
            {
                var wantHoliday = round * perRound + i == holidayIndex;
                var all = bank.Where(q => q.Holiday == wantHoliday && !picked.Contains(q)).ToList();
                if (all.Count == 0) throw new InvalidOperationException("The question bank has too few questions to deal a game.");
                // Round 1 sticks to the easier questions, if there are any.
                if (!wantHoliday && round == 0 && all.Any(q => q.Level <= 1)) all = all.Where(q => q.Level <= 1).ToList();

                bool NewCategory(PylQuestionRecord q) => wantHoliday || !usedCategories.Contains(q.Category);
                var pool = new[]
                {
                    all.Where(q => !isUsed(q) && NewCategory(q)).ToList(),
                    all.Where(q => !isUsed(q)).ToList(),
                    all.Where(NewCategory).ToList(),
                    all
                }.First(p => p.Count > 0);

                // Round 2 favors the harder questions: they count triple.
                var pick = round == 0 ? pool[rng.Next(pool.Count)] : WeightedPick(pool, rng);
                picked.Add(pick);
                usedCategories.Add(pick.Category);
            }
        }
        return picked;
    }

    private static PylQuestionRecord WeightedPick(List<PylQuestionRecord> pool, Random rng)
    {
        var weights = pool.Select(q => q.Level >= 2 ? 3 : 1).ToArray();
        var roll = rng.Next(weights.Sum());
        for (var i = 0; i < pool.Count; i++)
        {
            roll -= weights[i];
            if (roll < 0) return pool[i];
        }
        return pool[^1];
    }
}

/// <summary>A fixed set of questions for tests, so the engine can be checked without the big bank.</summary>
public sealed class FixedPylQuestionSource : IPylQuestionSource
{
    public IReadOnlyList<PylQuestion> CreateQuestions(Random rng, int rounds, int perRound, GameOptions? options = null) =>
        Enumerable.Range(1, rounds * perRound)
            .Select(i => new PylQuestion($"CATEGORY {i}", $"Clue number {i}", $"Answer{i}", [$"Decoy{i}A", $"Decoy{i}B"]))
            .ToList();
}
