using BuzzerGames.Core.Yahtzee;

static class YahtzeeChecks
{
    static int S(YzCategory c, params int[] dice) => YzRules.Score(c, dice);

    sealed class Table
    {
        public readonly Queue<int> Next = new();
        public readonly YahtzeeGame Game;
        public readonly List<Guid> Tokens = [];
        public Table(int players, int seed = 1, YzMode mode = YzMode.Single)
        {
            Game = new YahtzeeGame("TEST", new Random(seed), () => Next.Count > 0 ? Next.Dequeue() : 1, mode);
            for (var i = 0; i < players; i++) Tokens.Add(Game.JoinPlayer($"P{i}").Token);
        }
        public void Throw(Guid token, params int[] dice) { foreach (var d in dice) Next.Enqueue(d); Check.Ok(Game.Roll(token)); }
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Yahtzee: scoring");

        run("Yahtzee: the upper boxes add up only the dice that match", () =>
        {
            Check.Equal(3, S(YzCategory.Aces, 1, 1, 1, 4, 5), "three aces");
            Check.Equal(8, S(YzCategory.Fours, 4, 4, 1, 2, 3), "two fours");
            Check.Equal(0, S(YzCategory.Sixes, 1, 2, 3, 4, 5), "no sixes");
            Check.Equal(30, S(YzCategory.Sixes, 6, 6, 6, 6, 6), "five sixes");
        });

        run("Yahtzee: three and four of a kind add every die, and score nothing if the kind isn't there", () =>
        {
            Check.Equal(16, S(YzCategory.ThreeOfAKind, 3, 3, 3, 4, 3), "four threes count as three of a kind");
            Check.Equal(0, S(YzCategory.ThreeOfAKind, 1, 1, 2, 2, 3), "no three");
            Check.Equal(19, S(YzCategory.FourOfAKind, 4, 4, 4, 4, 3), "four of a kind");
            Check.Equal(0, S(YzCategory.FourOfAKind, 4, 4, 4, 3, 3), "only three");
            Check.Equal(25, S(YzCategory.FourOfAKind, 5, 5, 5, 5, 5), "five of a kind is four of a kind too");
        });

        run("Yahtzee: full house is exactly three and two (25), straights are runs of four (30) and five (40)", () =>
        {
            Check.Equal(25, S(YzCategory.FullHouse, 2, 2, 3, 3, 3), "full house");
            Check.Equal(0, S(YzCategory.FullHouse, 2, 2, 2, 2, 3), "four and one isn't");
            Check.Equal(0, S(YzCategory.FullHouse, 5, 5, 5, 5, 5), "five of a kind isn't, without the Joker");
            Check.Equal(30, S(YzCategory.SmallStraight, 1, 2, 3, 4, 6), "1-4");
            Check.Equal(30, S(YzCategory.SmallStraight, 3, 4, 5, 6, 6), "3-6 with a pair");
            Check.Equal(30, S(YzCategory.SmallStraight, 2, 3, 4, 5, 1), "a large straight is also a small one");
            Check.Equal(0, S(YzCategory.SmallStraight, 1, 2, 3, 5, 6), "a gap");
            Check.Equal(40, S(YzCategory.LargeStraight, 2, 3, 4, 5, 6), "2-6");
            Check.Equal(40, S(YzCategory.LargeStraight, 1, 2, 3, 4, 5), "1-5");
            Check.Equal(0, S(YzCategory.LargeStraight, 1, 2, 3, 4, 6), "not five in a row");
        });

        run("Yahtzee: a Yahtzee is 50, and chance adds all five", () =>
        {
            Check.Equal(50, S(YzCategory.Yahtzee, 2, 2, 2, 2, 2), "yahtzee");
            Check.Equal(0, S(YzCategory.Yahtzee, 2, 2, 2, 2, 3), "four isn't");
            Check.Equal(17, S(YzCategory.Chance, 1, 3, 4, 4, 5), "chance");
        });

