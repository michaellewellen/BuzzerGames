using BuzzerGames.Core.Hearts;
using BuzzerGames.Core.Wizard;

static class HeartsChecks
{
    static int C(int suit, int rank) => WizCard.Number(suit, rank);   // suit 0 spades, 1 hearts, 2 diamonds, 3 clubs

    sealed class Rig
    {
        public DateTime Now = new(2026, 1, 1);
        public readonly HeartsGame Game;
        public readonly List<Guid> Tokens = [];
        public Rig(int people, Func<int, IReadOnlyList<int>>? deck = null, int seed = 1, HsBotSetting level = HsBotSetting.Medium)
        {
            Game = new HeartsGame("TEST", new Random(seed), () => Now, deck);
            for (var i = 0; i < people; i++) Tokens.Add(Game.JoinPlayer("P" + i).Token);
            Game.SetBots(Tokens[0], level);
        }
        public void Step(int ms) { Now = Now.AddMilliseconds(ms); Game.Tick(); }

        /// <summary>Every person does the first thing they can (passing their first three cards, playing their first legal card) until the phase changes.</summary>
        public void Drive(Func<HsPhase, bool> stop, int guard = 4000)
        {
            for (var i = 0; i < guard && !stop(Game.Snapshot().Phase); i++)
            {
                var acted = false;
                foreach (var t in Tokens)
                {
                    var h = Game.Hand(t)!;
                    if (h.ToPass) { Game.PassCards(t, h.Cards.Take(3).ToList()); acted = true; }
                    else if (h.ToPlay) { Game.Play(t, h.Legal[0]); acted = true; }
                    else if (h.ToChooseMoon) { Game.ChooseMoon(t, false); acted = true; }
                }
                if (!acted) Step(3000);
            }
        }
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Hearts");
        var identity = (int _) => (IReadOnlyList<int>)Enumerable.Range(0, 52).ToList();

        run("hearts: a heart is 1, the Queen of Spades 13, the Jack of Diamonds nothing, 26 a hand", () =>
        {
            Check.Equal(26, Enumerable.Range(0, 52).Sum(HsCard.Points), "a hand's points");
            Check.Equal(13, HsCard.Points(C(0, 12)), "queen of spades");
            Check.Equal(0, HsCard.Points(C(2, 11)), "jack of diamonds");
            Check.Equal(1, HsCard.Points(C(1, 2)), "a heart");
        });

        run("hearts: the first trick is led with the 2 of clubs, and takes no points unless you hold nothing else", () =>
        {
            var r = new HRound();
            r.Hands[0].AddRange([C(3, 2), C(3, 9), C(1, 5)]);
            Check.Equal(1, r.Legal(0).Count, "only the 2 of clubs leads");
            r.Play(0, C(3, 2));
            r.Hands[1].AddRange([C(1, 3), C(0, 12), C(2, 4)]);            // no clubs: a heart, the queen, a diamond
            var legal = r.Legal(1);
            Check.True(legal.Count == 1 && legal[0] == C(2, 4), "only the diamond: no points on trick one");
            r.Hands[2].AddRange([C(1, 3), C(0, 12)]);                       // only point cards
            Check.Equal(2, r.Legal(2).Count, "all point cards: anything goes");
            r.Hands[3].AddRange([C(3, 7), C(1, 9)]);
            Check.True(r.Legal(3).SequenceEqual([C(3, 7)]), "must follow suit");
        });

