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
    public static bool MoonPlans { get; set; } = true;
    public static int MoonSlack { get; set; } = 2;

    // ------------------------------------------------------------------ passing

    public static int[] ChoosePass(HsLevel level, IReadOnlyList<int> hand, Random rng)
    {
        if (level == HsLevel.Easy)
            return hand.OrderByDescending(c => HsCard.Rank(c) + rng.NextDouble() * 6).Take(3).ToArray();

        if (MoonHand(hand))
        {
            // a hand that might shoot the moon keeps its hearts, its queen and its high cards, and passes away the little ones
            return hand.Where(c => !HsCard.IsHeart(c) && !HsCard.IsQueenOfSpades(c)).OrderBy(HsCard.Rank).Concat(hand.Where(HsCard.IsHeart).OrderBy(HsCard.Rank)).Take(3).ToArray();
        }

        var spades = hand.Count(c => HsCard.Suit(c) == HsCard.Spades);
        var lowSpades = hand.Count(c => HsCard.Suit(c) == HsCard.Spades && HsCard.Rank(c) < 12);
        // short suits are a strength: a suit that can be emptied on the pass gives a void, and a void lets you dump the queen and high hearts at once
        var voidSuit = -1;
        for (var suit = 0; suit < 4; suit++)
        {
            if (suit == HsCard.Spades || suit == HsCard.Hearts) continue;
            var len = hand.Count(x => HsCard.Suit(x) == suit);
            if (len is >= 1 and <= 3 && (voidSuit < 0 || len < hand.Count(x => HsCard.Suit(x) == voidSuit))) voidSuit = suit;
        }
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
            if (suit == voidSuit) v += 18 - length * 2;                                 // and the shortest is the one to empty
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
        if (MoonPlan(r, seat)) return MoonPlay(r, seat, legal);
        if (r.Trick.Count == 0) return Lead(r, seat, legal);

        var led = r.LedSuit;
        var follow = legal.Where(c => HsCard.Suit(c) == led).ToList();
        var winning = r.Trick.Where(t => HsCard.Suit(t.Card) == led).Max(t => HsCard.Rank(t.Card));
        var points = r.Trick.Sum(t => HsCard.Points(t.Card));
        var last = r.Trick.Count == 3;

        if (follow.Count > 0)
        {
            var moon = Suspect(r, seat);
            if (moon >= 0 && points > 0)
            {
                var over = follow.Where(c => HsCard.Rank(c) > winning).OrderBy(HsCard.Rank).ToList();
                if (over.Count > 0) return over[0];                                     // take it ourselves and spoil the moon
            }
            // a trick that costs nothing and cannot turn into points is worth taking, because it spends a high card while that is cheap
            if (SafeToTake(r, seat, led, points)) return follow.OrderByDescending(HsCard.Rank).First();
            var under = follow.Where(c => HsCard.Rank(c) < winning).OrderByDescending(HsCard.Rank).ToList();
            if (under.Count > 0) return under[0];                                         // otherwise lose it, and as high as we can
            return last ? follow.OrderByDescending(HsCard.Rank).First() : follow.OrderBy(HsCard.Rank).First();
        }

        // cannot follow suit: get rid of the dangerous cards, but never onto a trick that somebody who may be shooting the moon is winning
        var suspect = Suspect(r, seat);
        if (suspect >= 0 && Winning(r) == suspect)
        {
            var clean = legal.Where(c => !HsCard.IsPointCard(c)).ToList();
            if (clean.Count > 0) return clean.OrderByDescending(c => HsCard.Rank(c) - r.Hands[seat].Count(x => HsCard.Suit(x) == HsCard.Suit(c)) * 0.4).First();
        }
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

    /// <summary>The seat that is winning the trick so far.</summary>
    private static int Winning(HRound r)
    {
        var led = r.LedSuit;
        return r.Trick.Where(t => HsCard.Suit(t.Card) == led).OrderByDescending(t => HsCard.Rank(t.Card)).First().Seat;
    }

    /// <summary>Somebody else who has taken every point so far, once that is the queen and a few hearts: they may be shooting the moon. Otherwise -1.</summary>
    private static int Suspect(HRound r, int seat)
    {
        var total = r.Taken.Sum();
        if (total < 16) return -1;
        for (var i = 0; i < HRound.Seats; i++) if (i != seat && r.Taken[i] == total) return i;
        return -1;
    }

    // ------------------------------------------------------------------ the moon

    /// <summary>How many of the cards still in this hand should win their tricks. A card wins if nothing higher is still out, or once everyone has been drawn out of its suit.</summary>
    private static int ProjectedWins(HRound r, int seat, out bool heartsSafe)
    {
        var hand = r.Hands[seat];
        var wins = 0;
        heartsSafe = true;
        for (var suit = 0; suit < 4; suit++)
        {
            var mine = hand.Where(c => HsCard.Suit(c) == suit).OrderByDescending(HsCard.Rank).ToList();
            var unseen = new List<int>();
            for (var rank = 2; rank <= 14; rank++) { var c = HsCard.Make(suit, rank); if (!r.Played[c] && !hand.Contains(c)) unseen.Add(rank); }
            if (suit == HsCard.Hearts && unseen.Count > 0 && (mine.Count == 0 || unseen.Any(u => u > HsCard.Rank(mine[0])))) heartsSafe = false;
            for (var i = 0; i < mine.Count; i++)
            {
                var rank = HsCard.Rank(mine[i]);
                if (!unseen.Any(u => u > rank) || unseen.Count - 3 * i <= 0) wins++;
            }
        }
        return wins;
    }

    private static bool Plausible(HRound r, int seat)
    {
        var n = r.Hands[seat].Count;
        var wins = ProjectedWins(r, seat, out var heartsSafe);
        var slack = n >= 9 ? MoonSlack : n >= 5 ? Math.Min(2, MoonSlack) : 1;
        return heartsSafe && wins >= n - slack;
    }

    /// <summary>Whether a fresh hand looks strong enough to try for the moon: the queen, hearts that win, and little else to lose.</summary>
    private static bool MoonHand(IReadOnlyList<int> hand)
    {
        if (!MoonPlans || !hand.Contains(HsCard.QueenOfSpades)) return false;
        var r = new HRound();
        r.Hands[0].AddRange(hand);
        return Plausible(r, 0);
    }

    /// <summary>Going for the moon: nobody else has a point, we hold (or took) the queen, and the hand still looks as though it can win what is left.</summary>
    private static bool MoonPlan(HRound r, int seat)
    {
        if (!MoonPlans || r.Taken[seat] != r.Taken.Sum()) return false;
        var hand = r.Hands[seat];
        if (!hand.Contains(HsCard.QueenOfSpades) && !r.Played[HsCard.QueenOfSpades]) return false;
        return Plausible(r, seat);
    }

    private static int MoonPlay(HRound r, int seat, List<int> legal)
    {
        var hand = r.Hands[seat];
        bool Master(int c)
        {
            var suit = HsCard.Suit(c);
            for (var rank = HsCard.Rank(c) + 1; rank <= 14; rank++) { var o = HsCard.Make(suit, rank); if (!r.Played[o] && !hand.Contains(o)) return false; }
            return true;
        }
        if (r.Trick.Count == 0)
        {
            var masters = legal.Where(c => Master(c) && c != HsCard.QueenOfSpades).ToList();
            if (masters.Count > 0) return masters.OrderBy(c => HsCard.IsHeart(c) ? 0 : 1).ThenByDescending(HsCard.Rank).First();   // cash winners, hearts first to draw out theirs
            if (legal.Contains(HsCard.QueenOfSpades) && Master(HsCard.QueenOfSpades)) return HsCard.QueenOfSpades;
            return legal.Where(c => c != HsCard.QueenOfSpades).DefaultIfEmpty(legal[0]).OrderByDescending(HsCard.Rank).First();
        }
        var led = r.LedSuit;
        var follow = legal.Where(c => HsCard.Suit(c) == led).ToList();
        if (follow.Count > 0)
        {
            var best = follow.OrderByDescending(HsCard.Rank).First();
            if (best == HsCard.QueenOfSpades && !Master(best)) return follow.Where(c => c != best).DefaultIfEmpty(best).OrderByDescending(HsCard.Rank).First();
            return best;
        }
        // out of the suit: throw the least useful card that carries no points
        var junk = legal.Where(c => !HsCard.IsPointCard(c)).OrderBy(HsCard.Rank).ToList();
        return junk.Count > 0 ? junk[0] : legal.OrderBy(HsCard.Rank).First();
    }

    /// <summary>
    /// Whether taking the trick being played is harmless: no points in it so far, and nobody still to play is likely to be able to add any. That is
    /// true when we play last, and on the early rounds of a suit while everybody still holds it. (The first trick of the hand always qualifies,
    /// since nobody may put points on it.)
    /// </summary>
    private static bool SafeToTake(HRound r, int seat, int led, int points)
    {
        if (points > 0 || led == HsCard.Hearts) return false;
        if (r.TrickNo == 0) return true;
        var after = 3 - r.Trick.Count;
        if (after == 0) return true;
        var unseen = UnseenInSuit(r, seat, led);
        for (var k = 1; k <= after; k++) if (r.Void[(seat + k) % 4, led]) return false;
        if (led == HsCard.Spades && !r.Played[HsCard.QueenOfSpades] && !r.Hands[seat].Contains(HsCard.QueenOfSpades)) return false;   // the queen may land on it
        return unseen >= 4 * after;
    }

    private static int UnseenInSuit(HRound r, int seat, int suit)
    {
        var n = 0;
        for (var rank = 2; rank <= 14; rank++)
        {
            var c = HsCard.Make(suit, rank);
            if (!r.Played[c] && !r.Hands[seat].Contains(c)) n++;
        }
        return n;
    }

    /// <summary>
    /// Leading wants to lose the lead: a card that somebody else will almost surely beat. For each card this guesses the chance that it wins (everyone
    /// else holds a random share of the cards of its suit still out) and charges the points that would come with winning, plus a little for being
    /// the one who has to lead again.
    /// </summary>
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
            if (c == HsCard.QueenOfSpades) return 1000;
            if (r.TrickNo >= 9) return -rank + (HsCard.IsHeart(c) ? 30 : 0);   // late on, lead high while it is safe

            var unseen = UnseenInSuit(r, seat, suit);
            var lower = 0;
            for (var k = 2; k < rank; k++) { var o = HsCard.Make(suit, k); if (!r.Played[o] && !hand.Contains(o)) lower++; }
            // with nobody holding the suit the card simply wins, and the others get to dump their worst on it
            var win = unseen == 0 ? 1.0 : Math.Pow((double)lower / unseen, 3);
            var dump = 3.0 / (unseen + 1);
            var bite = (HsCard.IsHeart(c) ? 1.0 : 0.0) + dump + (suit == HsCard.Spades && !queenOut ? 2.0 : 0.0) + 3.0;
            double v = win * bite + rank * 0.05;
            if (suit == HsCard.Spades && !queenOut)
            {
                if (holdsQueen) { if (spades < 4) v += 40; }           // would hand ourselves the queen
                else if (rank < 12)
                {
                    // anything under the queen flushes her out onto somebody else, so a small spade is the lead; the one exception is holding
                    // the ace or king with hardly any small spades, because those small ones are what lets you duck when spades come back
                    var small = hand.Count(x => HsCard.Suit(x) == HsCard.Spades && HsCard.Rank(x) < 12);
                    v = !bigSpade || small >= 3 ? -5 + rank * 0.05 : v + 18;
                }
            }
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
