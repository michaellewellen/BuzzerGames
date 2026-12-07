using BuzzerGames.Core.AmericaSays;
using BuzzerGames.Web.Components.AmericaSays;

/// <summary>What each America Says screen may show. The TV must never put a hidden answer in the page.</summary>
static class AmericaSaysWebChecks
{
    private static string Tv(AmericaSaysGame game) =>
        Render.Html<AmsTvView>(new() { ["Game"] = game, ["Snapshot"] = game.Snapshot() });

    private static string Emcee(AmericaSaysChecks.Table t) =>
        Render.Html<AmsEmceeView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.Game.Snapshot(), ["Token"] = t.Emcee });

    /// <summary>Set AMS_DUMP_DIR and the screens drawn here are saved as pages, to look at in a browser.</summary>
    private static void Dump(string name, string html)
    {
        var dir = Environment.GetEnvironmentVariable("AMS_DUMP_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".html"),
            "<!doctype html><html><head><meta charset=utf-8><meta name=viewport content='width=device-width'><link rel=stylesheet href=app.css></head><body>" + html + "</body></html>");
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("America Says screens");

        run("america says tv: before the clock starts, neither the question nor an answer is in the page", () =>
        {
            var t = new AmericaSaysChecks.Table();
            var html = Tv(t.Game);
            Check.True(!Render.Has(html, "Question 1") && !Render.Has(html, "Xv1"), "nothing to peek at");
        });

        run("america says tv: a hidden answer is only its first letters; a found one is spelled out", () =>
        {
            var t = new AmericaSaysChecks.Table();
            t.Go();
            t.Tap(1);
            var html = Tv(t.Game);
            Dump("tv-play", html);
            Check.True(Render.Has(html, "Question 1"), "the question");
            Check.True(Render.Has(html, "Zq1 Xv2"), "the found answer");
            Check.True(!Render.Has(html, "Xv1") && !Render.Has(html, "Xv7"), "the hidden ones are not in the page");
            Check.Equal(12, Render.Count(html, "class=\"as-hint\""), "six hidden two-word answers, a letter and line for each word");
            Check.True(Render.Has(html, "PLAYER 1"), "whose turn");
            Dump("emcee-play", Emcee(t));
        });

        run("america says emcee: sees every answer", () =>
        {
            var t = new AmericaSaysChecks.Table();
            var html = Emcee(t);
            Check.True(Render.Has(html, "Zq1 Xv1") && Render.Has(html, "Zq1 Xv7"), "all seven");
            Check.True(Render.Has(html, "Start the game") && !Render.Has(html, "START THE CLOCK"), "the start button, no clock yet");
            t.Game.ShowPuzzle(t.Emcee);
            Check.True(Render.Has(Emcee(t), "START THE CLOCK"), "then the clock button");
        });

        run("america says tv: the tiebreaker and bonus hide what they should", () =>
        {
            var t = new AmericaSaysChecks.Table();
            t.MainGame(2, 2);
            Check.True(!Render.Has(Tv(t.Game), "Question 7"), "tiebreaker not shown yet");
            t.Game.ShowTiebreaker(t.Emcee);
            var tie = Tv(t.Game);
            Check.True(Render.Has(tie, "Question 7") && !Render.Has(tie, "Xv1"), "question and first letter only");
            t.Game.Buzz(0);
            t.Game.JudgeTiebreaker(t.Emcee, true);
            t.Go(); t.Tap(0); t.Go(); t.Tap(0); t.Tap(1); t.Go(); t.Tap(0);
            var bonus = Tv(t.Game);
            Dump("tv-bonus", bonus);
            Check.True(Render.Has(bonus, "BONUS ROUND") && !Render.Has(bonus, "Xv2"), "hidden answers stay hidden");
        });

        run("america says home: the picker has a playable tile", () =>
        {
            var tile = BuzzerGames.Web.Games.GameCatalog.All.Single(g => g.Name == "America Says");
            Check.True(tile.IsPlayable && tile.Url == "/america-says", "playable, at /america-says");
        });
    }
}
