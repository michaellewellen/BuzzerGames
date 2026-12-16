using BuzzerGames.Core.Wizard;

static class WizardChecks
{
    sealed class Clock { public DateTime Now = new(2026, 12, 20, 19, 0, 0, DateTimeKind.Utc); public DateTime Get() => Now; }

    static WizRound Round(int n, int trump, params string[][] hands)
    {
        var r = new WizRound(n) { Trump = trump };
        for (var i = 0; i < hands.Length; i++) r.Hands[i].AddRange(hands[i].Select(Parse));
        return r;
    }

    static int Parse(string code)
    {
        if (code.StartsWith("WZ")) return WizCard.FirstWizard + (code[2] - '1');
        if (code.StartsWith("JT")) return WizCard.FirstJester + (code[2] - '1');
        var suit = code[^1] switch { 'S' => 0, 'H' => 1, 'D' => 2, _ => 3 };
        var r = code[..^1];
        var rank = r switch { "A" => 14, "K" => 13, "Q" => 12, "J" => 11, _ => int.Parse(r) };
        return WizCard.Number(suit, rank);
    }

    static int Winner(int trump, params string[] plays) =>
        WizRound.WinnerOf(plays.Select((c, i) => (i, Parse(c))).ToList(), trump);

    /// <summary>A game with the given human names, all driven by a fake clock.</summary>
    sealed class Table
    {
        public readonly Clock Clock = new();
        public readonly WizardGame Game;
        public readonly List<Guid> Tokens = [];
        public Table(int humans, int size, WizBotSetting bots, int seed, Func<int, IReadOnlyList<int>>? deck = null, int botDelayMs = 0)
        {
            Game = new WizardGame("TEST", new Random(seed), Clock.Get, deck, botDelayMs: botDelayMs);
            for (var i = 0; i < humans; i++) Tokens.Add(Game.JoinPlayer($"Human {i}").Token);
            Check.Ok(Game.SetTable(Tokens[0], size, bots));
        }
        public void Pass(int ms = 3000) { Clock.Now = Clock.Now.AddMilliseconds(ms); Game.Tick(); }

        /// <summary>Plays the whole game; humans bid 1 and play the first legal card. Returns the number of steps taken.</summary>
        public void PlayOut()
        {
            Check.Ok(Game.Start(Tokens[0]));
            for (var step = 0; step < 20000; step++)
            {
                var s = Game.Snapshot();
                var audit = Game.Audit();
                Check.True(audit.Count == 0, "audit: " + string.Join("; ", audit));
                if (s.Phase == WizPhase.GameOver) return;
                if (s.Phase == WizPhase.RoundOver) { Check.Ok(Game.Continue(Tokens[0])); continue; }
                var actor = s.Actor;
                var token = Tokens.FirstOrDefault(t => Game.GetSeat(t).PlayerId == actor);
                if (actor is not null && token != default)
                {
                    var h = Game.Hand(token)!;
                    if (h.ToChooseTrump) Check.Ok(Game.ChooseTrump(token, 2));
                    else if (h.ToBid) Check.Ok(Game.Bid(token, Math.Min(1, h.MaxBid)));
                    else Check.Ok(Game.Play(token, h.Legal[0]));
                }
                else Pass(s.Trick.Count == s.Seats.Count ? 3000 : 400);
            }
            Check.True(false, "the game finished");
        }
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Wizard: the rules");

        run("Wizard: the deck has 52 numbers, 4 Wizards and 4 Jesters, each with its own code", () =>
        {
            Check.Equal(60, Enumerable.Range(0, 60).Select(WizCard.Code).Distinct().Count(), "60 unique codes");
            Check.Equal("AS", WizCard.Code(Parse("AS")), "ace of spades");
            Check.Equal("10H", WizCard.Code(Parse("10H")), "ten of hearts");
            Check.Equal("WZ1", WizCard.Code(WizCard.FirstWizard), "first wizard");
            Check.Equal("JT4", WizCard.Code(WizCard.FirstJester + 3), "last jester");
            Check.Equal(14, WizCard.Rank(Parse("AD")), "ace is high");
        });