        run("Yahtzee: the upper bonus is 35 at 63 or more, and not before", () =>
        {
            var card = new int?[13];
            for (var i = 0; i < 6; i++) card[i] = 3 * (i + 1);            // three of each: 63 exactly
            Check.Equal(63, YzRules.UpperSubtotal(card), "63");
            Check.Equal(35, YzRules.BonusFor(card), "bonus at 63");
            card[5] = 12;
            Check.Equal(0, YzRules.BonusFor(card), "bonus is gone at 57");
        });

        Console.WriteLine("Yahtzee: the Joker rule");

        run("Yahtzee: a second Yahtzee has to go in the matching upper box first, then any open lower box, then an upper box", () =>
        {
            var card = new int?[13];
            card[(int)YzCategory.Yahtzee] = 50;
            var fives = new[] { 5, 5, 5, 5, 5 };
            Check.Equal("Fives", string.Join(",", YzRules.Legal(card, fives).Select(YzRules.Name)), "matching upper box open");
            card[(int)YzCategory.Fives] = 10;
            var lower = YzRules.Legal(card, fives);
            Check.True(lower.All(c => !YzRules.IsUpper(c)) && lower.Contains(YzCategory.FullHouse), "only lower boxes, including full house");
            Check.Equal(25, YzRules.Potential(card, fives, YzCategory.FullHouse), "the Joker scores a full house 25");
            Check.Equal(40, YzRules.Potential(card, fives, YzCategory.LargeStraight), "and a large straight 40");
            for (var i = 6; i < 13; i++) card[i] = 0;
            var upper = YzRules.Legal(card, fives);
            Check.True(upper.All(YzRules.IsUpper) && upper.Count == 5, "every lower box full: an open upper box, scoring 0 or whatever fits");
        });

