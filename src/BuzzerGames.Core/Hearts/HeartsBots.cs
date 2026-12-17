using System.Diagnostics;

namespace BuzzerGames.Core.Hearts;

/// <summary>
/// The computer players. A bot gets a <see cref="HRound"/> in which the other seats' hands are only placeholders of the right length, so it knows
/// just what a person at the table would: its own cards, what has been played and who has failed to follow which suit.
///
/// Easy plays legal cards and mostly the lowest one. Medium plays the usual way: duck under the trick when points are in it, get rid of the Queen of
/// Spades and high hearts when it cannot follow, lead low and away from hearts, and step in when somebody looks like shooting the moon. Hard does
/// what a careful player does in their head: it deals the unseen cards to the others at random (never giving anyone a suit they showed they lacked),
/// plays each candidate card to the end of the hand with Medium's rules, and picks the one that costs the fewest points on average.
/// </summary>
internal static class HeartsBots
{
    public static int HardBudgetMs { get; set; } = 150;
    public static int HardMaxSamples { get; set; } = 60;

    // ------------------------------------------------------------------ passing

    public static int[] ChoosePass(HsLevel level, IReadOnlyList<int> hand, Random rng)
    {
        if (level == HsLevel.Easy)
            return hand.OrderByDescending(c => HsCard.Rank(c) + rng.NextDouble() * 6).Take(3).ToArray();

        var spades = hand.Count(c => HsCard.Suit(c) == HsCard.Spades);
        var lowSpades = hand.Count(c => HsCard.Suit(c) == HsCard.Spades && HsCard.Rank(c) < 12);
        double Score(int c)
        {
            var rank = HsCard.Rank(c);
            var suit = HsCard.Suit(c);
            var length = hand.Count(x => HsCard.Suit(x) == suit);
            double v = rank;
            if (HsCard.IsQueenOfSpades(c)) v += lowSpades >= 4 ? -8 : 60;            // keep it only with plenty of small spades to guard it
            else if (suit == HsCard.Spades && rank > 12) v += spades <= 5 ? 25 : 0;    // the ace and king of spades catch the queen
            else if (suit == HsCard.Spades) v -= 6;                                    // small spades protect your own queen
            if (HsCard.IsHeart(c)) v += rank >= 10 ? 12 : 2;                          // high hearts are liabilities
            if (suit != HsCard.Spades && length <= 3) v += (4 - length) * 2.5;         // short suits can be emptied
            if (c == HsCard.TwoOfClubs) v -= 4;                                         // leads the first trick, a safe lead
            return v;
        }
        return hand.OrderByDescending(Score).Take(3).ToArray();
    }

    // ------------------------------------------------------------------ playing

    public static int Play(HsLevel level, HRound view, int seat, Random rng)
    {
        var legal = view.Legal(seat);
        if (legal.Count == 1) return legal[0];
        switch (level)
        {
            case HsLevel.Easy:
                if (rng.NextDouble() < 0.45) return legal[rng.Next(legal.Count)];
                return legal.OrderBy(c => HsCard.Rank(c) + (HsCard.IsHeart(c) ? 0.5 : 0)).First();
            case HsLevel.Hard:
                return HardPlay(view, seat, legal, rng);
            default:
                return MediumPlay(view, seat, legal);
        }
    }

    public static int MediumPlay(HRound r, int seat, List<int> legal)
    {
        if (r.Trick.Count == 0) return Lead(r, seat, legal);

        var led = r.LedSuit;
        var follow = legal.Where(c => HsCard.Suit(c) == led).ToList();
        var winning = r.Trick.Where(t => HsCard.Suit(t.Card) == led).Max(t => HsCard.Rank(t.Card));
        var points = r.Trick.Sum(t => HsCard.Points(t.Card));
        var last = r.Trick.Count == 3;

        if (follow.Count > 0)
        {
            var moon = r.MoonWatch();
            if (moon >= 0 && moon != seat && points > 0)
            {
                var over = follow.Where(c => HsCard.Rank(c) > winning).OrderBy(HsCard.Rank).ToList();
                if (over.Count > 0) return over[0];                                     // take it ourselves and spoil the moon
            }
            var under = follow.Where(c => HsCard.Rank(c) < winning).OrderByDescending(HsCard.Rank).ToList();
            if (under.Count > 0) return under[0];                                         // duck as high as we can
            if (last && points == 0 && led != HsCard.Hearts) return follow.OrderByDescending(HsCard.Rank).First();   // safe to take: spend a high card
            return last ? follow.OrderByDescending(HsCard.Rank).First() : follow.OrderBy(HsCard.Rank).First();
        }

        // cannot follow suit: get rid of the dangerous cards
        if (legal.Contains(HsCard.QueenOfSpades)) return HsCard.QueenOfSpades;
        var hearts = legal.Where(HsCard.IsHeart).OrderByDescending(HsCard.Rank).ToList();
        if (hearts.Count > 0 && r.TrickNo > 0) return hearts[0];
        var queenOut = r.Played[HsCard.QueenOfSpades];
        double Danger(int c)
        {
            var suit = HsCard.Suit(c);
            var length = r.Hands[seat].Count(x => HsCard.Suit(x) == suit);
            var d = HsCard.Rank(c) * 1.0 - length * 0.4;
            if (suit == HsCard.Spades && !queenOut && HsCard.Rank(c) > 12) d += 8;     // the ace and king of spades will catch the queen
            return d;
        }
        return legal.OrderByDescending(Danger).First();
    }

