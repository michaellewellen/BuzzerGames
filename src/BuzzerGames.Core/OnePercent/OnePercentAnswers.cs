using System.Globalization;
using System.Text;

namespace BuzzerGames.Core.OnePercent;

/// <summary>
/// The first pass at marking a typed answer. It forgives capitals, punctuation, spacing, "the", accents and numbers written as words.
/// Anything cleverer than that is the emcee's call: he sees every answer and can overrule before anyone is knocked out.
/// </summary>
public static class OnePercentAnswers
{
    private static readonly Dictionary<string, int> Units = new()
    {
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9,
        ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15, ["sixteen"] = 16,
        ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19
    };

    private static readonly Dictionary<string, int> Tens = new()
    {
        ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90
    };

    private static readonly string[] Lead = ["the word", "the letter", "the number", "letter", "number", "answer", "its", "it is", "a", "an", "the"];

    /// <summary>The comparable form of an answer. Two answers that normalize the same are the same answer.</summary>
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var text = new StringBuilder();
        foreach (var c in raw.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’' or ',') continue;
            text.Append(char.IsLetterOrDigit(c) || c is '.' or '-' ? c : ' ');
        }
        // A dot or dash only matters inside a number (3.5, -4).
        var s = text.ToString();
        var kept = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            var digitNext = i + 1 < s.Length && char.IsDigit(s[i + 1]);
            if (c == '.') kept.Append(digitNext ? "." : " ");
            else if (c == '-') kept.Append(digitNext && (i == 0 || s[i - 1] == ' ') ? "-" : " ");
            else kept.Append(c);
        }
        var words = kept.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == 0) return raw.Trim();      // symbols only, e.g. a shape as a choice

        foreach (var lead in Lead)
        {
            var parts = lead.Split(' ');
            if (words.Count > parts.Length && words.Take(parts.Length).SequenceEqual(parts)) words.RemoveRange(0, parts.Length);
        }
        return Number(words) ?? string.Concat(words);
    }

    /// <summary>"twenty one", "a hundred" and "21" all come out as digits. Null when the words aren't a number.</summary>
    private static string? Number(List<string> words)
    {
        if (words.Count == 1 && decimal.TryParse(words[0], NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d))
            return d.ToString("0.############", CultureInfo.InvariantCulture);

        int total = 0, current = 0;
        var any = false;
        foreach (var word in words)
        {
            if (word == "and" && any) continue;
            if (Units.TryGetValue(word, out var u)) current += u;
            else if (Tens.TryGetValue(word, out var t)) current += t;
            else if (word == "hundred") current = Math.Max(1, current) * 100;
            else if (word == "thousand") { total += Math.Max(1, current) * 1000; current = 0; }
            else return null;
            any = true;
        }
        return any ? (total + current).ToString(CultureInfo.InvariantCulture) : null;
    }

    public static bool Matches(OpQuestion question, string? typed)
    {
        // A tapped choice has to be that exact choice: "A+" and "A-" would otherwise read the same.
        if (question.Choices.Count > 0) return string.Equals(typed?.Trim(), question.Answer, StringComparison.OrdinalIgnoreCase);
        var given = Normalize(typed);
        return given.Length > 0 && question.Accept.Prepend(question.Answer).Any(a => Normalize(a) == given);
    }
}
