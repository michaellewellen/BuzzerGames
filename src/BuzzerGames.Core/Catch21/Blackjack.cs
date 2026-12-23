using BuzzerGames.Core.CardSharks;

namespace BuzzerGames.Core.Catch21;

/// <summary>Blackjack counting: faces are 10, and an ace is 11 or 1, whichever helps.</summary>
public static class Blackjack
{
    public static int Total(IEnumerable<Card> cards)
    {
        int total = 0, aces = 0;
        foreach (var c in cards)
        {
            if (c.Rank == 14) { aces++; total += 1; }
            else total += Math.Min(c.Rank, 10);
        }
        return aces > 0 && total + 10 <= 21 ? total + 10 : total;
    }

    /// <summary>A shuffled 52-card deck. The top card is at the end of the list.</summary>
    public static List<Card> Shuffled(Random rng)
    {
        var deck = Card.FullDeck();
        for (var i = deck.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (deck[i], deck[j]) = (deck[j], deck[i]);
        }
        return deck;
    }
}