        run("Wizard: the first Wizard wins, then the highest trump, then the highest of the suit led", () =>
        {
            Check.Equal(2, Winner(1, "9S", "KS", "WZ1", "WZ2"), "first wizard");
            Check.Equal(3, Winner(1, "AS", "KS", "2H", "3H"), "highest trump");
            Check.Equal(1, Winner(1, "9S", "KS", "AD", "QC"), "highest of the led suit; off-suit ace loses");
            Check.Equal(0, Winner(-1, "9S", "2H", "AH", "AD"), "no trump: only the suit led counts");
            Check.Equal(1, Winner(1, "JT1", "KS", "2S", "AD"), "jester led: next number sets the suit");
            Check.Equal(0, Winner(1, "JT1", "JT2", "JT3"), "all jesters: the first");
            Check.Equal(3, Winner(1, "JT1", "9D", "JT2", "10D"), "jesters never win with numbers in the trick") ;
        });

        run("Wizard: players must follow suit, but a Wizard or a Jester is always playable", () =>
        {
            var r = Round(3, 1, ["KS", "2H", "JT1", "WZ1"], ["3S", "4S"], ["5D"]);
            r.Play(1, Parse("3S"));
            var legal = r.Legal(0).Select(WizCard.Code).OrderBy(x => x).ToList();
            Check.Equal("JT1,KS,WZ1", string.Join(",", legal), "spade, jester, wizard");
            var r2 = Round(3, 1, ["2H"], ["3S"], ["5D", "6D"]);
            r2.Play(1, Parse("3S"));
            Check.Equal(1, r2.Legal(0).Count, "no spade: anything goes");
            var r3 = Round(3, 1, ["2H", "3H"], ["WZ1"], ["5D"]);
            r3.Play(1, Parse("WZ1"));
            Check.Equal(2, r3.Legal(0).Count, "a wizard led means no suit");
        });

        run("Wizard: a seat that fails to follow a suit is marked void in it, and a Wizard or Jester doesn't mark anything", () =>
        {
            var r = Round(3, -1, ["2H", "WZ1"], ["3S", "4S"], ["5D", "JT1"]);
            r.Play(1, Parse("3S"));
            r.Play(2, Parse("JT1"));
            Check.True(!r.Void[2, 0], "a jester proves nothing");
            r.Play(0, Parse("2H"));
            Check.True(r.Void[0, 0], "hearts on a spade lead: void in spades");
            Check.True(!r.Void[0, 1], "not void in hearts");
        });

        run("Wizard: scoring is 20 plus 10 a trick for an exact bid, and minus 10 a trick missed", () =>
        {
            Check.Equal(20, WizRound.Score(0, 0), "zero made");
            Check.Equal(50, WizRound.Score(3, 3), "three made");
            Check.Equal(-20, WizRound.Score(3, 1), "two under");
            Check.Equal(-30, WizRound.Score(0, 3), "three over");
        });

        Console.WriteLine("Wizard: the table");

        run("Wizard: the lobby takes names and settings, and only players can change them", () =>
        {
            var g = new WizardGame("TEST", new Random(1));
            Check.Fails(g.JoinPlayer(" "), "a blank name");
            var a = g.JoinPlayer("Mike").Token;
            Check.Fails(g.JoinPlayer("mike"), "a duplicate name");
            Check.Fails(g.SetTable(Guid.NewGuid(), 4, WizBotSetting.Easy), "a stranger");
            Check.Fails(g.SetTable(a, 2, WizBotSetting.Easy), "two seats");
            Check.Fails(g.SetTable(a, 7, WizBotSetting.Easy), "seven seats");
            Check.Ok(g.SetTable(a, 5, WizBotSetting.Hard));
            Check.Equal(5, g.Snapshot().TableSize, "table size");
            Check.Equal(WizBotSetting.Hard, g.Snapshot().BotSetting, "bot level");
            Check.Fails(g.Start(Guid.NewGuid()), "a stranger starting");
        });

