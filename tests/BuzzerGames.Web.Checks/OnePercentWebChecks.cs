using BuzzerGames.Core.OnePercent;
using BuzzerGames.Web.Components.OnePercent;

/// <summary>What each 1% Club screen may show. The answer must stay off the TV and the players' phones until the reveal.</summary>
static class OnePercentWebChecks
{
    private static string Tv(OnePercentChecks.Table t) =>
        Render.Html<OpTvView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.S });

    private static string Phone(OnePercentChecks.Table t, int i) =>
        Render.Html<OpPlayerView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.S, ["Token"] = t.P[i], ["PlayerId"] = t.S.Players[i].Id });

    private static string Emcee(OnePercentChecks.Table t) =>
        Render.Html<OpEmceeView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.S, ["Token"] = t.Emcee });

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("1% Club screens");

        run("1%: neither the question nor the answer is on the TV or a phone before it's put up", () =>
        {
            var t = new OnePercentChecks.Table();
            foreach (var html in new[] { Tv(t), Phone(t, 0) })
                Check.True(!Render.Has(html, "Q90-1") && !Render.Has(html, "Zqyes"), "nothing to peek at");
            Check.True(Render.Has(Emcee(t), "Q90-1") && Render.Has(Emcee(t), "Zqyes"), "the emcee has both");
        });

        run("1%: the answer reaches the TV and phones only at the reveal", () =>
        {
            var t = new OnePercentChecks.Table();
            t.Answer(false, true, true);
            Check.True(Render.Has(Tv(t), "Q90-1") && !Render.Has(Tv(t), "Zqyes"), "checking: question only");
            Check.True(!Render.Has(Phone(t, 0), "Zqyes") && !Render.Has(Phone(t, 0), "Because."), "the player who missed can't see it");
            Check.True(Render.Has(Emcee(t), "1 will go out."), "the emcee is told what the reveal will do");
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.True(Render.Has(Tv(t), "Zqyes") && Render.Has(Tv(t), "Out: Player 1"), "answer and who's out");
            Check.True(Render.Has(Phone(t, 0), "NOT THIS TIME") && Render.Has(Phone(t, 1), "CORRECT"), "each phone's verdict");
        });

        run("1%: between questions the TV is the stage, with a numbered light for everyone", () =>
        {
            var t = new OnePercentChecks.Table();
            Check.Equal(3, Render.Count(Tv(t), "op-seat in"), "all lit");
            t.Question(true, false, true);
            var html = Tv(t);
            Check.True(Render.Count(html, "op-seat in") == 2 && Render.Has(html, "op-seat out dropped"), "one light going out");
            Check.True(Render.Has(Phone(t, 1), "Your light is out."), "their phone says so");
        });

        run("1%: a crowd is spread over the tiers and stays on the stage", () =>
        {
            foreach (var n in new[] { 1, 2, 12, 13, 28, 29, 48, 100 })
            {
                var places = OpStageLayout.Positions(n);
                Check.Equal(n, places.Count, $"{n} seats");
                Check.True(places.All(p => p.X is > 2 and < 98 && p.Y is > 2 and < 98), $"{n} players fit");
                Check.Equal(n, places.Distinct().Count(), $"{n} players don't share a seat");
            }
        });

        run("1%: the 1% question stays hidden while the finalists choose", () =>
        {
            var t = new OnePercentChecks.Table();
            t.ClimbTo(OnePercentRules.FinalStep, true, true, false);
            Check.True(!Render.Has(Tv(t), "Q1-1") && !Render.Has(Phone(t, 0), "Q1-1"), "not shown yet");
            Check.True(Render.Has(Phone(t, 0), "Play the 1% for the pot"), "a finalist chooses");
            Check.True(!Render.Has(Phone(t, 2), "Play the 1% for the pot"), "a knocked out player doesn't");
        });
    }
}