    private static int Lead(HRound r, int seat, List<int> legal)
    {
        var hand = r.Hands[seat];
        var queenOut = r.Played[HsCard.QueenOfSpades];
        var holdsQueen = hand.Contains(HsCard.QueenOfSpades);
        var bigSpade = hand.Any(c => HsCard.Suit(c) == HsCard.Spades && HsCard.Rank(c) >= 13);
        var spades = hand.Count(c => HsCard.Suit(c) == HsCard.Spades);
        double Cost(int c)
        {
            var rank = HsCard.Rank(c);
            var suit = HsCard.Suit(c);
            double v = rank;
            if (c == HsCard.QueenOfSpades) return 1000;
            if (suit == HsCard.Spades && !queenOut)
            {
                if (holdsQueen && spades < 4) v += 40;                 // would hand ourselves the queen
                else if (bigSpade && rank < 12) v += 18;
                else if (!holdsQueen && !bigSpade && rank < 12) v -= 7; // a low spade can flush the queen out onto somebody else
            }
            if (HsCard.IsHeart(c)) v += 10;
            if (r.TrickNo >= 9) v = -rank + (HsCard.IsHeart(c) ? 30 : 0);   // late on, lead high while it is safe
            return v;
        }
        return legal.OrderBy(Cost).First();
    }

    // ------------------------------------------------------------------ Hard

    private static int HardPlay(HRound view, int seat, List<int> legal, Random rng)
    {
        var sw = Stopwatch.StartNew();
        var cost = new double[legal.Count];
        var samples = 0;
        while (samples < HardMaxSamples && (samples < 4 || sw.ElapsedMilliseconds < HardBudgetMs))
        {
            var guess = Deal(view, seat, rng);
            for (var k = 0; k < legal.Count; k++)
            {
                var sim = guess.Clone();
                sim.Play(seat, legal[k]);
                while (!sim.Over) sim.Play(sim.ToPlay, MediumPlay(sim, sim.ToPlay, sim.Legal(sim.ToPlay)));
                var shooter = sim.Shooter();
                cost[k] += shooter == seat ? -26 : shooter >= 0 ? 20 : sim.Taken[seat];
            }
            samples++;
        }
        var best = 0;
        for (var k = 1; k < legal.Count; k++)
            if (cost[k] < cost[best] - 1e-9 || (Math.Abs(cost[k] - cost[best]) < 1e-9 && HsCard.Rank(legal[k]) < HsCard.Rank(legal[best]))) best = k;
        return legal[best];
    }

    /// <summary>A guess at the whole table: the unseen cards dealt to the others, nobody holding a suit they have shown they lack.</summary>
    private static HRound Deal(HRound view, int seat, Random rng)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var guess = view.Clone();
            var unseen = Enumerable.Range(0, 52).Where(c => !view.Played[c] && !view.Hands[seat].Contains(c)).OrderBy(_ => rng.Next()).ToList();
            var need = new int[HRound.Seats];
            for (var i = 0; i < HRound.Seats; i++) { if (i != seat) { need[i] = view.Hands[i].Count; guess.Hands[i].Clear(); } }
            var ok = true;
            // the most constrained seats pick first
            foreach (var card in unseen)
            {
                var suit = HsCard.Suit(card);
                var options = Enumerable.Range(0, HRound.Seats).Where(i => i != seat && need[i] > 0 && !view.Void[i, suit]).ToList();
                if (options.Count == 0) { ok = false; break; }
                var total = options.Sum(i => need[i]);
                var roll = rng.Next(total);
                var pick = options[0];
                foreach (var i in options) { if (roll < need[i]) { pick = i; break; } roll -= need[i]; }
                guess.Hands[pick].Add(card);
                need[pick]--;
            }
            if (ok) return guess;
        }
        // could not honour every void: deal without them
        var fallback = view.Clone();
        var rest = Enumerable.Range(0, 52).Where(c => !view.Played[c] && !view.Hands[seat].Contains(c)).OrderBy(_ => rng.Next()).ToList();
        var at = 0;
        for (var i = 0; i < HRound.Seats; i++)
        {
            if (i == seat) continue;
            var n = view.Hands[i].Count;
            fallback.Hands[i].Clear();
            fallback.Hands[i].AddRange(rest.Skip(at).Take(n));
            at += n;
        }
        return fallback;
    }

    // ------------------------------------------------------------------ the moon

    /// <summary>The shooter picks: true adds 26 to everyone else, false takes 26 off their own score.</summary>
    public static bool AddToOthers(int[] scores, int shooter)
    {
        var others = Enumerable.Range(0, scores.Length).Where(i => i != shooter).ToList();
        var after = others.Select(i => scores[i] + 26).ToList();
        var myLow = scores[shooter];
        return after.Max() >= 100 && myLow < after.Min();
    }
}