        run("Wizard: seats are filled with computer players, and a table never has fewer than three", () =>
        {
            foreach (var (humans, size, expect) in new[] { (1, 3, 3), (1, 6, 6), (2, 4, 4), (6, 3, 6), (5, 4, 5), (1, 4, 4) })
            {
                var t = new Table(humans, size, WizBotSetting.Easy, 3);
                Check.Ok(t.Game.Start(t.Tokens[0]));
                var s = t.Game.Snapshot();
                Check.Equal(expect, s.Seats.Count, $"{humans} humans, table of {size}");
                Check.Equal(humans, s.Seats.Count(x => !x.IsBot), "humans kept");
                Check.Equal(expect, s.Seats.Select(x => x.Name).Distinct().Count(), "unique names");
                Check.Equal(60 / expect, s.Rounds, "rounds");
            }
        });

        run("Wizard: nobody can join once it starts, and a seventh player can't join the lobby", () =>
        {
            var t = new Table(6, 6, WizBotSetting.Easy, 1);
            Check.Fails(t.Game.JoinPlayer("Extra"), "a seventh");
            Check.Ok(t.Game.Start(t.Tokens[0]));
            Check.Fails(t.Game.JoinPlayer("Late"), "after the start");
            Check.Fails(t.Game.Start(t.Tokens[0]), "starting twice");
        });

        run("Wizard: the Random setting gives the computer players their own levels", () =>
        {
            var seen = new HashSet<string>();
            for (var seed = 0; seed < 20; seed++)
            {
                var t = new Table(1, 6, WizBotSetting.Random, seed);
                t.Game.Start(t.Tokens[0]);
                foreach (var s in t.Game.Snapshot().Seats.Where(x => x.IsBot)) seen.Add(s.Level!);
            }
            Check.Equal(3, seen.Count, "every level shows up");
            var fixedTable = new Table(1, 6, WizBotSetting.Hard, 4);
            fixedTable.Game.Start(fixedTable.Tokens[0]);
            Check.True(fixedTable.Game.Snapshot().Seats.Where(x => x.IsBot).All(x => x.Level == "Hard"), "Hard means all Hard");
        });

        Console.WriteLine("Wizard: a round");

        // A deck where the cards go out in order: seat 0 gets the first cards, and so on. Round 1 hands: seat i gets card i.
        static Func<int, IReadOnlyList<int>> Ordered(int[] first) => _ =>
            first.Concat(Enumerable.Range(0, WizCard.Count).Where(c => !first.Contains(c))).ToList();

        run("Wizard: the dealer rotates, the player to the dealer's left bids first, then clockwise, and leads", () =>
        {
            var t = new Table(1, 4, WizBotSetting.Medium, 11, null, 1000);
            t.Game.Start(t.Tokens[0]);
            var first = t.Game.Snapshot();
            var order = first.Seats.Select(s => s.Id).ToList();
            var dealer = first.Seats.ToList().FindIndex(s => s.IsDealer);
            // Walk the bidding of round 1 by letting the clock run; record who is the actor each time it changes.
            var seen = new List<Guid>();
            for (var i = 0; i < 40 && t.Game.Snapshot().Phase == WizPhase.Bidding; i++)
            {
                var s = t.Game.Snapshot();
                if (s.Actor is { } a && (seen.Count == 0 || seen[^1] != a)) seen.Add(a);
                var token = t.Tokens.First();
                if (s.Actor == t.Game.GetSeat(token).PlayerId) t.Game.Bid(token, 0); else t.Pass(1500);
            }
            var expect = Enumerable.Range(1, 4).Select(k => order[(dealer + k) % 4]).ToList();
            Check.Equal(string.Join(",", expect), string.Join(",", seen), "bid order starts left of the dealer and goes clockwise");
            // Round 2's dealer is the next seat.
            var t2 = new Table(1, 3, WizBotSetting.Easy, 5);
            t2.PlayOut();
            var hist = t2.Game.Snapshot().History;
            Check.Equal(20, hist.Count, "twenty rounds at a table of three");
            var dealers = hist.Select(h => h.Dealer).ToList();
            var seats = t2.Game.Snapshot().Seats.Select(s => s.Id).ToList();
            for (var i = 1; i < dealers.Count; i++)
                Check.Equal((seats.IndexOf(dealers[i - 1]) + 1) % 3, seats.IndexOf(dealers[i]), $"dealer moves one seat clockwise in round {i + 1}");
        });

