namespace BuzzerGames.Core.Wizard;

/// <summary>
/// The rules of one round of Wizard, and its state, with nothing else attached, so a bot can copy it and play a guess of the rest of the round
/// out thousands of times. Seats are numbers 0 to N-1 going clockwise.
///
/// A trick is led by anyone; everybody else must follow the suit led if they can, but a Wizard or a Jester can always be played. A Wizard led (or a
/// Wizard first among the non-Jesters) means no suit is led. A Jester led leaves the suit to the first ordinary card that follows it. The first
/// Wizard played wins the trick; with none, the highest trump wins; with no trump, the highest card of the suit led. Jesters win only a trick
/// that is all Jesters, and then the first one does.
/// </summary>
public sealed class WizRound
{
    public int N { get; }

    /// <summary>The trump suit (0 to 3), or -1 for no trump.</summary>
    public int Trump { get; set; } = -1;

    public List<int>[] Hands { get; }
    public int[] Bids { get; }      // -1 until a seat has bid
    public int[] Won { get; }

    /// <summary>Void[seat, suit] is true once a seat has been seen to be unable to follow that suit.</summary>
    public bool[,] Void { get; }

    public List<(int Seat, int Card)> Trick { get; } = [];
    public int Leader { get; set; }
    public int TricksLeft { get; set; }

    public WizRound(int n)
    {
        N = n;
        Hands = new List<int>[n];
        for (var i = 0; i < n; i++) Hands[i] = [];
        Bids = new int[n];
        Array.Fill(Bids, -1);
        Won = new int[n];
        Void = new bool[n, 4];
    }

    public int ToPlay => (Leader + Trick.Count) % N;

    /// <summary>The suit led so far in the current trick, or -1 when there isn't one (nothing played, a Wizard first, or only Jesters so far).</summary>
    public int Led() => LedOf(Trick);

    public static int LedOf(IEnumerable<(int Seat, int Card)> trick)
    {
        foreach (var (_, card) in trick)
        {
            if (WizCard.IsWizard(card)) return -1;
            if (WizCard.IsNumber(card)) return WizCard.Suit(card);
        }
        return -1;
    }

    /// <summary>The cards this seat may play now.</summary>
    public List<int> Legal(int seat)
    {
        var hand = Hands[seat];
        var led = Led();
        if (led < 0 || !hand.Any(c => WizCard.Suit(c) == led)) return [.. hand];
        return hand.Where(c => WizCard.Suit(c) == led || !WizCard.IsNumber(c)).ToList();
    }

    public void Play(int seat, int card)
    {
        var led = Led();
        Hands[seat].Remove(card);
        if (led >= 0 && WizCard.IsNumber(card) && WizCard.Suit(card) != led) Void[seat, led] = true;
        Trick.Add((seat, card));
    }

    /// <summary>The seat that wins the trick as it stands (or when it is complete).</summary>
    public int Winner() => WinnerOf(Trick, Trump);

    public static int WinnerOf(IReadOnlyList<(int Seat, int Card)> trick, int trump)
    {
        foreach (var (seat, card) in trick) if (WizCard.IsWizard(card)) return seat;
        var led = -1;
        foreach (var (_, card) in trick) if (WizCard.IsNumber(card)) { led = WizCard.Suit(card); break; }
        if (led < 0) return trick[0].Seat;   // all Jesters: the first
        var best = -1; var bestSeat = trick[0].Seat; var bestTrump = false;
        foreach (var (seat, card) in trick)
        {
            if (!WizCard.IsNumber(card)) continue;
            var isTrump = trump >= 0 && WizCard.Suit(card) == trump;
            if (!isTrump && WizCard.Suit(card) != led) continue;
            var rank = WizCard.Rank(card);
            if (best < 0 || (isTrump && !bestTrump) || (isTrump == bestTrump && rank > best)) { best = rank; bestSeat = seat; bestTrump = isTrump; }
        }
        return bestSeat;
    }

    /// <summary>Ends a complete trick: the winner takes it and leads the next. Returns the winner.</summary>
    public int FinishTrick()
    {
        var winner = Winner();
        Won[winner]++;
        Trick.Clear();
        Leader = winner;
        TricksLeft--;
        return winner;
    }

    /// <summary>20 plus 10 a trick for taking exactly what you bid; otherwise minus 10 for every trick you were off by.</summary>
    public static int Score(int bid, int took) => bid == took ? 20 + 10 * bid : -10 * Math.Abs(bid - took);

    public WizRound Clone()
    {
        var copy = new WizRound(N) { Trump = Trump, Leader = Leader, TricksLeft = TricksLeft };
        for (var i = 0; i < N; i++)
        {
            copy.Hands[i].AddRange(Hands[i]);
            copy.Bids[i] = Bids[i];
            copy.Won[i] = Won[i];
            for (var s = 0; s < 4; s++) copy.Void[i, s] = Void[i, s];
        }
        copy.Trick.AddRange(Trick);
        return copy;
    }
}