        run("Yahtzee: with a zero in the Yahtzee box the Joker rule still applies, but a second Yahtzee pays no bonus", () =>
        {
            var card = new int?[13];
            card[(int)YzCategory.Yahtzee] = 0;
            Check.Equal("Fours", string.Join(",", YzRules.Legal(card, [4, 4, 4, 4, 4]).Select(YzRules.Name)), "the matching box first");
            var t = new Table(1);
            t.Game.Start(t.Tokens[0]);
            t.Throw(t.Tokens[0], 1, 2, 3, 4, 6);
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Yahtzee));
            t.Throw(t.Tokens[0], 4, 4, 4, 4, 4);
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Fours));
            Check.Equal(0, t.Game.Snapshot().Players[0].YahtzeeBonuses, "no bonus over a zero");
        });

        Console.WriteLine("Yahtzee: a game");

        run("Yahtzee: the lobby takes up to six names; nobody joins after the start", () =>
        {
            var t = new Table(0);
            Check.Fails(t.Game.JoinPlayer(" "), "a blank name");
            for (var i = 0; i < 6; i++) Check.Ok(t.Game.JoinPlayer($"N{i}"));
            Check.Fails(t.Game.JoinPlayer("N7"), "a seventh player");
            Check.Fails(t.Game.Start(Guid.NewGuid()), "a stranger starting");
            var t2 = new Table(2);
            Check.Fails(t2.Game.JoinPlayer("p0"), "a duplicate name");
            Check.Ok(t2.Game.Start(t2.Tokens[0]));
            Check.Fails(t2.Game.JoinPlayer("Late"), "after the start");
        });

        run("Yahtzee: three rolls a turn, only on your turn, and held dice keep their numbers", () =>
        {
            var t = new Table(2);
            t.Game.Start(t.Tokens[0]);
            Check.Fails(t.Game.Roll(t.Tokens[1]), "not your turn");
            Check.Fails(t.Game.SetHold(t.Tokens[0], 0, true), "can't hold before rolling");
            t.Throw(t.Tokens[0], 1, 2, 3, 4, 5);
            Check.Equal("1,2,3,4,5", string.Join(",", t.Game.Snapshot().Dice), "first roll");
            Check.Ok(t.Game.SetHold(t.Tokens[0], 0, true));
            Check.Ok(t.Game.SetHold(t.Tokens[0], 4, true));
            t.Throw(t.Tokens[0], 6, 6, 6);
            var s = t.Game.Snapshot();
            Check.Equal("1,6,6,6,5", string.Join(",", s.Dice), "held dice kept, others rerolled");
            Check.Equal("False,True,True,True,False", string.Join(",", s.Rolled), "which dice just rolled");
            t.Throw(t.Tokens[0], 2, 2, 2);
            Check.Equal(3, t.Game.Snapshot().RollsUsed, "three rolls used");
            Check.Fails(t.Game.Roll(t.Tokens[0]), "no fourth roll");
            Check.Fails(t.Game.SetHold(t.Tokens[0], 1, true), "no holding after the last roll");
        });

        run("Yahtzee: a turn ends when a box is chosen, and the next player's dice start fresh", () =>
        {
            var t = new Table(2);
            t.Game.Start(t.Tokens[0]);
            Check.Fails(t.Game.ScoreIn(t.Tokens[0], YzCategory.Chance), "scoring before rolling");
            t.Throw(t.Tokens[0], 6, 6, 6, 2, 1);
            Check.Fails(t.Game.ScoreIn(t.Tokens[1], YzCategory.Chance), "someone else scoring");
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Sixes));
            var s = t.Game.Snapshot();
            Check.Equal(18, s.Players[0].Card[(int)YzCategory.Sixes] ?? -1, "three sixes");
            Check.Equal(t.Game.GetSeat(t.Tokens[1]).PlayerId, s.Current, "next player");
            Check.Equal(0, s.RollsUsed, "fresh turn");
            Check.True(s.Dice.All(d => d == 0), "the dice are back in the cup");
            Check.Equal(1, s.Round, "still round one");
            t.Throw(t.Tokens[1], 1, 1, 1, 1, 1);
            Check.Ok(t.Game.ScoreIn(t.Tokens[1], YzCategory.Yahtzee));
            Check.Equal(2, t.Game.Snapshot().Round, "round two after both have played");
            Check.Fails(t.Game.ScoreIn(t.Tokens[0], YzCategory.Sixes), "a filled box");
        });

        run("Yahtzee: extra Yahtzees pay 100 only once the Yahtzee box holds 50, and the Joker rule is enforced", () =>
        {
            var t = new Table(1);
            t.Game.Start(t.Tokens[0]);
            t.Throw(t.Tokens[0], 4, 4, 4, 4, 4);
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Yahtzee));
            t.Throw(t.Tokens[0], 6, 6, 6, 6, 6);
            Check.Fails(t.Game.ScoreIn(t.Tokens[0], YzCategory.Chance), "must use the sixes first");
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Sixes));
            var s = t.Game.Snapshot().Players[0];
            Check.Equal(1, s.YahtzeeBonuses, "a bonus");
            Check.Equal(30 + 50 + 100, s.Total, "sixes 30 + yahtzee 50 + bonus 100");
            t.Throw(t.Tokens[0], 6, 6, 6, 6, 6);
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.FullHouse));
            var s2 = t.Game.Snapshot().Players[0];
            Check.Equal(25, s2.Card[(int)YzCategory.FullHouse] ?? -1, "joker full house is 25");
            Check.Equal(2, s2.YahtzeeBonuses, "another bonus");
        });

        run("Yahtzee: a full game ends after thirteen rounds with a winner, and Play Again starts fresh", () =>
        {
            var t = new Table(3, 7);
            t.Game.Start(t.Tokens[0]);
            var rng = new Random(2);
            for (var turn = 0; turn < 13 * 3; turn++)
            {
                var s = t.Game.Snapshot();
                var token = t.Tokens.First(x => t.Game.GetSeat(x).PlayerId == s.Current);
                Check.Ok(t.Game.Roll(token));
                if (rng.Next(2) == 0) { t.Game.SetHold(token, 0, true); t.Game.Roll(token); }
                var h = t.Game.Hand(token)!;
                Check.True(h.CanScore && h.Legal.Count > 0, "something to score");
                Check.Ok(t.Game.ScoreIn(token, h.Legal[rng.Next(h.Legal.Count)]));
            }
            var end = t.Game.Snapshot();
            Check.Equal(YzPhase.GameOver, end.Phase, "game over");
            Check.True(end.Players.All(p => p.Card.All(c => c is not null)), "every box filled");
            Check.True(end.Winners.Count >= 1, "a winner");
            var top = end.Players.Max(p => p.Total);
            Check.True(end.Winners.All(w => end.Player(w)!.Total == top), "winners hold the top score");
            Check.Fails(t.Game.Roll(t.Tokens[0]), "no rolling after the end");
            Check.Fails(t.Game.PlayAgain(Guid.NewGuid()), "a stranger");
            Check.Ok(t.Game.PlayAgain(t.Tokens[0]));
            var again = t.Game.Snapshot();
            Check.Equal(1, again.Round, "round one again");
            Check.True(again.Players.All(p => p.Total == 0), "cards cleared");
        });

        run("Yahtzee: the hand view says what a turn allows and what each box would score", () =>
        {
            var t = new Table(2);
            t.Game.Start(t.Tokens[0]);
            var before = t.Game.Hand(t.Tokens[0])!;
            Check.True(before.MyTurn && before.CanRoll && !before.CanScore && !before.CanHold, "before rolling: only roll");
            Check.True(!t.Game.Hand(t.Tokens[1])!.MyTurn, "the other player is waiting");
            t.Throw(t.Tokens[0], 2, 3, 4, 5, 6);
            var h = t.Game.Hand(t.Tokens[0])!;
            Check.True(h.CanRoll && h.CanHold && h.CanScore, "after the first roll: roll, hold or score");
            Check.Equal(2, h.RollsLeft, "two rolls left");
            Check.Equal(40, h.Potential[(int)YzCategory.LargeStraight], "a large straight shows 40");
            Check.Equal(20, h.Potential[(int)YzCategory.Chance], "chance shows 20");
        });

        Console.WriteLine("Triple Yahtzee");

        run("Triple Yahtzee: the lobby can switch between single and triple, and the choice shows in the snapshot", () =>
        {
            var t = new Table(2);
            Check.Equal(YzMode.Single, t.Game.Snapshot().Mode, "single by default");
            Check.Ok(t.Game.SetMode(t.Tokens[0], YzMode.Triple));
            Check.Equal(YzMode.Triple, t.Game.Snapshot().Mode, "now triple");
            Check.Equal(39, t.Game.Snapshot().Rounds, "39 rounds");
            Check.Fails(t.Game.SetMode(Guid.NewGuid(), YzMode.Single), "a stranger can't choose");
            t.Game.Start(t.Tokens[0]);
            Check.Fails(t.Game.SetMode(t.Tokens[0], YzMode.Single), "no changing once started");
            Check.Equal(3, t.Game.Snapshot().Players[0].Columns.Count, "three columns on each card");
            Check.Equal(3, t.Game.Hand(t.Tokens[0])!.LegalByColumn.Count, "and three sets of legal boxes");
        });

        run("Triple Yahtzee: white scores once, blue twice, red three times, and each column has its own boxes", () =>
        {
            var t = new Table(1, mode: YzMode.Triple);
            t.Game.Start(t.Tokens[0]);
            t.Throw(t.Tokens[0], 6, 6, 6, 2, 3);
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Sixes, 0));
            t.Throw(t.Tokens[0], 6, 6, 6, 2, 3);
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Sixes, 1));
            t.Throw(t.Tokens[0], 6, 6, 6, 2, 3);
            Check.Fails(t.Game.ScoreIn(t.Tokens[0], YzCategory.Sixes, 1), "blue sixes is taken");
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Sixes, 2));
            var p = t.Game.Snapshot().Players[0];
            Check.Equal(18, p.Columns[0].Card[5], "18 in the white column");
            Check.Equal(18 * 1 + 18 * 2 + 18 * 3, p.Total, "total = 18 x 1 + 18 x 2 + 18 x 3");
            Check.Equal(4, t.Game.Snapshot().Round, "three turns by the only player puts us on round 4");
        });

        run("Triple Yahtzee: the column must exist, and single Yahtzee only has column 0", () =>
        {
            var t = new Table(1, mode: YzMode.Triple);
            t.Game.Start(t.Tokens[0]);
            t.Throw(t.Tokens[0], 1, 2, 3, 4, 5);
            Check.Fails(t.Game.ScoreIn(t.Tokens[0], YzCategory.Chance, 3), "no fourth column");
            Check.Fails(t.Game.ScoreIn(t.Tokens[0], YzCategory.Chance, -1), "no negative column");
            var s = new Table(1);
            s.Game.Start(s.Tokens[0]);
            s.Throw(s.Tokens[0], 1, 2, 3, 4, 5);
            Check.Fails(s.Game.ScoreIn(s.Tokens[0], YzCategory.Chance, 1), "single has no blue column");
            Check.Ok(s.Game.ScoreIn(s.Tokens[0], YzCategory.Chance));
        });

        run("Triple Yahtzee: the bonus and the Joker are worked out per column", () =>
        {
            var t = new Table(1, mode: YzMode.Triple);
            t.Game.Start(t.Tokens[0]);
            t.Throw(t.Tokens[0], 4, 4, 4, 4, 4);
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Yahtzee, 0));
            t.Throw(t.Tokens[0], 4, 4, 4, 4, 4);
            var hand = t.Game.Hand(t.Tokens[0])!;
            Check.True(hand.IsJoker, "a second Yahtzee is a Joker for the white column");
            Check.Equal(1, hand.LegalByColumn[0].Count, "white: only Fours is allowed");
            Check.True(hand.LegalByColumn[1].Contains(YzCategory.Yahtzee), "blue: the Yahtzee box is still open, so it can go there");
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Yahtzee, 1));
            var p = t.Game.Snapshot().Players[0];
            Check.Equal(0, p.Columns[1].YahtzeeBonuses, "no bonus in blue: its Yahtzee box was empty");
            Check.Equal(50 + 50 * 2, p.Total, "50 white + 50 blue x 2");
            t.Throw(t.Tokens[0], 4, 4, 4, 4, 4);
            Check.Ok(t.Game.ScoreIn(t.Tokens[0], YzCategory.Fours, 0));
            p = t.Game.Snapshot().Players[0];
            Check.Equal(1, p.Columns[0].YahtzeeBonuses, "the extra Yahtzee earns its 100 in white");
        });

        run("Triple Yahtzee: a whole 39-turn game ends and the biggest total wins", () =>
        {
            var t = new Table(2, mode: YzMode.Triple);
            t.Game.Start(t.Tokens[0]);
            for (var turn = 0; turn < 78; turn++)
            {
                var snap = t.Game.Snapshot();
                var token = t.Tokens[snap.Players.ToList().FindIndex(x => x.Id == snap.Current)];
                t.Throw(token, 3, 3, 4, 5, 6);
                var hand = t.Game.Hand(token)!;
                var done = false;
                for (var col = 0; col < 3 && !done; col++)
                    foreach (var cat in hand.LegalByColumn[col])
                        if (t.Game.ScoreIn(token, cat, col).Ok) { done = true; break; }
                Check.True(done, "a legal box always exists");
            }
            Check.Equal(YzPhase.GameOver, t.Game.Snapshot().Phase, "game over after 78 turns");
            Check.True(t.Game.Snapshot().Winners.Count >= 1, "there are winners");
        });
    }
}