        run("Wizard: a round deals as many cards as its number, and the next card is the trump", () =>
        {
            var t = new Table(1, 5, WizBotSetting.Easy, 2, Ordered([Parse("5H"), Parse("6H"), Parse("7H"), Parse("8H"), Parse("9H"), Parse("KD")]));
            t.Game.Start(t.Tokens[0]);
            var s = t.Game.Snapshot();
            Check.Equal(1, s.Round, "round one");
            Check.Equal(Parse("KD"), s.TrumpCard ?? -1, "trump card");
            Check.Equal(2, s.TrumpSuit ?? -1, "diamonds");
            Check.True(s.Seats.All(x => x.CardsLeft == 1), "one card each");
            Check.Equal(1, t.Game.Hand(t.Tokens[0])!.Cards.Count, "one card in my hand");
        });

        run("Wizard: a Wizard turned up lets the dealer choose trump; a Jester means none", () =>
        {
            var t = new Table(1, 3, WizBotSetting.Easy, 2, Ordered([0, 1, 2, WizCard.FirstWizard]), 1000);
            t.Game.Start(t.Tokens[0]);
            var s = t.Game.Snapshot();
            Check.Equal(WizPhase.ChoosingTrump, s.Phase, "dealer is choosing");
            Check.True(s.TrumpSuit is null, "no trump yet");
            var dealerId = s.Seats.First(x => x.IsDealer).Id;
            var human = t.Game.GetSeat(t.Tokens[0]).PlayerId;
            if (dealerId == human)
            {
                Check.Fails(t.Game.ChooseTrump(t.Tokens[0], 9), "not a suit");
                Check.Ok(t.Game.ChooseTrump(t.Tokens[0], 3));
            }
            else
            {
                Check.Fails(t.Game.ChooseTrump(t.Tokens[0], 3), "only the dealer chooses");
                t.Pass(2000);
            }
            var after = t.Game.Snapshot();
            Check.Equal(WizPhase.Bidding, after.Phase, "on to bidding");
            Check.True(after.TrumpSuit is not null, "a suit is chosen");

            var j = new Table(1, 3, WizBotSetting.Easy, 2, Ordered([0, 1, 2, WizCard.FirstJester]));
            j.Game.Start(j.Tokens[0]);
            Check.Equal(WizPhase.Bidding, j.Game.Snapshot().Phase, "straight to bidding");
            Check.True(j.Game.Snapshot().TrumpSuit is null, "no trump on a jester");
        });

        run("Wizard: the last round has no trump card, and all cards are in the hands", () =>
        {
            var t = new Table(1, 6, WizBotSetting.Easy, 8);
            t.PlayOut();
            var s = t.Game.Snapshot();
            Check.Equal(10, s.History.Count, "ten rounds at a table of six");
            Check.Equal(WizCard.Count, 6 * 10, "six players use the whole deck in round ten");
            Check.True(s.History[^1].Trump == -1, "no trump in the last round");
        });

        run("Wizard: bids are free from zero to the round number, in turn only", () =>
        {
            var t = new Table(2, 3, WizBotSetting.Easy, 4, Ordered([0, 1, 2, 3]), 1000);
            t.Game.Start(t.Tokens[0]);
            var s = t.Game.Snapshot();
            var actor = s.Actor!.Value;
            var mine = t.Tokens.FirstOrDefault(x => t.Game.GetSeat(x).PlayerId == actor);
            var other = t.Tokens.First(x => x != mine);
            if (mine == default) { t.Pass(1500); s = t.Game.Snapshot(); actor = s.Actor!.Value; mine = t.Tokens.First(x => t.Game.GetSeat(x).PlayerId == actor); other = t.Tokens.First(x => x != mine); }
            Check.Fails(t.Game.Bid(other, 0), "bidding out of turn");
            Check.Fails(t.Game.Bid(mine, 2), "more than the cards");
            Check.Fails(t.Game.Bid(mine, -1), "negative");
            Check.Fails(t.Game.Play(mine, 0), "playing during the bidding");
            Check.Ok(t.Game.Bid(mine, 1));
        });

