using BuzzerGames.Core.AmericaSays;

/// <summary>The rules of America Says, played on a clock the check controls.</summary>
static class AmericaSaysChecks
{
    internal sealed class Bank(int count = 30) : IAmericaSaysContent
    {
        public int Count => count;
        public List<string> Used { get; } = [];

        // In order, so a check knows which puzzle comes up: puzzle n has answers "Zq-n answer-k".
        public AmsPuzzle? Take(Random rng, int level, ICollection<string> exclude) =>
            Enumerable.Range(1, count).Where(n => !exclude.Contains($"p{n}"))
                .Select(n => new AmsPuzzle($"p{n}", level, $"Question {n}", Enumerable.Range(1, 7).Select(k => $"Zq{n} Xv{k}").ToList()))
                .FirstOrDefault();

        public void MarkUsed(string id) => Used.Add(id);
    }

    internal sealed class Table
    {
        public DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        public AmericaSaysGame Game { get; }
        public Guid Emcee { get; }

        public Table(bool start = true, int bank = 30)
        {
            Game = new AmericaSaysGame("TEST", new Bank(bank), new Random(1), () => Now);
            Emcee = Game.JoinEmcee().Token;
            if (start) Check.Ok(Game.Start(Emcee));
        }

        public AmsSnapshot S => Game.Snapshot();
        public void Wait(double seconds) => Now = Now.AddSeconds(seconds);
        public void Tap(int index) => Check.Ok(Game.Correct(Emcee, index, Game.Phase));
        public void Go()
        {
            if (Game.Phase is AmsPhase.Ready or AmsPhase.BonusReady) Check.Ok(Game.ShowPuzzle(Emcee));
            if (Game.Phase == AmsPhase.BonusSolved) Check.Ok(Game.NextBonus(Emcee));
            Check.Ok(Game.StartClock(Emcee));
        }
        public void TimeOut() { Wait(61); Check.Ok(Game.TimeUp()); }

        /// <summary>One whole turn: the team up gets <paramref name="got"/> answers, then the steal misses.</summary>
        public void Turn(int got)
        {
            Go();
            for (var i = 0; i < got; i++) Tap(i);
            if (got < 7)
            {
                TimeOut();
                Check.Ok(Game.Wrong(Emcee, AmsPhase.Steal));
            }
            Check.Ok(Game.Continue(Emcee));
        }

        /// <summary>Play all three rounds so that Team A gets <paramref name="a"/> answers a turn and Team B <paramref name="b"/>.</summary>
        public void MainGame(int a, int b)
        {
            for (var r = 0; r < 3; r++) { Turn(a); Turn(b); }
        }
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("America Says");

        run("america says: a game needs enough puzzles, and only the emcee runs it", () =>
        {
            var t = new Table(start: false, bank: 5);
            Check.Fails(t.Game.Start(t.Emcee), "five puzzles");
            Check.Fails(t.Game.JoinEmcee(), "a second emcee");
            Check.Fails(new Table(start: false).Game.Start(Guid.NewGuid()), "a stranger");
        });

        run("america says: answers pay 100, 200, 300 by round, and clearing the board pays 1000, 2000, 3000", () =>
        {
            var t = new Table();
            t.Turn(7);
            Check.Equal(1700, t.S.Scores[0], "seven at 100 plus 1000");
            t.Turn(1);
            Check.Equal(100, t.S.Scores[1], "one at 100");
            Check.Equal(2, t.S.Round, "round two");
            t.Turn(7);
            Check.Equal(1700 + 1400 + 2000, t.S.Scores[0], "round two");
            t.Turn(0); t.Turn(7);
            Check.Equal(5100 + 2100 + 3000, t.S.Scores[0], "round three");
        });

