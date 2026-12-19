namespace BuzzerGames.Core.Hearts;

/// <summary>
/// One hand of Hearts: the four hands, the trick being played, and everything the rules need to know. Used by the game, and cloned by the
/// computer players to play guesses through to the end.
/// </summary>
internal sealed class HRound
{
    public const int Seats = 4;
    public List<int>[] Hands { get; } = [[], [], [], []];
    public List<(int Seat, int Card)> Trick { get; private set; } = [];
    public List<(int Seat, int Card)> LastTrick { get; private set; } = [];
    public int LastWinner { get; private set; } = -1;
    public int ToPlay { get; set; }
    public int TrickNo { get; private set; }
    public bool HeartsBroken { get; private set; }
    public int[] Taken { get; } = new int[Seats];
    public bool[] TookTrick { get; } = new bool[Seats];
    public bool[] Played { get; } = new bool[52];
    public bool[,] Void { get; private set; } = new bool[Seats, 4];

    /// <summary>How many tricks have been led in each suit so far this hand (the one in progress included).</summary>
    public int[] SuitLed { get; } = new int[4];

    public bool Over => TrickNo >= 13;
    public int LedSuit => Trick.Count > 0 ? HsCard.Suit(Trick[0].Card) : -1;

    public List<int> Legal(int seat)
    {
        var hand = Hands[seat];
        if (Trick.Count == 0)
        {
            if (TrickNo == 0) return hand.Contains(HsCard.TwoOfClubs) ? [HsCard.TwoOfClubs] : [.. hand];
            if (!HeartsBroken && hand.Any(c => !HsCard.IsHeart(c))) return hand.Where(c => !HsCard.IsHeart(c)).ToList();
            return [.. hand];
        }
        var led = LedSuit;
        var follow = hand.Where(c => HsCard.Suit(c) == led).ToList();
        if (follow.Count > 0) return follow;
        // nothing of the suit led: anything goes, except that the first trick takes no points unless that is all you hold
        if (TrickNo == 0 && hand.Any(c => !HsCard.IsPointCard(c))) return hand.Where(c => !HsCard.IsPointCard(c)).ToList();
        return [.. hand];
    }

    /// <summary>Plays a card. Returns the seat that took the trick if this was its fourth card, otherwise -1.</summary>
    public int Play(int seat, int card)
    {
        Hands[seat].Remove(card);
        Played[card] = true;
        if (Trick.Count == 0) SuitLed[HsCard.Suit(card)]++;
        if (Trick.Count > 0 && HsCard.Suit(card) != LedSuit) Void[seat, LedSuit] = true;
        if (HsCard.IsHeart(card)) HeartsBroken = true;
        Trick.Add((seat, card));
        if (Trick.Count < Seats) { ToPlay = (seat + 1) % Seats; return -1; }

        var led = LedSuit;
        var winner = Trick.Where(t => HsCard.Suit(t.Card) == led).OrderByDescending(t => HsCard.Rank(t.Card)).First().Seat;
        Taken[winner] += Trick.Sum(t => HsCard.Points(t.Card));
        TookTrick[winner] = true;
        LastTrick = Trick;
        LastWinner = winner;
        Trick = [];
        TrickNo++;
        ToPlay = winner;
        return winner;
    }

    /// <summary>The seat that has taken every point so far, once that is a lot (somebody may be shooting the moon), otherwise -1.</summary>
    public int MoonWatch()
    {
        var total = Taken.Sum();
        for (var i = 0; i < Seats; i++) if (Taken[i] == total && total >= 16) return i;
        return -1;
    }

    /// <summary>The seat that took all 26 points, or -1.</summary>
    public int Shooter() { for (var i = 0; i < Seats; i++) if (Taken[i] == 26) return i; return -1; }

    public HRound Clone()
    {
        var c = new HRound { ToPlay = ToPlay, TrickNo = TrickNo, HeartsBroken = HeartsBroken, LastWinner = LastWinner };
        for (var i = 0; i < Seats; i++) c.Hands[i].AddRange(Hands[i]);
        c.Trick = [.. Trick];
        c.LastTrick = LastTrick;
        Array.Copy(Taken, c.Taken, Seats);
        Array.Copy(TookTrick, c.TookTrick, Seats);
        Array.Copy(Played, c.Played, 52);
        Array.Copy(SuitLed, c.SuitLed, 4);
        c.Void = (bool[,])Void.Clone();
        return c;
    }
}