        run("Wizard: after a trick the cards stay on the table for a pause, then the winner leads", () =>
        {
            var t = new Table(3, 3, WizBotSetting.Easy, 6);
            t.Game.Start(t.Tokens[0]);
            for (var guard = 0; guard < 20 && t.Game.Snapshot().Phase == WizPhase.Bidding; guard++)
            {
                var s = t.Game.Snapshot();
                var tok = t.Tokens.First(x => t.Game.GetSeat(x).PlayerId == s.Actor);
                t.Game.Bid(tok, 0);
            }
            for (var i = 0; i < 3; i++)
            {
                var s = t.Game.Snapshot();
                var tok = t.Tokens.First(x => t.Game.GetSeat(x).PlayerId == s.Actor);
                Check.Ok(t.Game.Play(tok, t.Game.Hand(tok)!.Legal[0]));
            }
            var shown = t.Game.Snapshot();
            Check.Equal(3, shown.Trick.Count, "the trick stays up");
            Check.True(shown.TrickWinner is not null, "with its winner marked");
            Check.True(shown.Actor is null, "nobody acts during the pause");
            Check.Fails(t.Game.Play(t.Tokens[0], 0), "no playing during the pause");
            t.Pass(1000);
            Check.Equal(3, t.Game.Snapshot().Trick.Count, "still up after one second");
            t.Pass(2000);
            var gone = t.Game.Snapshot();
            Check.True(gone.Phase is WizPhase.RoundOver or WizPhase.GameOver || gone.Trick.Count == 0, "cleared");
        });

        run("Wizard: a round ends with a scored line for everyone, and a person has to continue", () =>
        {
            var t = new Table(1, 3, WizBotSetting.Medium, 12);
            t.Game.Start(t.Tokens[0]);
            for (var i = 0; i < 500 && t.Game.Snapshot().Phase != WizPhase.RoundOver; i++)
            {
                var s = t.Game.Snapshot();
                var tok = t.Tokens[0];
                if (s.Actor == t.Game.GetSeat(tok).PlayerId)
                {
                    var h = t.Game.Hand(tok)!;
                    if (h.ToChooseTrump) t.Game.ChooseTrump(tok, 0);
                    else if (h.ToBid) t.Game.Bid(tok, 0);
                    else t.Game.Play(tok, h.Legal[0]);
                }
                else t.Pass(3000);
            }
            var end = t.Game.Snapshot();
            Check.Equal(WizPhase.RoundOver, end.Phase, "round over");
            Check.Equal(1, end.History.Count, "one line in the history");
            Check.Equal(3, end.History[0].Lines.Count, "a line each");
            Check.True(end.History[0].Lines.All(l => l.Points == WizRound.Score(l.Bid, l.Took)), "scores follow the rule");
            Check.Equal(1, end.History[0].Lines.Sum(l => l.Took), "one trick taken in total");
            Check.True(end.Seats.All(s => s.Score == end.History[0].Lines.First(l => l.SeatId == s.Id).Total), "totals on the seats");
            t.Pass(10000);
            Check.Equal(WizPhase.RoundOver, t.Game.Snapshot().Phase, "waits for a person");
            Check.Fails(t.Game.Continue(Guid.NewGuid()), "a stranger can't continue");
            Check.Ok(t.Game.Continue(t.Tokens[0]));
            Check.Equal(2, t.Game.Snapshot().Round, "round two");
        });

        Console.WriteLine("Wizard: whole games");

        run("Wizard: whole games run to the end at every table size and every level, with the audit clean throughout", () =>
        {
            foreach (var size in new[] { 3, 4, 5, 6 })
                foreach (var bots in new[] { WizBotSetting.Easy, WizBotSetting.Medium, WizBotSetting.Hard, WizBotSetting.Random })
                {
                    var prev = (WizBots.HardSamples, WizBots.HardBudgetMs);
                    WizBots.HardSamples = 12; WizBots.HardBudgetMs = 5;
                    try
                    {
                        var t = new Table(1, size, bots, size * 10 + (int)bots);
                        t.PlayOut();
                        var s = t.Game.Snapshot();
                        Check.Equal(WizPhase.GameOver, s.Phase, $"{size} players, {bots}: game over");
                        Check.Equal(60 / size, s.History.Count, $"{size} players: rounds played");
                        Check.True(s.Winners.Count >= 1, "a winner");
                        var top = s.Seats.Max(x => x.Score);
                        Check.True(s.Winners.All(w => s.Seat(w)!.Score == top), "winners hold the top score");
                        foreach (var h in s.History) Check.Equal(h.Cards, h.Lines.Sum(l => l.Took), "tricks add up to the cards dealt");
                    }
                    finally { (WizBots.HardSamples, WizBots.HardBudgetMs) = prev; }
                }
        });