        run("america says: when time runs out the other team steals until its first miss", () =>
        {
            var t = new Table();
            t.Go();
            t.Tap(0);
            Check.Fails(t.Game.TimeUp(), "there is still time");
            t.Wait(31);
            Check.Ok(t.Game.TimeUp());
            Check.Equal(AmsPhase.Steal, t.S.Phase, "steal");
            t.Tap(1);
            t.Tap(2);
            Check.Equal(200, t.S.Scores[1], "two stolen");
            Check.Ok(t.Game.Wrong(t.Emcee, AmsPhase.Steal));
            Check.Equal(AmsPhase.TurnOver, t.S.Phase, "one miss ends it");
            Check.Ok(t.Game.Reveal(t.Emcee, 6));
            Check.True(t.S.Slots[6].Revealed && !t.S.Slots[5].Revealed, "the one he picked shows");
            Check.Equal(200, t.S.Scores[1], "showing an answer pays nobody");
        });

        run("america says: after a turn the emcee shows the missed answers in any order", () =>
        {
            var t = new Table();
            t.Go(); t.Tap(0); t.TimeOut();
            Check.True(!t.Game.Reveal(t.Emcee, 3).Ok, "not during the steal");
            Check.Ok(t.Game.Wrong(t.Emcee, AmsPhase.Steal));
            Check.True(!t.Game.Reveal(Guid.NewGuid(), 3).Ok, "emcee only");
            Check.Ok(t.Game.Reveal(t.Emcee, 3));
            Check.True(t.S.Slots[3].Revealed && !t.S.Slots[6].Revealed, "just the one tapped");
            Check.True(!t.Game.Reveal(t.Emcee, 3).Ok && !t.Game.Reveal(t.Emcee, 0).Ok, "already up");
            Check.Equal(100, t.S.Scores[0] + t.S.Scores[1], "a reveal pays nobody");
        });

        run("america says: after a lost bonus the missed puzzles can be walked through", () =>
        {
            var t = new Table();
            t.MainGame(3, 1);
            t.Go(); t.Tap(0);                  // solves puzzle 1
            t.Go(); t.Tap(1);                          // half of puzzle 2
            Check.True(!t.Game.Reveal(t.Emcee, 0).Ok, "not while the clock runs");
            t.TimeOut();
            Check.True(!t.S.Slots[0].Revealed && t.S.Slots[1].Revealed, "nothing shows by itself");
            Check.Ok(t.Game.Reveal(t.Emcee, 0));
            Check.True(t.S.Slots[0].Revealed && t.S.Slots[0].Team == 9, "shown as a miss");
            Check.Equal(2, t.S.Bonus!.Found, "not counted as found");

            var walked = new List<int>();
            while (t.S.Bonus!.CanShowNext)
            {
                Check.Ok(t.Game.NextMissed(t.Emcee));
                walked.Add(t.S.Bonus!.Puzzle);
                Check.True(t.S.Slots.All(x => !x.Revealed), "arrives hidden");
                for (var i = 0; i < t.S.Slots.Count; i++) Check.Ok(t.Game.Reveal(t.Emcee, i));
            }
            Check.Equal("2,3", string.Join(',', walked), "puzzles 3 and 4, not the solved one");
            Check.True(!t.S.Bonus!.Won && !t.Game.NextMissed(t.Emcee).Ok, "still lost, nothing left");
        });

        run("america says: the puzzle goes up for a peek before the clock starts", () =>
        {
            var t = new Table();
            Check.True(!t.Game.StartClock(t.Emcee).Ok, "show it first");
            Check.True(!t.Game.ShowPuzzle(Guid.NewGuid()).Ok, "emcee only");
            Check.Ok(t.Game.ShowPuzzle(t.Emcee));
            t.Wait(120);
            Check.True(t.S.Phase == AmsPhase.Peek && !t.S.ClockRunning && t.S.SecondsLeft == 30, "no time passes while he reads");
            Check.True(!t.Game.Correct(t.Emcee, 0, AmsPhase.Peek).Ok && !t.Game.Swap(t.Emcee).Ok, "no scoring, and no swapping a puzzle they've seen");
            Check.Ok(t.Game.StartClock(t.Emcee));
            Check.True(t.S.Phase == AmsPhase.Playing && t.S.ClockRunning, "away they go");
        });

