using System.Diagnostics;

namespace BuzzerGames.Core.Wizard;

public enum WizLevel { Easy = 0, Medium = 1, Hard = 2 }

/// <summary>
/// The computer players. Every function gets a <see cref="WizRound"/> in which the other seats' hands are hidden (just placeholders of the right
/// length) and a list of every card that has been seen so far this round, so a bot knows only what a person at the table would.
///
/// Easy bids by a rough count and plays sensibly but carelessly. Medium counts its tricks more carefully, shades a bid when the table has
/// over- or under-bid, and plays each trick toward its own bid: it wins as cheaply as it can while it needs tricks, and dumps its high cards and
/// Jesters once it has them. Hard does what a good player does in their head: it works out which cards the others could be holding (from the
/// cards seen and the suits they failed to follow), deals them out at random again and again, plays each guess to the end with Medium's rules,
/// and picks the bid or the card that scores best on average.
/// </summary>
public static class WizBots
{
    /// <summary>How many guesses Hard plays out for each decision, at most, and how long it may think (whichever comes first).</summary>
    public static int HardSamples { get; set; } = 120;
    public static int HardBudgetMs { get; set; } = 150;

    // ------------------------------------------------------------------ bidding

    public static int Bid(WizLevel level, WizRound view, int seat, bool[] seen, Random rng)
    {
        var cards = view.Hands[seat].Count;
        int bid;
        switch (level)
        {
            case WizLevel.Easy:
                bid = (int)Math.Round(Estimate(view.Hands[seat], view.N, cards, view.Trump) * 0.9 + (rng.NextDouble() - 0.5));
                break;
            case WizLevel.Hard:
                bid = HardBid(view, seat, seen, rng);
                break;
            default:
                bid = MediumBid(view, seat);
                break;
        }
        return Math.Clamp(bid, 0, cards);
    }

    private static int MediumBid(WizRound view, int seat)
    {
        var cards = view.Hands[seat].Count;
        var estimate = Estimate(view.Hands[seat], view.N, cards, view.Trump);
        var bidders = 0; var total = 0;
        for (var i = 0; i < view.N; i++) if (view.Bids[i] >= 0) { bidders++; total += view.Bids[i]; }
        // A table that has bid far over its share means somebody will miss; far under means tricks nobody wants.
        var over = total - cards * (bidders / (double)view.N);
        if (over >= 2) estimate -= 0.4;
        else if (over <= -2) estimate += 0.3;
        return (int)Math.Round(estimate);
    }

    /// <summary>How many tricks this hand is likely to win, as a rough count.</summary>
    public static double Estimate(IReadOnlyList<int> hand, int n, int cards, int trump)
    {
        var table = 1 + (4 - n) * 0.06;                    // fewer opponents, better odds
        var side = cards <= 4 ? 1.0 : Math.Max(0.55, 1 - (cards - 4) * 0.03);   // side-suit winners get trumped more often in big rounds
        var total = 0.0;
        var trumps = 0;
        var suits = new int[4];
        foreach (var c in hand)
        {
            if (WizCard.IsWizard(c)) { total += 0.97; continue; }
            if (WizCard.IsJester(c)) continue;
            var rank = WizCard.Rank(c); var suit = WizCard.Suit(c);
            suits[suit]++;
            if (suit == trump)
            {
                trumps++;
                total += table * (rank >= 14 ? 0.92 : rank == 13 ? 0.8 : rank == 12 ? 0.66 : rank == 11 ? 0.52 : rank >= 9 ? 0.36 : rank >= 6 ? 0.22 : 0.12);
            }
            else
            {
                var noTrump = trump < 0;
                var p = rank == 14 ? (noTrump ? 0.78 : 0.55) : rank == 13 ? (noTrump ? 0.45 : 0.3) : rank == 12 ? (noTrump ? 0.25 : 0.15) : rank == 11 ? 0.08 : 0.02;
                total += table * side * p;
            }
        }
        if (trump >= 0 && trumps >= 2 && cards >= 5)
            for (var s = 0; s < 4; s++) if (s != trump && suits[s] == 0) total += 0.2;   // a void suit lets trump win tricks
        return total;
    }

