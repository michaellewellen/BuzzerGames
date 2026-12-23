using BuzzerGames.Core.CardSharks;
using BuzzerGames.Core.Catch21;

/// <summary>Catch 21 rules, played with stacked decks so every card is known.</summary>
static class Catch21Checks
{
    private sealed class Source : ICatch21QuestionSource
    {
        private int _n;
        public C21Question Next(Random rng) { _n++; return new($"Question {_n}?", $"Right{_n}", [$"WrongA{_n}", $"WrongB{_n}"]); }
    }

    private static Card C(int rank, char suit = 'S') => new(rank, suit);

    public sealed class Table
    {
        public readonly Queue<List<Card>> Decks = new();
        public readonly Catch21Game Game;
        public readonly Guid Emcee;
        public readonly Guid[] T = new Guid[3];
        public C21Snapshot S => Game.Snapshot();
        public Guid Id(int i) => S.Players[i].Id;

        /// <summary>Each deck lists its cards in the order they come off the top.</summary>
        public Table(params Card[][] decks)
        {
            foreach (var d in decks) Decks.Enqueue(Enumerable.Reverse(d).ToList());
            Game = new Catch21Game("TEST", new Source(), new Random(3), () => Decks.Count > 0 ? Decks.Dequeue() : Card.FullDeck());
            Emcee = Game.JoinEmcee("Host").Token;
            var names = new[] { "Ann", "Bob", "Cy" };
            for (var i = 0; i < 3; i++) T[i] = Game.JoinPlayer(names[i]).Token;
            Check.Ok(Game.Start());
        }

        public void BuzzIn(int p)
        {
            if (!S.BuzzersOpen) Check.Ok(Game.OpenBuzzers(Emcee));
            Check.Ok(Game.Buzz(T[p]));
        }

        public void Right(int p) { BuzzIn(p); Check.Ok(Game.Answer(T[p], S.CorrectIndex)); }

        public void Miss(int p)
        {
            BuzzIn(p);
            var s = S;
            Check.Ok(Game.Answer(T[p], Enumerable.Range(0, 3).First(i => i != s.CorrectIndex && !s.CrossedOff.Contains(i))));
        }

        public void Keep(int p) { Right(p); Check.Ok(Game.TurnCard(T[p])); Check.Ok(Game.Keep(T[p])); }
    }