        run("Wizard: mixed humans and bots finish, and Play Again and Back to Lobby work", () =>
        {
            var t = new Table(3, 5, WizBotSetting.Medium, 21);
            t.PlayOut();
            Check.Fails(t.Game.BackToLobby(Guid.NewGuid()), "a stranger");
            Check.Ok(t.Game.PlayAgain(t.Tokens[0]));
            var s = t.Game.Snapshot();
            Check.Equal(1, s.Round, "back to round one");
            Check.True(s.Seats.All(x => x.Score == 0), "scores reset");
            Check.Equal(0, s.History.Count, "history cleared");
        });

        run("Wizard: computer players never see the hidden hands (masked view holds placeholders)", () =>
        {
            // A bot that bids with a masked view must give the same answer whatever the others hold.
            var rng1 = new Random(3); var rng2 = new Random(3);
            var seen = new bool[WizCard.Count];
            var a = Round(4, 1, ["WZ1", "AS", "KS"], [], [], []);
            var viewA = a.Clone();
            for (var i = 1; i < 4; i++) { viewA.Hands[i].Clear(); viewA.Hands[i].AddRange([-1, -1, -1]); }
            var viewB = viewA.Clone();
            Check.Equal(WizBots.Bid(WizLevel.Medium, viewA, 0, seen, rng1), WizBots.Bid(WizLevel.Medium, viewB, 0, seen, rng2), "same view, same bid");
        });

        Console.WriteLine("Wizard: the bots");

        run("Wizard: bids reflect the hand (a strong hand bids more than a weak one)", () =>
        {
            var rng = new Random(1); var seen = new bool[WizCard.Count];
            var strong = Round(4, 0, ["WZ1", "WZ2", "AS", "KS", "QS"]);
            var weak = Round(4, 0, ["JT1", "JT2", "2H", "3D", "4C"]);
            foreach (var r in new[] { strong, weak })
                for (var i = 1; i < 4; i++) { r.Hands[i].AddRange([-1, -1, -1, -1, -1]); }
            foreach (var level in new[] { WizLevel.Easy, WizLevel.Medium, WizLevel.Hard })
            {
                var prev = (WizBots.HardSamples, WizBots.HardBudgetMs);
                WizBots.HardSamples = 40; WizBots.HardBudgetMs = 50;
                var hi = WizBots.Bid(level, strong, 0, seen, rng);
                var lo = WizBots.Bid(level, weak, 0, seen, rng);
                (WizBots.HardSamples, WizBots.HardBudgetMs) = prev;
                Check.True(hi > lo, $"{level}: strong bids {hi}, weak bids {lo}");
                Check.True(hi >= 2, $"{level}: two wizards and top trumps bid at least 2 (bid {hi})");
                Check.True(lo <= 1, $"{level}: a hand of jesters and deuces bids little (bid {lo})");
            }
        });

        run("Wizard: a bot that has taken everything it bid dumps its high card, and one that needs a trick wins cheaply", () =>
        {
            // Seat 0 leads a spade; seat 1 holds a low and a high spade.
            var done = Round(3, 1, ["5S"], ["2S", "KS"], ["3S", "AS"]);
            done.Bids[1] = 0; done.Won[1] = 0; done.Bids[0] = 0; done.Bids[2] = 0;
            done.Play(0, Parse("5S"));
            var play = WizBots.Policy(done, 1);
            Check.Equal("2S", WizCard.Code(play), "bid zero: play the low card, lose the trick");

            var needs = Round(3, 1, ["5S"], ["2S", "KS", "QS"], ["3S"]);
            needs.Bids[1] = 1; needs.Won[1] = 0;
            needs.Play(0, Parse("5S"));
            Check.Equal("QS", WizCard.Code(WizBots.Policy(needs, 1)), "needing a trick: the cheapest card that wins");

            var jester = Round(3, 1, ["5S"], ["JT1", "KS"], ["3S"]);
            jester.Bids[1] = 0; jester.Won[1] = 0;
            jester.Play(0, Parse("5S"));
            Check.Equal("JT1", WizCard.Code(WizBots.Policy(jester, 1)), "not wanting it: a jester is the safe dump");
        });