    private static int HardBid(WizRound view, int seat, bool[] seen, Random rng)
    {
        var cards = view.Hands[seat].Count;
        var guess = (int)Math.Round(Estimate(view.Hands[seat], view.N, cards, view.Trump));
        var low = Math.Max(0, guess - 3); var high = Math.Min(cards, guess + 3);
        if (low == high) return low;
        var totals = new double[high - low + 1];
        var done = 0;
        var clock = Stopwatch.StartNew();
        while (done < HardSamples && (done < 10 || clock.ElapsedMilliseconds < HardBudgetMs))
        {
            var sample = Deal(view, seat, seen, rng);
            // The seats yet to bid are guessed from the hands they were dealt in the sample.
            for (var j = 0; j < sample.N; j++)
                if (j != seat && sample.Bids[j] < 0)
                    sample.Bids[j] = Math.Clamp((int)Math.Round(Estimate(sample.Hands[j], sample.N, cards, sample.Trump)), 0, cards);
            for (var b = low; b <= high; b++)
            {
                var play = sample.Clone();
                play.Bids[seat] = b;
                PlayOut(play, rng, seen);
                totals[b - low] += WizRound.Score(b, play.Won[seat]);
            }
            done++;
        }
        var best = 0;
        for (var i = 1; i < totals.Length; i++) if (totals[i] > totals[best]) best = i;
        return low + best;
    }

    /// <summary>The suit to call as trump when a Wizard is turned up: the one this hand has most of, and highest.</summary>
    public static int ChooseTrump(IReadOnlyList<int> hand)
    {
        var best = 0; var bestValue = -1;
        for (var s = 0; s < 4; s++)
        {
            var mine = hand.Where(c => WizCard.Suit(c) == s).ToList();
            var value = mine.Count * 20 + mine.Sum(WizCard.Rank);
            if (value > bestValue) { bestValue = value; best = s; }
        }
        return best;
    }

    // ------------------------------------------------------------------ playing

    public static int Play(WizLevel level, WizRound view, int seat, bool[] seen, Random rng, double eager = 1.0)
    {
        var legal = view.Legal(seat);
        if (legal.Count == 1) return legal[0];
        return level switch
        {
            WizLevel.Easy => rng.NextDouble() < 0.3 ? legal[rng.Next(legal.Count)] : Policy(view, seat, seen, rng, eager),
            WizLevel.Hard => HardPlay(view, seat, legal, seen, rng),
            _ => Policy(view, seat, seen, rng, eager)
        };
    }

    private static int HardPlay(WizRound view, int seat, List<int> legal, bool[] seen, Random rng)
    {
        var totals = new double[legal.Count];
        var done = 0;
        var clock = Stopwatch.StartNew();
        while (done < HardSamples && (done < 8 || clock.ElapsedMilliseconds < HardBudgetMs))
        {
            var sample = Deal(view, seat, seen, rng);
            for (var i = 0; i < legal.Count; i++)
            {
                var play = sample.Clone();
                play.Play(seat, legal[i]);
                if (play.Trick.Count == play.N) play.FinishTrick();
                PlayOut(play, rng, seen);
                totals[i] += WizRound.Score(play.Bids[seat], play.Won[seat]);
            }
            done++;
        }
        var best = 0;
        for (var i = 1; i < totals.Length; i++) if (totals[i] > totals[best]) best = i;
        return legal[best];
    }

    /// <summary>The rest of a round played out with every seat using the Medium rules.</summary>
    private static void PlayOut(WizRound r, Random rng, bool[] seenNow)
    {
        var seen = (bool[])seenNow.Clone();
        foreach (var (_, card) in r.Trick) seen[card] = true;
        while (r.TricksLeft > 0)
        {
            var seat = r.ToPlay;
            if (r.Hands[seat].Count == 0) { r.TricksLeft = 0; break; }
            var card = Policy(r, seat, seen, rng, 1.0);
            seen[card] = true;
            r.Play(seat, card);
            if (r.Trick.Count == r.N) r.FinishTrick();
        }
    }

