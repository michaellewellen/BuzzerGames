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