        run("america says: the first bonus puzzle goes up before the clock starts", () =>
        {
            var t = new Table();
            t.MainGame(3, 1);
            Check.True(!t.Game.StartClock(t.Emcee).Ok, "show it first");
            Check.Ok(t.Game.ShowPuzzle(t.Emcee));
            t.Wait(120);
            Check.True(t.S.Phase == AmsPhase.BonusPeek && !t.S.ClockRunning && t.S.SecondsLeft == 60 && t.S.Slots.Count == 1, "on the TV, full clock");
            Check.True(!t.Game.Correct(t.Emcee, 0, AmsPhase.BonusPeek).Ok && !t.Game.Pass(t.Emcee).Ok, "nothing counts yet");
            Check.Ok(t.Game.StartClock(t.Emcee));
            Check.True(t.S.Phase == AmsPhase.BonusPlay && t.S.ClockRunning, "away they go");
        });

        run("america says: undoing the solving tap brings the puzzle back with the clock paused where it was", () =>
        {
            var t = new Table();
            t.MainGame(3, 1);
            t.Go(); t.Wait(8); t.Tap(0);
            t.Wait(30);
            Check.Ok(t.Game.Undo(t.Emcee));
            Check.True(t.S.Phase == AmsPhase.BonusPlay && !t.S.ClockRunning && t.S.SecondsLeft == 52, "no time lost to the mistake");
            Check.True(!t.S.Slots[0].Revealed, "the tap is off");
            Check.Ok(t.Game.PauseClock(t.Emcee));
            Check.True(t.S.ClockRunning, "resume");
        });

        run("america says: stealing everything left ends the turn with no clear bonus", () =>
        {
            var t = new Table();
            t.Go(); t.TimeOut();
            for (var i = 0; i < 7; i++) t.Tap(i);
            Check.Equal(AmsPhase.TurnOver, t.S.Phase, "turn over");
            Check.Equal(700, t.S.Scores[1], "no bonus on a steal");
        });

        run("america says: a tap that lands after the buzzer is not given to the stealers, and can beat the buzzer", () =>
        {
            var t = new Table();
            t.Go();
            t.Wait(31);
            Check.Ok(t.Game.Correct(t.Emcee, 0, AmsPhase.Playing));
            Check.Equal(AmsPhase.Steal, t.S.Phase, "the clock won");
            Check.Fails(t.Game.Correct(t.Emcee, 0, AmsPhase.Playing), "a stale screen");
            Check.Equal(0, t.S.Scores[0] + t.S.Scores[1], "nobody scored");
            Check.Ok(t.Game.BeatTheBuzzer(t.Emcee, 0));
            Check.Equal(100, t.S.Scores[0], "the team that was playing gets it");
            t.Tap(1);
            Check.Fails(t.Game.BeatTheBuzzer(t.Emcee, 2), "not once a steal has landed");
        });

        run("america says: a miss moves to the next player and wraps after the fourth", () =>
        {
            var t = new Table();
            t.Go();
            t.Tap(0);
            Check.Equal(1, t.S.Player, "a hit keeps the turn");
            for (var i = 0; i < 4; i++) Check.Ok(t.Game.Wrong(t.Emcee, AmsPhase.Playing));
            Check.Equal(1, t.S.Player, "1 2 3 4 1");
        });

        run("america says: out of turn costs five seconds, and the last five end the turn", () =>
        {
            var t = new Table();
            t.Go();
            t.Wait(2);
            Check.Ok(t.Game.OutOfTurn(t.Emcee));
            Check.Equal(23d, Math.Round(t.S.SecondsLeft), "30 - 2 - 5");
            t.Wait(19);
            Check.Ok(t.Game.OutOfTurn(t.Emcee));
            Check.Equal(AmsPhase.Steal, t.S.Phase, "out of time");
            Check.Ok(t.Game.Undo(t.Emcee));
            Check.Equal(AmsPhase.Playing, t.S.Phase, "an undone penalty gives the turn back");
            Check.True(!t.S.ClockRunning && Math.Round(t.S.SecondsLeft) == 4, "paused with the seconds it had");
        });

        run("america says: undo never rewinds the clock", () =>
        {
            var t = new Table();
            t.Go(); t.Wait(5); t.Tap(0); t.Wait(5);
            Check.Ok(t.Game.Undo(t.Emcee));
            Check.Equal(20d, Math.Round(t.S.SecondsLeft), "ten seconds are gone");
            Check.Equal(0, t.S.Scores[0], "the points came back off");
            t.Tap(1);
            t.TimeOut();
            Check.Ok(t.Game.Undo(t.Emcee));
            Check.Equal(AmsPhase.Steal, t.S.Phase, "still time up");
            Check.True(!t.S.Slots[1].Revealed && t.S.Scores[0] == 0, "only the mis-tap is gone");
        });

