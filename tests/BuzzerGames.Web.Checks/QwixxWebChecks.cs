using BuzzerGames.Core.Qwixx;
using BuzzerGames.Web.Components.Qwixx;

static class QwixxWebChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Qwixx screens");

        run("qwixx screens: legal squares light up with 'optional', and choices stay off the TV until all are in", () =>
        {
            var dice = new Queue<int>([3, 4, 1, 2, 5, 6]);
            var game = new QwixxGame("TEST", new Random(2), () => dice.Count > 0 ? dice.Dequeue() : 2);
            var tokens = new[] { game.JoinPlayer("Ann").Token, game.JoinPlayer("Bo").Token };
            string Phone(Guid t) => Render.Html<QwixxPlayerView>(new() { ["Game"] = game, ["Snapshot"] = game.Snapshot(), ["Hand"] = game.Hand(t), ["Token"] = t, ["PlayerId"] = game.GetSeat(t).PlayerId!.Value });
            string Tv() => Render.Html<QwixxTvView>(new() { ["Snapshot"] = game.Snapshot() });
            void Need(bool ok, string what) { if (!ok) throw new Exception(what); }
            int Crosses(string html) => Render.Count(html, "qx-cell x");

            game.Start(tokens[0]);
            var roller = tokens.First(t => game.Hand(t)!.IsRoller);
            var other = tokens.First(t => t != roller);
            Need(Phone(roller).Contains("Just roll") && !Phone(other).Contains("Just roll"), "only the roller throws");
            game.Roll(roller);
            var page = Phone(other);
            Need(page.Contains("Crossing off is optional") && !page.Contains("it costs 5"), "optional, and no penalty warning for others");
            Need(Render.Count(page, "legal") >= 4, "the four sevens light up");
            Need(Phone(roller).Contains("it costs 5") == false, "the roller has colour moves, so no warning yet in the white step");
            game.Choose(other, new QxMark(0, 7));
            Need(Crosses(Tv()) == 0, "nothing shown yet");
            game.Choose(roller, null);
            Need(Crosses(Tv()) == 1, "shown once everyone chose");
            Need(Phone(roller).Contains("it costs 5") && Phone(roller).Contains("Take the penalty"), "the roller is warned");
        });
    }
}
