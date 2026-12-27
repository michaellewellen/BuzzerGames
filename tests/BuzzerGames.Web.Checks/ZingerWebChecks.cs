using BuzzerGames.Core.Zinger;
using BuzzerGames.Web.Components.Zinger;

static class ZingerWebChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Zinger screens");

        run("Zinger screens: authors stay hidden until the votes are in", () =>
        {
            var g = new ZingerGame("TEST", new Random(2));
            List<Guid> t = [.. new[] { "Ann", "Bob", "Cat", "Dan" }.Select(n => g.JoinPlayer(n).Token)];
            g.Start(t[0]);
            foreach (var x in t) g.Submit(x, "a joke");
            string Tv() => Render.Html<ZingerTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Shows(Tv(), "a joke") && !Render.Shows(Tv(), "Ann") && !Render.Shows(Tv(), "Bob"), "no names while voting");
            var voter = t.First(x => !g.Hand(x)!.IsAuthor);
            var phone = Render.Html<ZingerPlayerView>(new() { ["Game"] = g, ["Snapshot"] = g.Snapshot(), ["Hand"] = g.Hand(voter)!, ["Token"] = voter, ["PlayerId"] = g.GetSeat(voter).PlayerId!.Value });
            Check.Equal(2, Render.Count(phone, "class=\"zg-answer "), "two buttons");
            g.SkipVoters(t[0], 1);
            Check.True(Render.Shows(Tv(), "+0"), "results show");
        });
    }
}