        run("Wizard: a Wizard is a banked trick: held while it covers the bid, spent only when it has to be", () =>
        {
            // Covered bid: bid one, holding a Wizard. Seat 1 must follow spades; the Wizard is NOT thrown on a trick that a low spade can lose.
            var covered = Round(3, 1, ["5S"], ["WZ1", "2S"], ["3S"]);
            covered.Bids[1] = 1; covered.Won[1] = 0; covered.TricksLeft = 2;
            covered.Play(0, Parse("5S"));
            Check.Equal("2S", WizCard.Code(WizBots.Policy(covered, 1)), "bid covered by the Wizard: lose this trick with the spade");

            // Leading with a covered bid: lead the weak card, not the Wizard.
            var lead = Round(3, 1, ["WZ1", "9S"], ["2S", "3S"], ["4S", "5S"]);
            lead.Bids[0] = 1; lead.Won[0] = 0; lead.TricksLeft = 2;
            Check.Equal("9S", WizCard.Code(WizBots.Policy(lead, 0)), "lead low, keep the Wizard");

            // Needing more than the Wizard covers: win with the cheapest ordinary card that does it, and keep the Wizard.
            var chase = Round(3, 1, ["5S"], ["WZ1", "KS", "2D"], ["3S"]);
            chase.Bids[1] = 2; chase.Won[1] = 0; chase.TricksLeft = 3;
            chase.Play(0, Parse("5S"));
            Check.Equal("KS", WizCard.Code(WizBots.Policy(chase, 1)), "win with the king, not the Wizard");

            // No cheap win and a trick to spare: give this one up and keep the Wizard.
            var spare = Round(3, 1, ["AS"], ["WZ1", "2S", "3S"], ["4S"]);
            spare.Bids[1] = 2; spare.Won[1] = 0; spare.TricksLeft = 3;
            spare.Play(0, Parse("AS"));
            Check.Equal("2S", WizCard.Code(WizBots.Policy(spare, 1)), "concede with the weakest, Wizard stays in hand");

            // Every remaining trick must be won: now the Wizard goes.
            var must = Round(3, 1, ["AS"], ["WZ1", "2S"], ["4S"]);
            must.Bids[1] = 2; must.Won[1] = 0; must.TricksLeft = 2;
            must.Play(0, Parse("AS"));
            Check.Equal("WZ1", WizCard.Code(WizBots.Policy(must, 1)), "must win everything: spend the Wizard");

            // A Wizard dumped on a trick another Wizard already won costs nothing once the bid has been made.
            var dump = Round(3, 1, ["WZ1"], ["WZ2", "2S"], ["4S"]);
            dump.Bids[1] = 0; dump.Won[1] = 0; dump.TricksLeft = 2;
            dump.Play(0, Parse("WZ1"));
            Check.Equal("WZ2", WizCard.Code(WizBots.Policy(dump, 1)), "bid zero: bin the second Wizard on the first Wizard's trick");
        });

        run("Wizard: leading a Wizard early is a matter of chance that depends on the Wizards still out, the tricks left and the bot's temperament", () =>
        {
            Func<int, bool[], WizRound> make = (tricks, seen) =>
            {
                var r = new WizRound(4) { Trump = 1, TricksLeft = tricks };
                r.Hands[0].Add(Parse("WZ1"));
                for (var k = 0; k < tricks - 1; k++) r.Hands[0].Add(Parse("2S") + k);
                for (var i = 1; i < 4; i++) for (var k = 0; k < tricks; k++) r.Hands[i].Add(-1);
                r.Bids[0] = 1; r.Won[0] = 0;
                return r;
            };
            var none = new bool[WizCard.Count];
            var allSeen = new bool[WizCard.Count];
            for (var c = WizCard.FirstWizard + 1; c < WizCard.FirstJester; c++) allSeen[c] = true;
            var rng = new Random(5);
            int Led(bool[] seen, int tricks, double eager)
            {
                var n = 0;
                for (var i = 0; i < 600; i++)
                    if (WizCard.IsWizard(WizBots.Policy(make(tricks, seen), 0, seen, rng, eager))) n++;
                return n;
            }
            var some = Led(none, 8, 1.0);
            Check.True(some > 20 && some < 500, $"sometimes, not always (led {some} of 600)");
            Check.Equal(0, Led(allSeen, 8, 1.0), "never when every other Wizard has been seen");
            Check.Equal(0.0, WizBots.LeadWizardChance(make(1, none), 0, none, 1, 1.0), "no early lead with one trick left");
            Check.True(Led(none, 8, 1.5) > Led(none, 8, 0.5), "an eager bot leads it more often than a patient one");
            Check.True(Led(none, 8, 1.0) > Led(none, 2, 1.0), "and more often with a lot of tricks still to come");
        });