        run("hearts: hearts can't be led until one has been played (the queen doesn't count), unless you hold only hearts", () =>
        {
            var r = new HRound();
            for (var i = 0; i < 4; i++) r.Hands[i].AddRange([C(3, 2 + i), C(0, 3 + i), C(1, 4 + i), C(2, 5 + i)]);
            r.Play(0, C(3, 2)); r.Play(1, C(3, 3)); r.Play(2, C(3, 4)); r.Play(3, C(3, 5));
            Check.Equal(3, r.ToPlay, "the highest club won");
            Check.True(!r.Legal(3).Any(HsCard.IsHeart), "no hearts to lead");
            r.Hands[3].Add(C(0, 12));
            r.Play(3, C(0, 12));                                           // led the queen of spades
            r.Play(0, C(0, 3));
            r.Play(1, C(0, 4));
            r.Play(2, C(0, 5));
            Check.True(!r.HeartsBroken, "the queen doesn't break hearts");
            var only = new HRound();
            only.Hands[0].AddRange([C(1, 2), C(1, 9)]);
            only.Play(0, C(1, 2));
            Check.True(only.HeartsBroken, "a heart breaks hearts");
            var lead = new HRound();
            lead.Hands[1].AddRange([C(1, 2), C(1, 9)]);
            lead.Play(1, C(1, 9));           // opening the hand with it in this check: only hearts held, so nothing blocks it
            Check.True(lead.HeartsBroken, "and a hand of only hearts may lead them");
        });

        run("hearts: two people sit across from each other, one person gets three computer players", () =>
        {
            var two = new Rig(2); two.Game.Start(two.Tokens[0]);
            var s = two.Game.Snapshot();
            Check.True(!s.Seats[0].IsBot && s.Seats[1].IsBot && !s.Seats[2].IsBot && s.Seats[3].IsBot, "people across");
            var one = new Rig(1); one.Game.Start(one.Tokens[0]);
            Check.Equal(3, one.Game.Snapshot().Seats.Count(x => x.IsBot), "three bots");
            var four = new Rig(4); four.Game.Start(four.Tokens[0]);
            Check.Equal(0, four.Game.Snapshot().Seats.Count(x => x.IsBot), "no bots");
            Check.True(!four.Game.JoinPlayer("fifth").Ok, "no fifth");
        });

        run("hearts: passes go left, right, across, then none, and the cards arrive where they should", () =>
        {
            var r = new Rig(4, identity);
            r.Game.Start(r.Tokens[0]);
            // identity deal: seat 0 holds the spades, 1 the hearts, 2 the diamonds, 3 the clubs
            Check.Equal(0, r.Game.Snapshot().Direction, "first hand passes left");
            var give = r.Tokens.Select(t => r.Game.Hand(t)!.Cards.Take(3).ToList()).ToList();
            for (var i = 0; i < 4; i++) Check.Ok(r.Game.PassCards(r.Tokens[i], give[i]));
            for (var i = 0; i < 4; i++)
                Check.True(r.Game.Hand(r.Tokens[(i + 1) % 4])!.Received.OrderBy(x => x).SequenceEqual(give[i].OrderBy(x => x)), $"seat {i} passed left");

            r.Drive(p => p == HsPhase.HandOver);
            Check.Ok(r.Game.Continue(r.Tokens[0]));
            Check.Equal(1, r.Game.Snapshot().Direction, "second hand passes right");
            give = r.Tokens.Select(t => r.Game.Hand(t)!.Cards.Take(3).ToList()).ToList();
            for (var i = 0; i < 4; i++) r.Game.PassCards(r.Tokens[i], give[i]);
            for (var i = 0; i < 4; i++)
                Check.True(r.Game.Hand(r.Tokens[(i + 3) % 4])!.Received.OrderBy(x => x).SequenceEqual(give[i].OrderBy(x => x)), $"seat {i} passed right");

            r.Drive(p => p == HsPhase.HandOver);
            r.Game.Continue(r.Tokens[0]);
            Check.Equal(2, r.Game.Snapshot().Direction, "third hand passes across");
            give = r.Tokens.Select(t => r.Game.Hand(t)!.Cards.Take(3).ToList()).ToList();
            for (var i = 0; i < 4; i++) r.Game.PassCards(r.Tokens[i], give[i]);
            for (var i = 0; i < 4; i++)
                Check.True(r.Game.Hand(r.Tokens[(i + 2) % 4])!.Received.OrderBy(x => x).SequenceEqual(give[i].OrderBy(x => x)), $"seat {i} passed across");

            r.Drive(p => p == HsPhase.HandOver);
            r.Game.Continue(r.Tokens[0]);
            Check.Equal(3, r.Game.Snapshot().Direction, "fourth hand is a hold 'em");
            Check.Equal(HsPhase.Playing, r.Game.Snapshot().Phase, "no passing phase");
            Check.Equal(0, r.Game.Audit().Count, "every card accounted for");
        });

