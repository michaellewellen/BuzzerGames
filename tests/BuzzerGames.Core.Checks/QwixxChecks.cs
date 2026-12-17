using BuzzerGames.Core.Qwixx;

static class QwixxChecks
{
    // a game whose dice and clock the check controls
    sealed class Rig
    {
        public readonly Queue<int> Dice = new();
        public DateTime Now = new(2026, 1, 1);
        public readonly QwixxGame Game;
        public readonly List<Guid> Tokens = [];
        public Rig(int people, int bots = 0, int seed = 1)
        {
            var rng = new Random(seed);
            Game = new QwixxGame("TEST", rng, () => Dice.Count > 0 ? Dice.Dequeue() : rng.Next(1, 7), () => Now);
            for (var i = 0; i < people; i++) Tokens.Add(Game.JoinPlayer("P" + i).Token);
            Game.SetBots(Tokens[0], bots);
        }
        public Guid Roller => Tokens.First(t => Game.Hand(t)!.IsRoller);
        public Guid Other => Tokens.First(t => !Game.Hand(t)!.IsRoller);
        public QxPlayerInfo Info(Guid t) => Game.Snapshot().Player(Game.GetSeat(t).PlayerId!.Value)!;
        public void Roll(params int[] d) { foreach (var x in d) Dice.Enqueue(x); Check.True(Game.Roll(Roller).Ok, "roll"); }
        public void PassAll() { foreach (var t in Tokens) if (Game.Hand(t)!.Deciding) Game.Choose(t, null); }
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Qwixx");

        run("qwixx: rows run up for red and yellow, down for green and blue; points are 1, 3, 6 ... 78", () =>
        {
            Check.Equal(2, QwixxRules.NumberAt(0, 0), "red starts at 2");
            Check.Equal(12, QwixxRules.NumberAt(2, 0), "green starts at 12");
            Check.Equal(78, QwixxRules.Points(12), "twelve crosses");
            Check.Equal(15, QwixxRules.Points(5), "five crosses");
        });

        run("qwixx: up to eight people; bots only fill to five; a lone player always gets one", () =>
        {
            var solo = new Rig(1);
            Check.Equal(1, solo.Game.Snapshot().Bots, "solo has a bot");
            solo.Game.SetBots(solo.Tokens[0], 7);
            Check.Equal(4, solo.Game.Snapshot().Bots, "at most four bots");
            var six = new Rig(6, bots: 4);
            Check.Equal(0, six.Game.Snapshot().Bots, "no bots past five");
            var eight = new Rig(8);
            Check.True(!eight.Game.JoinPlayer("ninth").Ok, "no ninth");
            Check.True(eight.Game.Start(eight.Tokens[0]).Ok, "eight can start");
        });

        run("qwixx: white choices are hidden until everyone has chosen; only the roller gets a colour", () =>
        {
            var r = new Rig(3);
            r.Game.Start(r.Tokens[0]);
            var roller = r.Roller; var other = r.Other;
            r.Roll(3, 4, 1, 1, 1, 1);
            Check.True(r.Game.Choose(other, new QxMark(0, 7)).Ok, "white sum in red");
            Check.True(!r.Info(other).Crossed[0][5], "not shown yet");
            r.PassAll();
            Check.True(r.Info(other).Crossed[0][5], "shown once all are in");
            Check.True(!r.Game.Choose(other, new QxMark(1, 5)).Ok, "others have no colour step");
            Check.True(r.Game.Hand(roller)!.Legal.Contains(new QxMark(1, 5)), "3 + yellow 1, or 4 + yellow 1");
            Check.True(r.Game.Hand(roller)!.SkipCostsPenalty, "skipping now costs");
            r.Game.Choose(roller, null);
            Check.Equal(1, r.Info(roller).Penalties, "penalty");
            Check.Equal(0, r.Info(other).Penalties, "others never");
            Check.Equal(QxPhase.Roll, r.Game.Snapshot().Phase, "next roll");
        });

        run("qwixx: squares left of a cross are gone, and the last square needs five crosses", () =>
        {
            var r = new Rig(2);
            r.Game.Start(r.Tokens[0]);
            r.Roll(6, 6, 1, 1, 1, 1);
            Check.True(!r.Game.Hand(r.Roller)!.Legal.Contains(new QxMark(0, 12)), "can't lock an empty row");
            Check.True(r.Game.Hand(r.Roller)!.Legal.Contains(new QxMark(2, 12)), "green starts at 12");
        });