    /// <summary>
    /// One guess at the hidden cards: everything not seen and not in this seat's own hand, dealt out to the other seats in the numbers they hold,
    /// keeping suits a seat was seen unable to follow out of its hand where possible.
    /// </summary>
    private static WizRound Deal(WizRound view, int me, bool[] seen, Random rng)
    {
        var sample = view.Clone();
        var mine = new HashSet<int>(view.Hands[me]);
        var pool = new List<int>();
        for (var c = 0; c < WizCard.Count; c++) if (!seen[c] && !mine.Contains(c)) pool.Add(c);
        for (var i = pool.Count - 1; i > 0; i--) { var j = rng.Next(i + 1); (pool[i], pool[j]) = (pool[j], pool[i]); }

        var seats = Enumerable.Range(0, view.N).Where(s => s != me).OrderByDescending(s => Enumerable.Range(0, 4).Count(x => view.Void[s, x])).ToList();
        foreach (var s in seats)
        {
            var need = view.Hands[s].Count;
            var hand = new List<int>();
            for (var i = 0; i < pool.Count && hand.Count < need; i++)
            {
                var c = pool[i];
                if (WizCard.IsNumber(c) && view.Void[s, WizCard.Suit(c)]) continue;
                hand.Add(c); pool.RemoveAt(i); i--;
            }
            while (hand.Count < need && pool.Count > 0) { hand.Add(pool[^1]); pool.RemoveAt(pool.Count - 1); }   // not enough fits: ignore the voids
            sample.Hands[s].Clear();
            sample.Hands[s].AddRange(hand);
        }
        return sample;
    }

    /// <summary>
    /// Medium's play, for one trick. A Wizard is a trick in the bank: it wins whenever it is played (unless another Wizard is already in the
    /// trick), so the question is never "should I win this trick with it?" but "do I have anything better to win this trick with?". So:
    ///
    ///  - Count the Wizards in hand against the tricks still needed. If they cover the bid, the rest of the hand plays to LOSE, and the Wizards are
    ///    held back (they are played when nothing else is left, or when the bot has gone over its bid and a Wizard dumped on a trick already won
    ///    by another Wizard costs nothing).
    ///  - If the bid needs more than the Wizards, chase the rest of it with ordinary cards, winning as cheaply as possible, and spend a Wizard
    ///    only when every remaining trick must be won, or when the lead has nothing strong to try with.
    ///  - Not needing any more tricks: lose as expensively as possible (dump Jesters and the high cards that can't win) and lead low.
    /// </summary>
    public static int Policy(WizRound r, int seat, bool[]? seen = null, Random? rng = null, double eager = 1.0)
    {
        var legal = r.Legal(seat);
        if (legal.Count == 1) return legal[0];
        var wizards = r.Hands[seat].Count(WizCard.IsWizard);
        var need = r.Bids[seat] - r.Won[seat];
        var spare = need - wizards;                  // tricks still to find without the Wizards
        var chasing = spare > 0;
        var mustWinAll = need >= r.TricksLeft;

        if (!chasing)
        {
            // Wizards cover the bid (or there is no bid left to make): hold them, and play to lose with the rest.
            var pool = need > 0 ? legal.Where(c => !WizCard.IsWizard(c)).ToList() : legal;
            if (pool.Count == 0) pool = legal;
            if (r.Trick.Count == 0 && need > 0 && seen is not null && rng is not null && rng.NextDouble() < LeadWizardChance(r, seat, seen, wizards, eager))
                return legal.First(WizCard.IsWizard);
            return r.Trick.Count == 0 ? LeadWeak(r, pool) : AvoidTrick(r, seat, pool);
        }

        var plain = legal.Where(c => !WizCard.IsWizard(c)).ToList();
        if (plain.Count == 0) return legal[0];

        if (r.Trick.Count == 0)
        {
            if (HasStrongLead(r, plain)) return LeadStrong(r, plain, mustWinAll);
            if (mustWinAll && wizards > 0) return legal.First(WizCard.IsWizard);
            return LeadStrong(r, plain, mustWinAll);
        }

        var winning = plain.Where(c => WinsNow(r, seat, c)).ToList();
        if (winning.Count > 0) return winning.OrderBy(c => Power(r, c)).First();
        if (mustWinAll && wizards > 0 && WinsNow(r, seat, legal.First(WizCard.IsWizard))) return legal.First(WizCard.IsWizard);
        return plain.OrderBy(c => Power(r, c)).First();                       // can't win it cheaply: give it up with the weakest card
    }