        run("hearts: you must choose exactly three cards you hold, and only once", () =>
        {
            var r = new Rig(4, identity);
            r.Game.Start(r.Tokens[0]);
            var hand = r.Game.Hand(r.Tokens[0])!.Cards;
            Check.Fails(r.Game.PassCards(r.Tokens[0], hand.Take(2).ToList()), "two cards");
            Check.Fails(r.Game.PassCards(r.Tokens[0], [hand[0], hand[0], hand[1]]), "a repeat");
            Check.Fails(r.Game.PassCards(r.Tokens[0], [hand[0], hand[1], C(1, 5)]), "not held");
            Check.Ok(r.Game.PassCards(r.Tokens[0], hand.Take(3).ToList()));
            Check.Fails(r.Game.PassCards(r.Tokens[0], hand.Skip(3).Take(3).ToList()), "twice");
            Check.True(r.Game.Snapshot().Seats[0].Ready, "marked ready");
        });

        run("hearts: shooting the moon lets the shooter take off 26 or add 26 to everyone else", () =>
        {
            // hand 4 (no passing): seat 0 holds every club and leads, so takes every trick; the others must throw every heart and the queen on it
            Func<int, IReadOnlyList<int>> deal = h => h == 4
                ? [.. Enumerable.Range(39, 13), .. Enumerable.Range(13, 13), .. Enumerable.Range(0, 13), .. Enumerable.Range(26, 13)]
                : identity(h);
            foreach (var add in new[] { false, true })
            {
                var r = new Rig(4, deal);
                r.Game.Start(r.Tokens[0]);
                for (var hand = 1; hand <= 3; hand++) { r.Drive(p => p == HsPhase.HandOver); r.Game.Continue(r.Tokens[0]); }
                var before = r.Game.Snapshot().Seats.Select(s => s.Score).ToArray();
                for (var i = 0; i < 4000 && r.Game.Snapshot().Phase == HsPhase.Playing; i++)
                {
                    foreach (var t in r.Tokens) { var h = r.Game.Hand(t)!; if (h.ToPlay) r.Game.Play(t, h.Legal[0]); }
                    r.Step(3000);
                }
                var s = r.Game.Snapshot();
                Check.Equal(HsPhase.MoonChoice, s.Phase, "the shooter is asked");
                Check.Equal(r.Game.GetSeat(r.Tokens[0]).PlayerId, s.MoonShooter, "seat 0 shot the moon");
                Check.Fails(r.Game.ChooseMoon(r.Tokens[1], true), "only the shooter chooses");
                Check.Ok(r.Game.ChooseMoon(r.Tokens[0], add));
                var after = r.Game.Snapshot().Seats.Select(x => x.Score).ToArray();
                Check.Equal(add ? before[0] : before[0] - 26, after[0], add ? "the shooter's own score stays" : "26 off the shooter");
                for (var i = 1; i < 4; i++) Check.Equal(add ? before[i] + 26 : before[i], after[i], add ? "26 on everyone else" : "the others keep theirs");
            }
        });

        run("hearts: bots take the moon decision for themselves", () =>
        {
            Check.True(HeartsBots.AddToOthers([60, 80, 90, 85], 0), "adding 26 ends the game with the shooter ahead");
            Check.True(!HeartsBots.AddToOthers([10, 20, 30, 15], 0), "otherwise take 26 off");
        });