    public static void All(Action<string, Action> run)
    {
        Console.WriteLine("Catch 21");

        run("Catch 21: aces count 11 or 1, faces count 10", () =>
        {
            Check.Equal(21, Blackjack.Total([C(14), C(13)]), "ace and king");
            Check.Equal(12, Blackjack.Total([C(14), C(14)]), "two aces");
            Check.Equal(17, Blackjack.Total([C(14), C(9), C(7)]), "ace drops to 1");
        });

        run("Catch 21: buzzers stay shut until the question is read; a miss locks out and crosses off", () =>
        {
            var t = new Table([C(10), C(9), C(8)]);
            Check.Fails(t.Game.Buzz(t.T[0]), "buzzing early");
            t.Miss(0);
            Check.Equal(C21Phase.Question, t.S.Phase, "back to the question");
            Check.Equal(1, t.S.CrossedOff.Count, "crossed off");
            Check.Fails(t.Game.Buzz(t.T[0]), "buzzing twice");
            t.Miss(1);
            Check.Equal(C21Phase.Question, t.S.Phase, "the third player still gets a go");
            Check.Ok(t.Game.NoAnswer(t.Emcee));
            Check.Equal(C21Phase.NobodyGotIt, t.S.Phase, "the emcee moves on");
            Check.Ok(t.Game.Continue(t.Emcee));
            Check.True(t.S.CrossedOff.Count == 0 && !t.S.BuzzersOpen, "fresh question");
        });

        run("Catch 21: freeze, a frozen hand can't be given cards, and the next freeze has to be higher", () =>
        {
            var t = new Table([C(10), C(9), C(8), /* Bob */ C(9), /* Cy */ C(5)]);
            t.Right(0); Check.Ok(t.Game.Freeze(t.T[0]));
            t.Keep(1);
            Check.True(t.S.CanFreeze, "18 beats 10");
            Check.Ok(t.Game.StayIn(t.T[1]));
            t.Right(2); Check.Ok(t.Game.TurnCard(t.T[2]));
            Check.Equal(1, t.S.GiveTargets.Count, "only Bob can be given it");
            Check.Fails(t.Game.Give(t.T[2], t.Id(0)), "giving to a frozen player");
            Check.Fails(t.Game.Keep(t.T[1]), "someone else's choice");
            Check.Ok(t.Game.Keep(t.T[2]));
            Check.True(t.S.CanFreeze, "Cy's 13 beats 10");
        });

        run("Catch 21: giving a card can bust them, and the last player draws until they beat the freeze", () =>
        {
            var t = new Table([C(10), C(13), C(2), C(12), C(3), C(5), C(9)]);
            // Ann 10, Bob K, Cy 2. Bob keeps a Q (20) and freezes.
            t.Right(1); Check.Ok(t.Game.TurnCard(t.T[1])); Check.Ok(t.Game.Keep(t.T[1])); Check.Ok(t.Game.Freeze(t.T[1]));
            // Ann turns a 3 and gives it to Cy (5), then turns a 5 and keeps it (15), which can't beat 20.
            t.Right(0); Check.Ok(t.Game.TurnCard(t.T[0])); Check.Ok(t.Game.Give(t.T[0], t.Id(2)));
            t.Right(0); Check.Ok(t.Game.TurnCard(t.T[0])); Check.Ok(t.Game.Keep(t.T[0]));
            Check.True(!t.S.CanFreeze, "15 can't freeze under 20");
            Check.Fails(t.Game.Freeze(t.T[0]), "freezing too low");
            Check.Ok(t.Game.StayIn(t.T[0]));
            // Cy (5) turns a 9 and gives it to Ann: 24, bust. Cy is the last one and has to beat 20.
            t.Right(2); Check.Ok(t.Game.TurnCard(t.T[2])); Check.Ok(t.Game.Give(t.T[2], t.Id(0)));
            Check.True(t.S.Players[0].IsBusted, "Ann busts");
            Check.Equal(C21Phase.LastPlayer, t.S.Phase, "Cy chases");
        });

        run("Catch 21: 21 wins at once; two different winners meet in the final and the third sits out", () =>
        {
            var t = new Table([C(14), C(2), C(3), C(13)], [C(2), C(14), C(3), C(13)], [C(10), C(9)]);
            t.Keep(0);
            Check.Equal(C21Phase.HandOver, t.S.Phase, "Ann has 21");
            Check.Ok(t.Game.Continue(t.Emcee));
            t.Keep(1);
            Check.Ok(t.Game.Continue(t.Emcee));
            Check.Equal(3, t.S.Hand, "final hand");
            Check.True(t.S.Players[2].IsSittingOut && !t.S.Players[0].IsSittingOut, "Cy is out");
        });

        foreach (var sweep in new[] { true, false })
            run($"Catch 21: {(sweep ? "a sweep wins 4" : "a playoff winner who takes the final wins 2")} power chips", () =>
            {
                var win = new[] { C(14), C(2), C(3), C(13) };
                var t = new Table(win, win, [C(4), C(12)], [C(14), C(2), C(13)]);
                t.Keep(0); Check.Ok(t.Game.Continue(t.Emcee));
                t.Keep(0); Check.Ok(t.Game.Continue(t.Emcee));
                Check.True(t.S.IsPlayoff && t.S.Players[0].IsSittingOut, "the other two play off");
                t.Right(1);
                Check.Equal(C21Phase.PlayoffCard, t.S.Phase, "Bob sees a 4");
                Check.Ok(t.Game.PlayoffChoose(t.T[1], false));
                Check.Equal(C(12), t.S.Players[1].Cards[0], "Bob took the queen");
                Check.Ok(t.Game.Continue(t.Emcee));
                // Final: the winner holds the first card, an ace, and turns a king.
                if (sweep) t.Keep(0);
                else
                {
                    // Bob (second card, a 2) freezes; Ann keeps the king for 21 would be a sweep, so she gives it away.
                    t.Right(1); Check.Ok(t.Game.TurnCard(t.T[1])); Check.Ok(t.Game.Keep(t.T[1])); Check.Ok(t.Game.Freeze(t.T[1]));
                    while (t.S.Phase == C21Phase.LastPlayer) Check.Ok(t.Game.DrawLast(t.T[0]));
                }
                var winner = t.S.HandWinnerId;
                Check.Ok(t.Game.Continue(t.Emcee));
                Check.Equal(C21Phase.BonusReady, t.S.Phase, "bonus");
                Check.Equal(winner, t.S.ChampionId, "champion");
                var won = t.S.FindPlayer(winner)!.HandsWon;
                Check.Equal(won + 1, t.S.Chips, "one per hand plus one for the final");
                if (sweep) Check.Equal(4, t.S.Chips, "four for a sweep");
            });

        run("Catch 21 bonus: stop only before a card and not right after a chip; a 21 banks $2,500", () =>
        {
            var t = Bonus(C(14), C(5), C(6), /* draws */ C(13), C(9));
            Check.True(!t.S.CanStop, "no 21 yet");
            Check.Ok(t.Game.BonusTurn(t.T[0]));
            Check.Ok(t.Game.BonusPlace(t.T[0], 0));
            Check.True(t.S.CanStop && t.S.Winnings == 2500, "one 21");
            Check.Ok(t.Game.BonusTurn(t.T[0]));
            Check.True(!t.S.CanStop, "can't stop with a card showing");
            Check.Fails(t.Game.BonusPlace(t.T[0], 0), "adding to a 21");
            Check.Ok(t.Game.BonusDiscard(t.T[0]));
            Check.Equal(3, t.S.Chips, "a chip is gone");
            Check.Fails(t.Game.BonusStop(t.T[0]), "stopping right after a chip");
            Check.Ok(t.Game.BonusTurn(t.T[0]));
            Check.Ok(t.Game.BonusPlace(t.T[0], 1));
            Check.Ok(t.Game.BonusStop(t.T[0]));
            Check.Equal(2500, t.S.Winnings, "banked");
        });

        run("Catch 21 bonus: a bust loses it all, three 21s pay $25,000", () =>
        {
            var bust = Bonus(C(14), C(13), C(12), C(13), C(12), C(11));
            Check.Ok(bust.Game.BonusTurn(bust.T[0])); Check.Ok(bust.Game.BonusPlace(bust.T[0], 0));
            Check.Ok(bust.Game.BonusTurn(bust.T[0])); Check.Ok(bust.Game.BonusPlace(bust.T[0], 1));
            Check.Ok(bust.Game.BonusTurn(bust.T[0])); Check.Ok(bust.Game.BonusPlace(bust.T[0], 1));
            Check.True(bust.S.Phase == C21Phase.GameOver && bust.S.Winnings == 0 && bust.S.BonusBusted, "bust");

            var all = Bonus(C(14), C(14), C(14), C(13), C(12), C(11));
            for (var i = 0; i < 3; i++) { Check.Ok(all.Game.BonusTurn(all.T[0])); Check.Ok(all.Game.BonusPlace(all.T[0], i)); }
            Check.True(all.S.Phase == C21Phase.GameOver && all.S.Winnings == 25000, "three 21s");
        });

        run("Catch 21: 500 random games all finish", () =>
        {
            for (var seed = 0; seed < 500; seed++)
            {
                var rng = new Random(seed);
                var g = new Catch21Game("TEST", new Source(), rng);
                var e = g.JoinEmcee("Host").Token;
                foreach (var n in new[] { "Ann", "Bob", "Cy" }) g.JoinPlayer(n);
                Check.Ok(g.Start());
                var steps = 0;
                while (g.Snapshot().Phase != C21Phase.GameOver)
                {
                    Check.True(++steps < 3000, $"seed {seed} is stuck in {g.Snapshot().Phase}");
                    var s = g.Snapshot();
                    switch (s.Phase)
                    {
                        case C21Phase.Question:
                            g.OpenBuzzers(e);
                            var able = s.Players.Where(p => !p.IsFrozen && !p.IsBusted && !p.IsSittingOut && !p.MissedQuestion).ToList();
                            Check.Ok(g.Buzz(e, able[rng.Next(able.Count)].Id));
                            break;
                        case C21Phase.Answering: g.Answer(e, rng.Next(3)); break;
                        case C21Phase.Decide: if (!(s.CanFreeze && rng.Next(2) == 0 && g.Freeze(e).Ok)) Check.Ok(g.TurnCard(e)); break;
                        case C21Phase.CardShown:
                            if (s.GiveTargets.Count > 0 && rng.Next(3) == 0) Check.Ok(g.Give(e, s.GiveTargets[0]));
                            else Check.Ok(g.Keep(e));
                            break;
                        case C21Phase.Kept: if (!(s.CanFreeze && rng.Next(2) == 0 && g.Freeze(e).Ok)) Check.Ok(g.StayIn(e)); break;
                        case C21Phase.LastPlayer: Check.Ok(g.DrawLast(e)); break;
                        case C21Phase.PlayoffCard: Check.Ok(g.PlayoffChoose(e, rng.Next(2) == 0)); break;
                        case C21Phase.BonusReady: if (!(s.CanStop && rng.Next(3) == 0 && g.BonusStop(e).Ok)) Check.Ok(g.BonusTurn(e)); break;
                        case C21Phase.BonusCard:
                            var spots = Enumerable.Range(0, 3).Where(i => Blackjack.Total(s.BonusHands[i]) != 21).ToList();
                            if (s.Chips > 0 && rng.Next(4) == 0) Check.Ok(g.BonusDiscard(e));
                            else Check.Ok(g.BonusPlace(e, spots[rng.Next(spots.Count)]));
                            break;
                        default: Check.Ok(g.Continue(e)); break;
                    }
                }
            }
        });

        run("Catch 21 bank: built-ins are well formed; add, edit, delete, import and no repeats survive a restart", () =>
        {
            var lines = Catch21Content.BuiltInLines();
            Check.True(lines.Count >= 240, $"expected 240+ questions, found {lines.Count}");
            foreach (var l in lines)
            {
                var p = l.Split('|').Select(x => x.Trim()).ToArray();
                Check.True(p.Length == 4 && p.All(x => x.Length > 0) && p.Skip(1).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3, $"bad line: {l}");
                Check.True(p[0].Length <= Catch21Content.TextMaxLength && p.Skip(1).All(x => x.Length <= Catch21Content.AnswerMaxLength), $"too long: {l}");
            }
            Check.Equal(lines.Count, lines.Select(l => l.Split('|')[0].Trim().ToUpperInvariant()).Distinct().Count(), "no duplicate questions");

            var folder = Directory.CreateTempSubdirectory("c21").FullName;
            var bank = new Catch21Content(folder);
            var total = bank.Pool().Total;
            Check.True(bank.Add("Mine?", "Yes", "No", "Maybe") is null, "add");
            var mine = bank.Questions().Single(q => !q.BuiltIn);
            Check.True(bank.Edit(mine.Id, "Mine, edited?", "Yes", "No", "Maybe") is null, "edit");
            Check.True(bank.Edit(bank.Questions()[0].Id, "", "a", "b", "c") is not null, "a bad edit is refused");
            Check.Equal(total + 1, bank.Pool().Total, "and nothing is lost");
            Check.True(bank.Delete(bank.Questions()[0].Id) is null, "delete a built-in");
            var report = bank.Import("One? | a | b | c\nbroken line\nOne? | a | b | c");
            Check.True(report is { Added: 1, Duplicates: 1, Problems.Count: 1 }, "import report");

            var seen = new HashSet<string>();
            var rng = new Random(1);
            for (var i = 0; i < 100; i++) Check.True(seen.Add(bank.Next(rng).Text), "no repeats");
            var again = new Catch21Content(folder);
            Check.Equal(bank.Pool(), again.Pool(), "saved");
            Check.True(again.Questions().Any(q => q.Question == "Mine, edited?"), "edit saved");
        });
    }

    /// <summary>Ann sweeps to the bonus (4 chips); the bonus deck is what you pass: three starting cards, then the draws.</summary>
    public static Table Bonus(params Card[] bonus)
    {
        var win = new[] { C(14), C(2), C(3), C(13) };
        var t = new Table(win, win, [C(4), C(12)], [C(14), C(2), C(13)], bonus);
        t.Keep(0); Check.Ok(t.Game.Continue(t.Emcee));
        t.Keep(0); Check.Ok(t.Game.Continue(t.Emcee));
        t.Right(1); Check.Ok(t.Game.PlayoffChoose(t.T[1], false)); Check.Ok(t.Game.Continue(t.Emcee));
        t.Keep(0); Check.Ok(t.Game.Continue(t.Emcee));
        return t;
    }
}
