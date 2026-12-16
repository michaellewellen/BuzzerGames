namespace BuzzerGames.Core.Yahtzee;

/// <summary>The thirteen boxes on a score card, in card order.</summary>
public enum YzCategory
{
    Aces = 0, Twos, Threes, Fours, Fives, Sixes,
    ThreeOfAKind, FourOfAKind, FullHouse, SmallStraight, LargeStraight, Yahtzee, Chance
}

/// <summary>The scoring rules: what a set of five dice is worth in each box, and which boxes the Joker rule allows.</summary>
public static class YzRules
{
    public const int Categories = 13;

    /// <summary>How many columns a card has: one for Single Yahtzee, three (white, blue, red) for Triple.</summary>
    public static int Columns(YzMode mode) => mode == YzMode.Triple ? 3 : 1;
    public static readonly int[] Multipliers = [1, 2, 3];
    public static readonly string[] ColumnNames = ["White", "Blue", "Red"];
    public const int UpperCount = 6;
    public const int UpperBonusAt = 63;
    public const int UpperBonus = 35;
    public const int YahtzeeScore = 50;
    public const int YahtzeeBonus = 100;

    public static bool IsUpper(YzCategory c) => (int)c < UpperCount;

    public static string Name(YzCategory c) => c switch
    {
        YzCategory.Aces => "Aces",
        YzCategory.Twos => "Twos",
        YzCategory.Threes => "Threes",
        YzCategory.Fours => "Fours",
        YzCategory.Fives => "Fives",
        YzCategory.Sixes => "Sixes",
        YzCategory.ThreeOfAKind => "3 of a Kind",
        YzCategory.FourOfAKind => "4 of a Kind",
        YzCategory.FullHouse => "Full House",
        YzCategory.SmallStraight => "Small Straight",
        YzCategory.LargeStraight => "Large Straight",
        YzCategory.Yahtzee => "Yahtzee",
        _ => "Chance"
    };

    /// <summary>A short reminder of how the box scores, as on a score card.</summary>
    public static string Hint(YzCategory c) => c switch
    {
        YzCategory.Aces or YzCategory.Twos or YzCategory.Threes or YzCategory.Fours or YzCategory.Fives or YzCategory.Sixes => "Add only these dice",
        YzCategory.ThreeOfAKind => "Add all dice",
        YzCategory.FourOfAKind => "Add all dice",
        YzCategory.FullHouse => "Score 25",
        YzCategory.SmallStraight => "Score 30",
        YzCategory.LargeStraight => "Score 40",
        YzCategory.Yahtzee => "Score 50",
        _ => "Add all dice"
    };

    private static int[] Counts(IReadOnlyList<int> dice)
    {
        var counts = new int[7];
        foreach (var d in dice) counts[d]++;
        return counts;
    }

    public static bool IsYahtzee(IReadOnlyList<int> dice) => dice.Count == 5 && dice[0] > 0 && dice.All(d => d == dice[0]);

    /// <summary>What these dice are worth in a box, by the plain rules (no Joker).</summary>
    public static int Score(YzCategory category, IReadOnlyList<int> dice, bool joker = false)
    {
        var counts = Counts(dice);
        var sum = dice.Sum();
        switch (category)
        {
            case YzCategory.Aces: case YzCategory.Twos: case YzCategory.Threes:
            case YzCategory.Fours: case YzCategory.Fives: case YzCategory.Sixes:
            {
                var face = (int)category + 1;
                return counts[face] * face;
            }
            case YzCategory.ThreeOfAKind: return counts.Skip(1).Any(c => c >= 3) ? sum : 0;
            case YzCategory.FourOfAKind: return counts.Skip(1).Any(c => c >= 4) ? sum : 0;
            case YzCategory.FullHouse:
                return joker || (counts.Skip(1).Any(c => c == 3) && counts.Skip(1).Any(c => c == 2)) ? 25 : 0;
            case YzCategory.SmallStraight:
                return joker || Run(counts, 4) ? 30 : 0;
            case YzCategory.LargeStraight:
                return joker || Run(counts, 5) ? 40 : 0;
            case YzCategory.Yahtzee: return IsYahtzee(dice) ? YahtzeeScore : 0;
            default: return sum;
        }
    }

    private static bool Run(int[] counts, int length)
    {
        var run = 0;
        for (var f = 1; f <= 6; f++)
        {
            run = counts[f] > 0 ? run + 1 : 0;
            if (run >= length) return true;
        }
        return false;
    }

    /// <summary>
    /// The boxes a player may write this roll in. Normally every open box. When the roll is a Yahtzee and the Yahtzee box is already filled the
    /// Joker rule applies: the matching upper box if it is open; otherwise any open lower box; otherwise (no lower box left) any open upper box.
    /// </summary>
    public static IReadOnlyList<YzCategory> Legal(IReadOnlyList<int?> card, IReadOnlyList<int> dice)
    {
        var open = Enumerable.Range(0, Categories).Where(i => card[i] is null).Select(i => (YzCategory)i).ToList();
        if (!IsYahtzee(dice) || card[(int)YzCategory.Yahtzee] is null) return open;
        var matching = (YzCategory)(dice[0] - 1);
        if (card[(int)matching] is null) return [matching];
        var lower = open.Where(c => !IsUpper(c)).ToList();
        return lower.Count > 0 ? lower : open;
    }

    /// <summary>Whether writing these dice in this box is a Joker (a Yahtzee in a box that doesn't ordinarily take one).</summary>
    public static bool IsJoker(IReadOnlyList<int?> card, IReadOnlyList<int> dice) =>
        IsYahtzee(dice) && card[(int)YzCategory.Yahtzee] is not null;

    /// <summary>What these dice would score in a box, applying the Joker rule where it counts.</summary>
    public static int Potential(IReadOnlyList<int?> card, IReadOnlyList<int> dice, YzCategory category) =>
        Score(category, dice, joker: IsJoker(card, dice));

    public static int UpperSubtotal(IReadOnlyList<int?> card) => Enumerable.Range(0, UpperCount).Sum(i => card[i] ?? 0);
    public static int BonusFor(IReadOnlyList<int?> card) => UpperSubtotal(card) >= UpperBonusAt ? UpperBonus : 0;
    public static int LowerSubtotal(IReadOnlyList<int?> card) => Enumerable.Range(UpperCount, Categories - UpperCount).Sum(i => card[i] ?? 0);
}