        run("hearts: games against computer players finish at every level, with every card accounted for", () =>
        {
            foreach (var level in new[] { HsBotSetting.Easy, HsBotSetting.Medium, HsBotSetting.Random })
                for (var seed = 1; seed <= (level == HsBotSetting.Medium ? 8 : 5); seed++)
                {
                    var r = new Rig(1, seed: seed, level: level);
                    r.Game.Start(r.Tokens[0]);
                    for (var i = 0; i < 20000 && r.Game.Snapshot().Phase != HsPhase.GameOver; i++)
                    {
                        var s = r.Game.Snapshot();
                        if (s.Phase == HsPhase.HandOver) r.Game.Continue(r.Tokens[0]);
                        var h = r.Game.Hand(r.Tokens[0])!;
                        if (h.ToPass) r.Game.PassCards(r.Tokens[0], h.Cards.Take(3).ToList());
                        else if (h.ToPlay) r.Game.Play(r.Tokens[0], h.Legal[0]);
                        else if (h.ToChooseMoon) r.Game.ChooseMoon(r.Tokens[0], false);
                        else r.Step(1500);
                        var bad = r.Game.Audit();
                        if (bad.Count > 0) throw new Exception($"{level} game {seed}: {string.Join("; ", bad)}");
                    }
                    var end = r.Game.Snapshot();
                    Check.Equal(HsPhase.GameOver, end.Phase, $"{level} game {seed} finished");
                    Check.True(end.Seats.Max(x => x.Score) >= 100, "someone reached 100");
                    var low = end.Seats.Min(x => x.Score);
                    Check.True(end.Winners.Count >= 1 && end.Winners.All(w => end.Seat(w)!.Score == low), "the winners have the lowest score");
                    Check.True(end.History.All(h => h.Taken.Sum() == 26), "every hand deals out 26 points");
                }
        });

        run("hearts: the hard bot plays legal cards and finishes a game", () =>
        {
            HeartsBots.HardBudgetMs = 8; HeartsBots.HardMaxSamples = 6;
            var r = new Rig(1, seed: 3, level: HsBotSetting.Hard);
            r.Game.Start(r.Tokens[0]);
            for (var i = 0; i < 20000 && r.Game.Snapshot().Phase != HsPhase.GameOver; i++)
            {
                if (r.Game.Snapshot().Phase == HsPhase.HandOver) r.Game.Continue(r.Tokens[0]);
                var h = r.Game.Hand(r.Tokens[0])!;
                if (h.ToPass) r.Game.PassCards(r.Tokens[0], h.Cards.Take(3).ToList());
                else if (h.ToPlay) r.Game.Play(r.Tokens[0], h.Legal[0]);
                else if (h.ToChooseMoon) r.Game.ChooseMoon(r.Tokens[0], false);
                else r.Step(1500);
            }
            Check.Equal(HsPhase.GameOver, r.Game.Snapshot().Phase, "finished");
        });

        run("hearts: bots lose the lead when they can, and spend high cards only on tricks that are safe to take", () =>
        {
            // a hand in progress: one club trick already played (seat 0 won it) with a heart thrown on it, so hearts are broken and seat 0 leads
            HRound Mid(params int[][] hands)
            {
                var r = new HRound();
                for (var i = 0; i < 4; i++) r.Hands[i].AddRange(hands[i]);
                var pre = new[] { C(3, 13), C(1, 3), C(3, 5), C(3, 6) };
                for (var i = 0; i < 4; i++) r.Hands[i].Add(pre[i]);
                r.ToPlay = 0;
                r.Play(0, pre[0]); r.Play(1, pre[1]); r.Play(2, pre[2]); r.Play(3, pre[3]);
                return r;
            }

            // leading: a low heart that someone else will beat is a better lead than a king that takes the trick
            var lead = Mid([C(2, 13), C(1, 4), C(3, 11)], [C(2, 3)], [C(2, 4)], [C(2, 5)]);
            Check.Equal(C(1, 4), HeartsBots.MediumPlay(lead, 0, lead.Legal(0)), "lead the 4 of hearts, not the king of diamonds");

            // the first trick: nobody can put points on it, so spend the biggest club
            var first = new HRound();
            first.Hands[0].AddRange([C(3, 2)]); first.Hands[1].AddRange([C(3, 5), C(2, 7)]); first.Hands[2].AddRange([C(3, 14), C(3, 7), C(3, 9), C(0, 3)]); first.Hands[3].AddRange([C(3, 4)]);
            first.ToPlay = 0; first.Play(0, C(3, 2)); first.Play(1, C(3, 5));
            Check.Equal(C(3, 14), HeartsBots.MediumPlay(first, 2, first.Legal(2)), "play the ace of clubs on trick one");

            // the first time a suit is led, with others still to play who hold it: take it with the big card
            var early = Mid([C(2, 5), C(3, 12)], [C(2, 6), C(2, 9)], [C(2, 14), C(2, 13), C(2, 7), C(1, 4)], [C(2, 8), C(3, 3)]);
            early.Play(0, C(2, 5)); early.Play(1, C(2, 6));
            Check.Equal(C(2, 14), HeartsBots.MediumPlay(early, 2, early.Legal(2)), "first diamonds: play the big card");

            // but not when the player after us is out of the suit and could drop a heart on it
            var risky = Mid([C(2, 5), C(3, 12)], [C(2, 6), C(2, 9)], [C(2, 14), C(2, 13), C(2, 7), C(1, 4)], [C(2, 8), C(3, 3)]);
            risky.Play(0, C(2, 5)); risky.Play(1, C(2, 6)); risky.Void[3, 2] = true;
            var pick = HeartsBots.MediumPlay(risky, 2, risky.Legal(2));
            Check.True(pick == C(2, 7) || pick == C(2, 13) && false, "with a void behind us, lose the trick");
        });