    /// <summary>
    /// The chance that a bot whose Wizard covers its bid leads it now instead of holding it. Holding a Wizard has a risk (another Wizard played
    /// before yours in the same trick beats it, and you miss the trick you banked) and so does leading it (you keep the lead and have to lose it
    /// again later, and may win a trick you didn't want). The risk of holding grows with the Wizards still out and with the number of tricks
    /// still to play, and is nothing once every other Wizard has been seen. <paramref name="eager"/> is the bot's own temperament (about 0.5 to
    /// 1.5): some bots lead their Wizards early, some sit on them, and none of them does the same thing every time, so nobody can count on it.
    /// </summary>
    public static double LeadWizardChance(WizRound r, int seat, bool[] seen, int wizards, double eager)
    {
        var seenWizards = 0;
        for (var c = WizCard.FirstWizard; c < WizCard.FirstJester; c++) if (seen[c]) seenWizards++;
        var out_ = WizCard.FirstJester - WizCard.FirstWizard - seenWizards - wizards;    // Wizards somebody else might still hold
        if (out_ <= 0 || r.TricksLeft <= 1) return 0;
        var mine = r.Hands[seat].Count;
        var unknown = WizCard.Count - seen.Count(x => x) - mine;
        var others = (r.N - 1) * mine;
        var chanceHeld = 1 - Math.Pow(1 - Math.Min(1.0, others / (double)Math.Max(1, unknown)), out_);
        var exposure = Math.Min(1.0, (r.TricksLeft - 1) / 4.0);
        return Math.Clamp(chanceHeld * exposure * 0.55 * eager, 0, 0.85);
    }

    /// <summary>Plays to lose the trick: a Jester if there is one, otherwise the highest card that still loses; if every card wins, the cheapest.</summary>
    private static int AvoidTrick(WizRound r, int seat, List<int> pool)
    {
        var winning = pool.Where(c => WinsNow(r, seat, c)).ToList();
        var losing = pool.Except(winning).ToList();
        if (losing.Count > 0)
        {
            var jester = losing.FirstOrDefault(WizCard.IsJester, -1);
            return jester >= 0 ? jester : losing.OrderByDescending(c => Power(r, c)).First();
        }
        return winning.OrderBy(c => Power(r, c)).First();
    }

    private static bool HasStrongLead(WizRound r, List<int> plain) =>
        plain.Any(c => WizCard.IsNumber(c) && (WizCard.Suit(c) == r.Trump ? WizCard.Rank(c) >= 12 : WizCard.Rank(c) >= 13));

    private static int LeadWeak(WizRound r, List<int> legal)
    {
        var jester = legal.FirstOrDefault(WizCard.IsJester, -1);
        if (jester >= 0) return jester;
        var plain = legal.Where(c => WizCard.IsNumber(c) && WizCard.Suit(c) != r.Trump).ToList();
        if (plain.Count > 0) return plain.OrderBy(WizCard.Rank).First();
        var trumps = legal.Where(WizCard.IsNumber).ToList();
        if (trumps.Count > 0) return trumps.OrderBy(WizCard.Rank).First();
        return legal[0];
    }

    private static int LeadStrong(WizRound r, List<int> legal, bool mustWinAll)
    {
        var wizard = legal.FirstOrDefault(WizCard.IsWizard, -1);
        if (wizard >= 0) return wizard;
        var trumps = legal.Where(c => WizCard.IsNumber(c) && WizCard.Suit(c) == r.Trump).OrderByDescending(WizCard.Rank).ToList();
        if (trumps.Count > 0 && (mustWinAll || WizCard.Rank(trumps[0]) >= 12)) return trumps[0];
        var high = legal.Where(c => WizCard.IsNumber(c) && WizCard.Suit(c) != r.Trump && WizCard.Rank(c) >= 13).OrderByDescending(WizCard.Rank).ToList();
        if (high.Count > 0) return high[0];
        if (mustWinAll && trumps.Count > 0) return trumps[0];
        var weak = LeadWeak(r, legal);
        return weak;
    }

    private static bool WinsNow(WizRound r, int seat, int card)
    {
        var plays = new List<(int Seat, int Card)>(r.Trick) { (seat, card) };
        return WizRound.WinnerOf(plays, r.Trump) == seat;
    }

    /// <summary>How strong a card is in the trick being played (higher beats lower; a Jester is the weakest).</summary>
    private static int Power(WizRound r, int card)
    {
        if (WizCard.IsWizard(card)) return 1000;
        if (WizCard.IsJester(card)) return -1;
        var rank = WizCard.Rank(card);
        if (WizCard.Suit(card) == r.Trump) return 200 + rank;
        return WizCard.Suit(card) == r.Led() ? 100 + rank : rank;
    }
}
