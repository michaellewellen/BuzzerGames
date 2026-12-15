namespace BuzzerGames.Core.Wizard;

public enum WizSuit { Spades = 0, Hearts = 1, Diamonds = 2, Clubs = 3 }

/// <summary>
/// The 60 cards of Wizard, each a number 0 to 59: the 52 ordinary cards (suit by suit, 2 up to ace, so the ace is the high card), then the four
/// Wizards (52 to 55), then the four Jesters (56 to 59). Plain numbers keep the simulations the bots run fast.
/// </summary>
public static class WizCard
{
    public const int Count = 60;
    public const int NumberCount = 52;
    public const int FirstWizard = 52;
    public const int FirstJester = 56;

    public static bool IsNumber(int card) => card is >= 0 and < NumberCount;
    public static bool IsWizard(int card) => card is >= FirstWizard and < FirstJester;
    public static bool IsJester(int card) => card is >= FirstJester and < Count;

    /// <summary>The suit (0 to 3) of an ordinary card, or -1 for a Wizard or a Jester.</summary>
    public static int Suit(int card) => IsNumber(card) ? card / 13 : -1;

    /// <summary>2 to 14 (the ace is 14) for an ordinary card, 0 for a Wizard or a Jester.</summary>
    public static int Rank(int card) => IsNumber(card) ? card % 13 + 2 : 0;

    public static int Number(int suit, int rank) => suit * 13 + (rank - 2);

    public static bool IsRed(int suit) => suit is 1 or 2;

    public static string RankText(int rank) => rank switch { 11 => "J", 12 => "Q", 13 => "K", 14 => "A", _ => rank.ToString() };

    public static string SuitLetter(int suit) => suit switch { 0 => "S", 1 => "H", 2 => "D", _ => "C" };

    public static string SuitName(int suit) => suit switch { 0 => "Spades", 1 => "Hearts", 2 => "Diamonds", _ => "Clubs" };

    /// <summary>The picture file name: AS, 10H, KD for ordinary cards, WZ1 to WZ4 for the Wizards, JT1 to JT4 for the Jesters.</summary>
    public static string Code(int card) =>
        IsNumber(card) ? RankText(Rank(card)) + SuitLetter(Suit(card))
        : IsWizard(card) ? "WZ" + (card - FirstWizard + 1)
        : "JT" + (card - FirstJester + 1);

    public static string Name(int card) =>
        IsNumber(card) ? $"{RankText(Rank(card))} of {SuitName(Suit(card))}" : IsWizard(card) ? "Wizard" : "Jester";
}