        run("hearts: bots lead small spades until the queen is out, pass to make a void, shoot the moon with a monster hand and defend against it", () =>
        {
            // a small spade is the lead while the queen is still out there
            var r = new HRound();
            r.Hands[0].AddRange([C(0, 3), C(0, 6), C(0, 9), C(2, 4), C(3, 12), C(1, 2)]);
            r.ToPlay = 0;
            Check.Equal(C(0, 3), HeartsBots.MediumPlay(r, 0, r.Legal(0)), "lead the 3 of spades, even holding a king of spades");
            r.Hands[0].Add(C(0, 13));
            Check.Equal(C(0, 3), HeartsBots.MediumPlay(r, 0, r.Legal(0)), "and still with the king in hand");
            r.Hands[0].RemoveAll(c => c == C(0, 9) || c == C(0, 13)); r.Hands[0].Add(C(0, 14));
            Check.True(HeartsBots.MediumPlay(r, 0, r.Legal(0)) != C(0, 3), "but not with the ace of spades and only two small spades to duck with");

            // short suits on the pass: the two diamonds go, and the third card is the worst of the rest
            var pass = HeartsBots.ChoosePass(HsLevel.Medium, [C(2, 4), C(2, 9), C(3, 3), C(3, 6), C(3, 11), C(3, 12), C(1, 5), C(1, 7), C(1, 9), C(0, 2), C(0, 5), C(0, 6), C(0, 10)], new Random(1));
            Check.True(pass.Contains(C(2, 4)) && pass.Contains(C(2, 9)), "both diamonds are passed, leaving a void");

            // a monster: the queen and the top eight hearts, with the ace and king of spades
            int Shots(bool monster, int deals)
            {
                var rng = new Random(11);
                var shots = 0;
                for (var d = 0; d < deals; d++)
                {
                    var round = new HRound();
                    var mine = new List<int> { C(0, 12), C(0, 14), C(0, 13), C(1, 14), C(1, 13), C(1, 12), C(1, 11), C(1, 10), C(1, 9), C(1, 8), C(3, 14), C(2, 14), C(2, 13) };
                    round.Hands[0].AddRange(mine);
                    var rest = Enumerable.Range(0, 52).Except(mine).OrderBy(_ => rng.Next()).ToList();
                    for (var i = 1; i < 4; i++) round.Hands[i].AddRange(rest.Skip((i - 1) * 13).Take(13));
                    round.ToPlay = round.Hands.ToList().FindIndex(x => x.Contains(HsCard.TwoOfClubs));
                    while (!round.Over)
                    {
                        var s = round.ToPlay;
                        var view = round.Clone();
                        for (var i = 0; i < 4; i++) if (i != s) { var k = view.Hands[i].Count; view.Hands[i].Clear(); for (var j = 0; j < k; j++) view.Hands[i].Add(-1); }
                        round.Play(s, HeartsBots.Play(HsLevel.Medium, view, s, rng));
                    }
                    if (round.Shooter() == 0) shots++;
                }
                return shots;
            }
            {
                var rng = new Random(77); var shots = 0; const int Deals = 3000;
                for (var d = 0; d < Deals; d++)
                {
                    var round = new HRound();
                    var deck = Enumerable.Range(0, 52).OrderBy(_ => rng.Next()).ToList();
                    for (var i = 0; i < 4; i++) round.Hands[i].AddRange(deck.Skip(i * 13).Take(13));
                    round.ToPlay = round.Hands.ToList().FindIndex(x => x.Contains(HsCard.TwoOfClubs));
                    while (!round.Over)
                    {
                        var s = round.ToPlay;
                        var view = round.Clone();
                        for (var i = 0; i < 4; i++) if (i != s) { var k = view.Hands[i].Count; view.Hands[i].Clear(); for (var j = 0; j < k; j++) view.Hands[i].Add(-1); }
                        round.Play(s, HeartsBots.Play(HsLevel.Medium, view, s, rng));
                    }
                    if (round.Shooter() >= 0) shots++;
                }
                Console.WriteLine($"          medium bots shot the moon in {shots} of {Deals} random hands");
                Check.True(shots <= Deals / 20, "the moon is rare");
            }
            var monsterShots = Shots(true, 60);
            Console.WriteLine($"          a monster hand shot the moon in {monsterShots} of 60 deals");
            Check.True(monsterShots >= 48, "a hand of seven top hearts, the queen, the ace and king of spades and two more aces shoots the moon most of the time");

            // defending: the shooter has taken 16 points and is winning this trick with the ace of diamonds; a bot with no diamonds must not hand over the queen
            var d2 = new HRound();
            d2.Hands[2].AddRange([C(0, 12), C(3, 3), C(1, 5)]);
            d2.Hands[1].AddRange([C(2, 14)]);
            d2.ToPlay = 1; d2.Taken[1] = 16;
            d2.Play(1, C(2, 14));
            Check.Equal(C(3, 3), HeartsBots.MediumPlay(d2, 2, d2.Legal(2)), "don't help a shooter with the queen");
        });