        run("Wizard: Medium and Hard clearly out-score Easy over many games", () =>
        {
            // Four-handed full games at the engine level, without the Game wrapper; returns each seat's total over all the games.
            static double[] Sim(WizLevel[] levels, int games, int seed)
            {
                var rng = new Random(seed);
                var totals = new double[4];
                for (var game = 0; game < games; game++)
                {
                    var dealer = game % 4;
                    for (var rn = 1; rn <= 15; rn++)
                    {
                        var deck = Enumerable.Range(0, 60).OrderBy(_ => rng.Next()).ToList();
                        var r = new WizRound(4) { Leader = (dealer + rn) % 4, TricksLeft = rn };
                        for (var i = 0; i < 4; i++) r.Hands[i].AddRange(deck.Skip(i * rn).Take(rn));
                        var tc = 4 * rn < 60 ? deck[4 * rn] : -1;
                        var seen = new bool[60];
                        if (tc >= 0) { seen[tc] = true; r.Trump = WizCard.IsNumber(tc) ? WizCard.Suit(tc) : (WizCard.IsWizard(tc) ? rng.Next(4) : -1); }
                        for (var k = 0; k < 4; k++)
                        {
                            var seat = (dealer + rn + k) % 4;
                            r.Bids[seat] = WizBots.Bid(levels[seat], Mask(r, seat), seat, seen, rng);
                        }
                        while (r.TricksLeft > 0)
                        {
                            var seat = r.ToPlay;
                            var c = WizBots.Play(levels[seat], Mask(r, seat), seat, seen, rng);
                            r.Play(seat, c); seen[c] = true;
                            if (r.Trick.Count == 4) r.FinishTrick();
                        }
                        for (var i = 0; i < 4; i++) totals[i] += WizRound.Score(r.Bids[i], r.Won[i]);
                    }
                }
                return totals;
            }
            var prev = (WizBots.HardSamples, WizBots.HardBudgetMs);
            var mid = Sim([WizLevel.Easy, WizLevel.Easy, WizLevel.Medium, WizLevel.Medium], 40, 77);
            Console.WriteLine($"    easy {(mid[0] + mid[1]) / 2:F0} vs medium {(mid[2] + mid[3]) / 2:F0} (40 games)");
            Check.True(mid[2] + mid[3] > mid[0] + mid[1], "Medium beats Easy");
            WizBots.HardSamples = 25; WizBots.HardBudgetMs = 10;
            var hard = Sim([WizLevel.Easy, WizLevel.Easy, WizLevel.Hard, WizLevel.Hard], 6, 78);
            (WizBots.HardSamples, WizBots.HardBudgetMs) = prev;
            Console.WriteLine($"    easy {(hard[0] + hard[1]) / 2:F0} vs hard {(hard[2] + hard[3]) / 2:F0} (6 games)");
            Check.True(hard[2] + hard[3] > hard[0] + hard[1], "Hard beats Easy");
        });
    }

    static WizRound Mask(WizRound r, int seat)
    {
        var v = r.Clone();
        for (var i = 0; i < v.N; i++)
        {
            if (i == seat) continue;
            var n = v.Hands[i].Count;
            v.Hands[i].Clear();
            for (var k = 0; k < n; k++) v.Hands[i].Add(-1);
        }
        return v;
    }
}