        run("america says: pause holds the clock", () =>
        {
            var t = new Table();
            t.Go(); t.Wait(10);
            Check.Ok(t.Game.PauseClock(t.Emcee));
            t.Wait(100);
            Check.Fails(t.Game.TimeUp(), "paused");
            Check.Equal(20d, Math.Round(t.S.SecondsLeft), "held");
        });

        run("america says: the leader plays the bonus, one pass, and all ten wins", () =>
        {
            var t = new Table();
            t.MainGame(3, 1);
            Check.Equal(AmsPhase.BonusReady, t.S.Phase, "bonus");
            Check.Equal(0, t.S.Team, "Team A led");
            t.Go();
            Check.Equal(1, t.S.Slots.Count, "puzzle one wants one answer");
            t.Wait(5);
            t.Tap(0);
            t.Wait(100);
            Check.True(t.S.Phase == AmsPhase.BonusSolved && !t.S.ClockRunning && t.S.SecondsLeft == 55, "the clock stops on the solve");
            Check.True(t.S.Slots.Count == 1 && t.S.Slots[0].Revealed, "the solved puzzle stays up for the cheering");
            Check.Fails(t.Game.StartClock(t.Emcee), "next puzzle first");
            Check.Ok(t.Game.NextBonus(t.Emcee));
            t.Wait(100);
            Check.True(t.S.Phase == AmsPhase.BonusPeek && t.S.SecondsLeft == 55 && t.S.Slots.Count == 2, "a look at puzzle two, clock still stopped");
            t.Go();
            t.Wait(5);
            Check.Ok(t.Game.Pass(t.Emcee));
            t.Wait(100);
            Check.True(t.S.Phase == AmsPhase.BonusPeek && t.S.SecondsLeft == 50 && t.S.Slots.Count == 3, "the pass stops the clock and shows puzzle three");
            t.Go();
            Check.Fails(t.Game.Pass(t.Emcee), "only one pass");
            t.Tap(0); t.Tap(1); t.Tap(2);
            t.Go();
            Check.Equal(4, t.S.Slots.Count, "puzzle four before the passed one");
            t.Tap(0); t.Tap(1); t.Tap(2); t.Tap(3);
            t.Go();
            Check.Equal(2, t.S.Slots.Count, "back to the passed puzzle");
            t.Tap(0); t.Tap(1);
            Check.Equal(AmsPhase.BonusOver, t.S.Phase, "done");
            Check.True(t.S.Bonus!.Won && t.S.Bonus.Found == 10, "all ten");
            Check.Ok(t.Game.PlayAgain(t.Emcee));
            Check.Equal(AmsPhase.Ready, t.S.Phase, "a new game");
            Check.Equal(0, t.S.Scores[0], "scores reset");
        });

        run("america says: the bonus clock is sixty seconds and running out loses", () =>
        {
            var t = new Table();
            t.MainGame(1, 3);
            Check.Equal(1, t.S.Team, "Team B led");
            t.Go();
            t.Wait(59);
            Check.Fails(t.Game.TimeUp(), "one second left");
            t.Wait(2);
            Check.Ok(t.Game.TimeUp());
            Check.True(t.S.Phase == AmsPhase.BonusOver && !t.S.Bonus!.Won, "lost");
        });

        run("america says: a tie is settled by one buzz-off, and a miss gives it to the other team", () =>
        {
            var t = new Table();
            t.MainGame(2, 2);
            Check.Equal(AmsPhase.TieReady, t.S.Phase, "tied");
            Check.Fails(t.Game.Buzz(0), "not shown yet");
            Check.Ok(t.Game.ShowTiebreaker(t.Emcee));
            Check.Ok(t.Game.Buzz(1));
            Check.Fails(t.Game.Buzz(0), "second click");
            Check.Ok(t.Game.JudgeTiebreaker(t.Emcee, right: false));
            Check.Equal(0, t.S.Team, "Team A goes to the bonus");
        });