        run("hearts: a medium bot beats an easy bot, and a hard bot beats a medium bot (points taken per hand; fewer is better)", () =>
        {
            double Compare(HsLevel good, HsLevel bad, int hands, int seed)
            {
                var rng = new Random(seed);
                double g = 0, b = 0;
                for (var n = 0; n < hands; n++)
                {
                    var r = new HRound();
                    var deck = Enumerable.Range(0, 52).OrderBy(_ => rng.Next()).ToList();
                    for (var i = 0; i < 4; i++) r.Hands[i].AddRange(deck.Skip(i * 13).Take(13));
                    r.ToPlay = r.Hands.ToList().FindIndex(x => x.Contains(HsCard.TwoOfClubs));
                    var level = new[] { good, bad, good, bad };
                    while (!r.Over)
                    {
                        var s = r.ToPlay;
                        var view = r.Clone();
                        for (var i = 0; i < 4; i++) if (i != s) { var k = view.Hands[i].Count; view.Hands[i].Clear(); for (var j = 0; j < k; j++) view.Hands[i].Add(-1); }
                        r.Play(s, HeartsBots.Play(level[s], view, s, rng));
                    }
                    var shooter = r.Shooter();
                    var pts = r.Taken.Select((t, i) => shooter < 0 ? t : (i == shooter ? -26 : 0)).ToArray();
                    g += pts[0] + pts[2]; b += pts[1] + pts[3];
                }
                return (g - b) / (2.0 * hands);
            }
            var easyVsMedium = Compare(HsLevel.Medium, HsLevel.Easy, 600, 5);
            Console.WriteLine($"          medium minus easy: {easyVsMedium:0.0} points per hand each");
            Check.True(easyVsMedium < -1.5, "medium takes clearly fewer points than easy");
            HeartsBots.HardBudgetMs = 12; HeartsBots.HardMaxSamples = 10;
            var hardVsMedium = Compare(HsLevel.Hard, HsLevel.Medium, 120, 9);
            Console.WriteLine($"          hard minus medium: {hardVsMedium:0.0} points per hand each");
            Check.True(hardVsMedium < 0, "hard takes fewer points than medium");
        });
    }
}
