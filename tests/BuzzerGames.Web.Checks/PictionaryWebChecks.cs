using BuzzerGames.Core.Pictionary;
using BuzzerGames.Web.Components.Pictionary;

/// <summary>What each Pictionary screen may show. The word stays with the drawer (and the emcee); the TV shows the board and nothing else.</summary>
static class PictionaryWebChecks
{
    private static string Tv(PictTable t) => Render.Html<PictTvView>(new() { ["Snapshot"] = t.S });

    private static string Phone(PictTable t, string name) =>
        Render.Html<PictPlayerView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.S, ["Token"] = t.Tokens[name], ["PlayerId"] = t.Game.GetSeat(t.Tokens[name]).PlayerId!.Value });

    private static string Emcee(PictTable t) =>
        Render.Html<PictEmceeView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.S, ["Token"] = t.Emcee });

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Pictionary screens");

        run("Pictionary: the TV shows the board, 55 squares and two pawns, and no canvas", () =>
        {
            var t = new PictTable();
            var html = Tv(t);
            Check.Equal(55, Render.Count(html, "rx=\"10\""), "55 squares");
            Check.Equal(2, Render.Count(html, "<g class=\"pt-pawn"), "two pawns");
            Check.True(!Render.Has(html, "<canvas"), "no drawings on the TV");
            Check.True(Render.Has(html, "START") && Render.Has(html, "FINISH"), "start and finish");
        });

        run("Pictionary: the word is on the drawer's phone and the emcee's, never on the TV or a guesser's phone", () =>
        {
            var t = new PictTable();
            t.PlayUntil(s => !s.AllPlay && s.Category == PictCategory.Object);
            var mine = t.DrawerName(t.S.ActiveTeam);
            Check.Ok(t.Game.Ready(t.Tokens[mine]));
            var word = t.Game.WordFor(t.Tokens[mine])!.Word;
            Check.Equal(PictPhase.Drawing, t.S.Phase, "drawing");
            Check.True(Render.Has(Phone(t, mine), word), "the drawer sees it");
            Check.True(Render.Has(Emcee(t), word), "the emcee sees it");
            Check.True(!Render.Has(Tv(t), word), "not on the TV");
            var guesser = t.Names.Values.First(n => n != mine && t.S.Players.First(p => p.Id == t.Game.GetSeat(t.Tokens[n]).PlayerId).Team == t.S.ActiveTeam);
            Check.True(!Render.Has(Phone(t, guesser), word), "not on a teammate's phone");
            var rival = t.Names.Values.First(n => t.S.Players.First(p => p.Id == t.Game.GetSeat(t.Tokens[n]).PlayerId).Team != t.S.ActiveTeam);
            Check.True(!Render.Has(Phone(t, rival), word), "not on the other team's phone");
        });

        run("Pictionary: a roll shows on the TV and the lobby shows the teams", () =>
        {
            var t = new PictTable(start: false);
            var lobby = Tv(t);
            Check.True(Render.Has(lobby, "Ann") && Render.Has(lobby, "Fay"), "players listed by team");
            Check.True(Render.Has(Phone(t, "Ann"), "Pick your team"), "phone offers teams");
            Check.Ok(t.Game.Start(t.Emcee));
            t.PlayUntil(s => s.Phase == PictPhase.Ready);
            Check.Ok(t.Game.StartRound(t.Emcee));
            Check.Ok(t.Game.Award(t.Emcee, t.S.ActiveTeam));
            Check.Equal(PictPhase.Roll, t.S.Phase, "roll");
            Check.True(Render.Has(Tv(t), "is rolling the die"), "TV waits for the roll");
            Check.Ok(t.Game.RollDie(t.Emcee));
            Check.True(Render.Has(Tv(t), "square"), "TV announces the move");
        });
    }
}