        run("america says bank: import wants a level and seven answers, practice puzzles come and go", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ams-" + Guid.NewGuid().ToString("N"));
            try
            {
                var bank = new FolderAmericaSaysContent(dir);
                Check.Equal(0, bank.Count, "starts empty");
                var report = bank.Import("1|My ___|a|b|c|d|e|f|g\n4|Bad level|a|b|c|d|e|f|g\n1|Short|a|b\n1|My ___|a|b|c|d|e|f|g");
                Check.Equal(1, report.Added, "one good line");
                Check.Equal(2, report.Problems.Count, "two bad ones");
                Check.Equal(1, report.Duplicates, "one repeat");
                var practice = bank.LoadPractice();
                Check.True(practice.Added >= AmericaSaysRules.MinPuzzles && practice.Problems.Count == 0, "enough clean practice puzzles to play");
                Check.Equal(practice.Added, bank.RemovePractice(), "all removed");
                Check.Equal(1, new FolderAmericaSaysContent(dir).Count, "mine survived a restart");
            }
            finally { Directory.Delete(dir, true); }
        });

        run("america says bank: bonus puzzles are used as written, and never as a round puzzle", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ams-" + Guid.NewGuid().ToString("N"));
            try
            {
                var bank = new FolderAmericaSaysContent(dir);
                var report = bank.Import("B|One|a\nb|Two|a|b\nB|Three|a|b|c\nB|Four|a|b|c|d\nB|Five|a|b|c|d|e\n0|Zero|a");
                Check.Equal(4, report.Added, "four bonus puzzles");
                Check.Equal(2, report.Problems.Count, "five answers and a level 0 are refused");
                Check.Equal(0, bank.Count, "none of them is a round puzzle");
                Check.True(bank.Take(new Random(1), 1, []) is null, "no round puzzle to take");
                for (var n = 1; n <= 4; n++) Check.Equal(n, bank.TakeBonus(new Random(1), n, [])!.Answers.Count, "the right size");

                for (var i = 0; i < 11; i++) bank.Add(1, $"Round {i}", ["a", "b", "c", "d", "e", "f", "g"]);
                var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var game = new AmericaSaysGame("TEST", bank, new Random(1), () => now);
                var emcee = game.JoinEmcee().Token;
                Check.Ok(game.Start(emcee));
                for (var turn = 0; turn < 6; turn++)
                {
                    if (game.Phase is AmsPhase.Ready or AmsPhase.BonusReady) Check.Ok(game.ShowPuzzle(emcee));
                    Check.Ok(game.StartClock(emcee));
                    if (turn == 0) Check.Ok(game.Correct(emcee, 0, AmsPhase.Playing));   // so Team A leads
                    now = now.AddSeconds(31);
                    Check.Ok(game.TimeUp());
                    Check.Ok(game.Wrong(emcee, AmsPhase.Steal));
                    Check.Ok(game.Continue(emcee));
                }
                Check.Equal("One", game.Snapshot().Question, "the bonus opens on the one-answer puzzle");
            }
            finally { Directory.Delete(dir, true); }
        });

        run("america says: quote marks and ampersands are never the clue letter", () =>
        {
            var hint = AmericaSaysGame.Hint("\u201cTom & Jerry\u201d");
            Check.True(hint.Count == 2 && hint[0].Initial == 'T' && hint[1].Initial == 'J', "T and J");
        });

        run("america says bank: rounds get their own level while it lasts", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ams-" + Guid.NewGuid().ToString("N"));
            try
            {
                var bank = new FolderAmericaSaysContent(dir);
                bank.Add(1, "Easy", ["a", "b", "c", "d", "e", "f", "g"]);
                bank.Add(3, "Hard", ["a", "b", "c", "d", "e", "f", "g"]);
                var hard = bank.Take(new Random(1), 3, [])!;
                Check.Equal("Hard", hard.Question, "level 3");
                bank.MarkUsed(hard.Id);
                Check.Equal("Easy", bank.Take(new Random(1), 3, [])!.Question, "a fresh one beats a used one");
            }
            finally { Directory.Delete(dir, true); }
        });
    }
}