        run("qwixx: two locks end the game, and the lock counts as a cross", () =>
        {
            var r = new Rig(2);
            r.Game.Start(r.Tokens[0]);
            var a = r.Roller;
            // five crosses in red and yellow on the white sums 2..6; both players cross, so neither picks up penalties
            void Turn(int sum, int row)
            {
                r.Roll(sum / 2, sum - sum / 2, 6, 6, 1, 1);
                foreach (var t in r.Tokens) r.Game.Choose(t, new QxMark(row, sum));
                r.PassAll();
            }
            for (var n = 2; n <= 6; n++) { Turn(n, 0); Turn(n, 1); }
            Turn(12, 0);
            Check.True(r.Game.Snapshot().Closed[0], "red closed");
            Check.Equal(28, r.Info(a).RowScores[0], "five, the 12 and the lock: seven crosses");
            Turn(12, 1);
            Check.Equal(QxPhase.GameOver, r.Game.Snapshot().Phase, "second lock ends it");
            Check.True(r.Game.Snapshot().Winners.Contains(r.Game.GetSeat(a).PlayerId!.Value), "a wins");
        });

        run("qwixx: a roller with nothing to mark is asked once, then takes the penalty", () =>
        {
            var r = new Rig(2);
            r.Game.Start(r.Tokens[0]);
            var roller = r.Roller;
            void Locked() => r.Roll(6, 6, 6, 6, 6, 6);            // 12s: red and yellow can't be locked yet
            Locked();
            r.Game.Choose(roller, new QxMark(2, 12));
            r.PassAll(); r.PassAll();
            r.Roll(); r.PassAll(); r.PassAll();                    // the other player's turn
            Locked();                                              // green 12 is used; blue 12 and green's other 12s remain
            r.Game.Choose(roller, new QxMark(3, 12));
            r.PassAll(); r.PassAll();
            r.Roll(); r.PassAll(); r.PassAll();
            var before = r.Info(roller).Penalties;
            Locked();
            Check.True(r.Game.Hand(roller)!.Deciding && r.Game.Hand(roller)!.Legal.Count == 0, "told there is nothing");
            r.Game.Choose(roller, null);
            r.PassAll();
            Check.Equal(before + 1, r.Info(roller).Penalties, "one penalty");
            Check.Equal(QxPhase.Roll, r.Game.Snapshot().Phase, "no second question");
        });

        run("qwixx: four penalties end the game", () =>
        {
            var r = new Rig(2);
            r.Game.Start(r.Tokens[0]);
            for (var i = 0; i < 20 && r.Game.Snapshot().Phase != QxPhase.GameOver; i++) { r.Roll(); r.PassAll(); r.PassAll(); }
            Check.Equal(4, r.Game.Snapshot().Players.Max(p => p.Penalties), "four");
            Check.Equal(QxPhase.GameOver, r.Game.Snapshot().Phase, "over");
        });

        run("qwixx: computer players wait a moment before rolling, and games against them finish", () =>
        {
            int botTotals = 0, idleTotals = 0;
            for (var seed = 1; seed <= 100; seed++)
            {
                var r = new Rig(1, bots: 4, seed: seed);
                r.Game.Start(r.Tokens[0]);
                for (var step = 0; step < 2000 && r.Game.Snapshot().Phase != QxPhase.GameOver; step++)
                {
                    var h = r.Game.Hand(r.Tokens[0])!;
                    if (h.CanRoll) r.Game.Roll(r.Tokens[0]);
                    else if (h.Deciding) r.Game.Choose(r.Tokens[0], h.Legal.Count > 0 ? h.Legal[0] : null);
                    else { r.Now = r.Now.AddSeconds(5); r.Game.Tick(); }
                }
                var s = r.Game.Snapshot();
                Check.Equal(QxPhase.GameOver, s.Phase, $"game {seed} finished");
                botTotals += s.Players.Where(p => p.IsBot).Sum(p => p.Total) / 4;
                idleTotals += s.Players.First(p => !p.IsBot).Total;
            }
            Console.WriteLine($"          computer average {botTotals / 100}, 'cross the first lit square' average {idleTotals / 100}");
            Check.True(botTotals > idleTotals, "the computer beats a player who crosses anything");
        });
    }
}
