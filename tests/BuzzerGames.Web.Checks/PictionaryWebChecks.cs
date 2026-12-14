using BuzzerGames.Core.Pictionary;
using BuzzerGames.Web.Components.Pictionary;

/// <summary>What each Pictionary screen may show. The word stays with the drawer (and the emcee); the TV shows the board and nothing else.</summary>
static class PictionaryWebChecks
{
    private static string Tv(PictTable t) => Render.Html<PictTvView>(new() { ["Snapshot"] = t.S });

    private static string Phone(PictTable t, string name) =>
        Render.Html<PictPlayerView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.S, ["Token"] = t.Tokens[name], ["PlayerId"] = t.Game.GetSeat(t.Tokens[name]).PlayerId!.Value });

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

        run("Pictionary: the word is on the drawer's phone and the judging team's, never on the TV or a teammate's phone", () =>
        {
            var t = new PictTable();
            t.PlayUntil(s => !s.AllPlay && s.Category == PictCategory.Object);
            var team = t.S.ActiveTeam;
            var mine = t.DrawerName(team);
            Check.Ok(t.Game.Ready(t.Tokens[mine]));
            var word = t.Game.WordFor(t.Tokens[mine])!.Word;
            Check.Equal(PictPhase.Drawing, t.S.Phase, "drawing");
            Check.True(Render.Has(Phone(t, mine), word), "the drawer sees it");
            Check.True(!Render.Has(Tv(t), word), "not on the TV");
            string TeamOf(string n) => t.S.Players.First(p => p.Name == n).Team.ToString();
            var guesser = t.Names.Values.First(n => n != mine && TeamOf(n) == team.ToString());
            Check.True(!Render.Has(Phone(t, guesser), word), "not on a teammate's phone");
            Check.True(!Render.Has(Phone(t, guesser), "got it!"), "a teammate has nothing to tap");
            var judges = t.Names.Values.Where(n => TeamOf(n) != team.ToString()).ToList();
            Check.True(judges.All(n => Render.Has(Phone(t, n), word) && Render.Has(Phone(t, n), "got it!")), "every judge sees the word and the button");
        });

        run("Pictionary: in an all play nobody but the drawers sees the word, and each team gets a button for the other", () =>
        {
            var t = new PictTable();
            t.PlayUntil(s => s.AllPlay);
            t.BothReady();
            var word = t.Game.WordFor(t.DrawerToken(0))!.Word;
            Check.True(!Render.Has(Tv(t), word), "not on the TV");
            foreach (var n in t.Names.Values)
            {
                var html = Phone(t, n);
                var isDrawer = t.S.Drawers.Any(d => t.Names[d.PlayerId] == n);
                Check.Equal(isDrawer, Render.Has(html, word), $"{n}: only drawers see the word");
                Check.True(Render.Has(html, "got it!"), $"{n}: every player has a button");
            }
        });

        run("Pictionary: the whole card shows, with diamonds; its words only to the drawer and judges", () =>
        {
            var t = new PictTable(seed: 3);
            t.PlayUntil(s => !s.AllPlay);
            t.BothReady();
            var team = t.S.ActiveTeam;
            var card = t.Game.CardFor(t.DrawerToken(team))!;
            Check.Equal(5, card.Words.Count, "five words");
            Check.Equal(5, Render.Count(Tv(t), "pt-card-row"), "five rows on the TV");
            Check.Equal(t.S.CardDiamonds!.Count(d => d), Render.Count(Tv(t), "pt-card-diamond"), "the TV shows the diamonds");
            var other = card.Words.First(w => w != t.Game.WordFor(t.DrawerToken(team))!.Word);
            Check.True(!Render.Has(Tv(t), other), "but not the words");
            Check.True(Render.Has(Phone(t, t.DrawerName(team)), other), "the drawer sees every word");
            var mate = t.Tokens.Values.First(tok => tok != t.DrawerToken(team) && t.Game.GetSeat(tok).PlayerId is { } id && t.S.Players.First(p => p.Id == id).Team == team);
            Check.True(t.Game.CardFor(mate) is null, "a guesser doesn't get the words");
            Check.True(t.Game.CardFor(t.AnyOn(1 - team)) is not null, "a judge does");
        });

        run("Pictionary: a roll shows on the TV and the lobby shows the teams", () =>
        {
            var t = new PictTable(start: false);
            var lobby = Tv(t);
            Check.True(Render.Has(lobby, "Ann") && Render.Has(lobby, "Fay"), "players listed by team");
            Check.True(Render.Has(Phone(t, "Ann"), "Pick your team"), "phone offers teams");
            Check.Ok(t.Game.Start(t.Host));
            t.PlayUntil(s => s.Phase == PictPhase.Ready);
            Check.Ok(t.Game.StartRound(t.Host));
            t.Win(t.S.ActiveTeam);
            Check.Equal(PictPhase.Roll, t.S.Phase, "roll");
            Check.True(Render.Has(Tv(t), "is rolling the die"), "TV waits for the roll");
            Check.Ok(t.Game.RollDie(t.AnyOn(t.S.WinnerTeam)));
            Check.True(Render.Has(Tv(t), "square"), "TV announces the move");
        });
    }
}
