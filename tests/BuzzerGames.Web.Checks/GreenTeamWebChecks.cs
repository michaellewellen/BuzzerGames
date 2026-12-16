using BuzzerGames.Core.GreenTeam;
using BuzzerGames.Web.Components.GreenTeam;

/// <summary>What the Green Team screens show: a phone in its team's colour with only its own answer, and the TV with the reveal.</summary>
static class GreenTeamWebChecks
{
    static GreenTeamGame Game(out List<Guid> tokens, int players = 3)
    {
        var g = new GreenTeamGame("TEST", new Random(5));
        tokens = [];
        for (var i = 0; i < players; i++) tokens.Add(g.JoinPlayer($"Pal{i}").Token);
        return g;
    }

    static Dictionary<string, object?> PhoneArgs(GreenTeamGame g, Guid token) =>
        new() { ["Game"] = g, ["Snapshot"] = g.Snapshot(), ["Hand"] = g.Hand(token)!, ["Token"] = token, ["PlayerId"] = g.GetSeat(token).PlayerId ?? Guid.Empty };

    static void Answer(GreenTeamGame g, Guid token, int i)
    {
        if (g.Snapshot().Card!.Kind == GtKind.FillIn) g.AnswerWord(token, i == 2 ? "other" : "same");
        else g.AnswerChoice(token, i == 2 ? 1 : 0);
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Green Team screens");

        run("Green Team phone: the lobby needs three players to start", () =>
        {
            var two = Game(out var t2, 2);
            var html = Render.Html<GreenTeamPlayerView>(PhoneArgs(two, t2[0]));
            Check.True(Render.Has(html, "gt-orange") && Render.Has(html, "disabled") && Render.Shows(html, "at least 3 players"), "orange, and Start is disabled");
            var three = Game(out var t3, 3);
            html = Render.Html<GreenTeamPlayerView>(PhoneArgs(three, t3[0]));
            Check.True(Render.Has(html, "Start the game") && !Render.Shows(html, "at least 3 players"), "three can start");
        });

        run("Green Team phone: a question shows its options, and your own pick but nobody else's", () =>
        {
            var g = Game(out var t);
            g.Start(t[0]);
            var card = g.Snapshot().Card!;
            var html = Render.Html<GreenTeamPlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Shows(html, card.Prompt.Replace("“", "").Replace("”", "").Split('?')[0].Split('_')[0].Trim()) || Render.Has(html, "gt-prompt"), "the question");
            if (card.Kind == GtKind.FillIn) Check.True(Render.Has(html, "gt-word") && Render.Shows(html, "No spaces"), "a word box with the one-word rule");
            else Check.Equal(card.Options.Count, Render.Count(html, "class=\"gt-opt "), "a button for each option");
            Answer(g, t[0], 0);
            html = Render.Html<GreenTeamPlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Shows(html, "Locked in") && Render.Shows(html, "1 of 3 have answered"), "locked in, and the count");
            Check.True(!Render.Has(html, "Show answers"), "no Show answers until everyone is done");
            Answer(g, t[1], 1); Answer(g, t[2], 2);
            html = Render.Html<GreenTeamPlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Has(html, "Show answers"), "now there is");
        });

        run("Green Team phone: after the reveal the phone turns Green for the majority and says why", () =>
        {
            var g = Game(out var t);
            g.Start(t[0]);
            foreach (var i in new[] { 0, 1, 2 }) Answer(g, t[i], i);
            g.Reveal(t[0], 1);
            var winner = Render.Html<GreenTeamPlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Has(winner, "gt-green") && Render.Shows(winner, "majority") && Render.Shows(winner, "join the Green Team"), "the winner joins Green");
            var loner = Render.Html<GreenTeamPlayerView>(PhoneArgs(g, t[2]));
            Check.True(Render.Has(loner, "gt-orange") && Render.Shows(loner, "Not with the majority"), "the odd one out stays Orange");
            Check.True(Render.Shows(winner, "Next question"), "and anyone can go on");
        });

        run("Green Team TV: the question and who has answered, with no answers shown", () =>
        {
            var g = Game(out var t);
            var lobby = Render.Html<GreenTeamTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Has(lobby, "qr-TEST") && Render.Shows(lobby, "Green Team"), "the join code");
            g.Start(t[0]);
            Answer(g, t[0], 0);
            var tv = Render.Html<GreenTeamTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Shows(tv, "Card 1 of 15") && Render.Shows(tv, "1 of 3 answered") && Render.Shows(tv, "Pal0 ✓"), "the card, the count and the tick");
            Check.True(!Render.Has(tv, "gt-bar-row"), "no tally yet");
        });

        run("Green Team TV: the reveal shows every answer with its voters and lights up the winner", () =>
        {
            var g = Game(out var t);
            g.Start(t[0]);
            foreach (var i in new[] { 0, 1, 2 }) Answer(g, t[i], i);
            g.Reveal(t[0], 1);
            var tv = Render.Html<GreenTeamTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Shows(tv, "THE MAJORITY SAID"), "the majority is announced");
            Check.Equal(2, Render.Count(tv, "class=\"gt-ans gt-green"), "the two majority players are green");
            Check.Equal(1, Render.Count(tv, "class=\"gt-ans gt-orange"), "the odd one out is orange");
            Check.True(Render.Has(tv, "gt-green") && Render.Shows(tv, "+1"), "the Green Team gets its first points");
        });

        run("Green Team TV: a tie is announced as a Green Team win", () =>
        {
            var g = Game(out var t, 4);
            g.Start(t[0]);
            var fill = g.Snapshot().Card!.Kind == GtKind.FillIn;
            for (var i = 0; i < 4; i++) { if (fill) g.AnswerWord(t[i], i % 2 == 0 ? "aaa" : "bbb"); else g.AnswerChoice(t[i], i % 2); }
            g.Reveal(t[0], 1);
            var tv = Render.Html<GreenTeamTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Shows(tv, "IT'S A TIE") && Render.Has(tv, "tie"), "the tie banner");
            Check.Equal(4, Render.Count(tv, "class=\"gt-ans gt-orange"), "in a tie everyone stays Orange on the first card, each answer shown");
        });
    }
}
