using BuzzerGames.Core.Yahtzee;
using BuzzerGames.Web.Components.Yahtzee;

/// <summary>What the Yahtzee screens show: the phone's cup and score picker, the TV's table, and the score card.</summary>
static class YahtzeeWebChecks
{
    static YahtzeeGame Game(out List<Guid> tokens, int players = 2)
    {
        var rolls = new Queue<int>();
        foreach (var d in new[] { 2, 2, 3, 4, 6 }) rolls.Enqueue(d);
        var g = new YahtzeeGame("TEST", new Random(3), () => rolls.Count > 0 ? rolls.Dequeue() : 1);
        tokens = [];
        for (var i = 0; i < players; i++) tokens.Add(g.JoinPlayer(i == 0 ? "Mike" : $"Pal{i}").Token);
        return g;
    }

    static Dictionary<string, object?> PhoneArgs(YahtzeeGame g, Guid token) =>
        new() { ["Game"] = g, ["Snapshot"] = g.Snapshot(), ["Hand"] = g.Hand(token)!, ["Token"] = token, ["PlayerId"] = g.GetSeat(token).PlayerId ?? Guid.Empty };

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Yahtzee screens");

        run("Yahtzee phone: the lobby lists the players and offers a start", () =>
        {
            var g = Game(out var t);
            var html = Render.Html<YahtzeePlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Has(html, "Pal1") && Render.Has(html, "Start Yahtzee"), "roster and Start button");
        });

        run("Yahtzee phone: on your turn the cup says YAHTZEE and you may roll; the other player just waits", () =>
        {
            var g = Game(out var t);
            g.Start(t[0]);
            var mine = Render.Html<YahtzeePlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Has(mine, "Yahtzee") && Render.Has(mine, "yz-cup") && Render.Has(mine, "Just roll"), "the cup and fallback roll");
            var other = Render.Html<YahtzeePlayerView>(PhoneArgs(g, t[1]));
            Check.True(!Render.Has(other, "yz-cup") && Render.Has(other, "Mike"), "no cup for someone waiting, and it names who is throwing");
        });

        run("Yahtzee phone: after a roll the score boxes show what each would score", () =>
        {
            var g = Game(out var t);
            g.Start(t[0]);
            g.Roll(t[0]);
            var html = Render.Html<YahtzeePlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Has(html, "Choose a box") && Render.Has(html, "Large Straight") && Render.Has(html, "Twos"), "the score picker");
            Check.Equal(13, Render.Count(html, "class=\"yz-box "), "thirteen boxes");
        });

        run("Yahtzee TV: lobby shows the QR, then the table shows the card and whose turn it is", () =>
        {
            var g = Game(out var t);
            var lobby = Render.Html<YahtzeeTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Has(lobby, "qr-TEST") && Render.Has(lobby, "Yahtzee"), "the join code");
            g.Start(t[0]);
            var play = Render.Html<YahtzeeTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Has(play, "yz-stage") && Render.Has(play, "yz-card") && Render.Has(play, "shake your phone"), "dice tray, score card, and the prompt");
        });

        run("Yahtzee score card: a row per box, bonus and totals, a column per player", () =>
        {
            var g = Game(out var t, 3);
            g.Start(t[0]);
            var html = Render.Html<YahtzeeScoreCard>(new() { ["Snapshot"] = g.Snapshot() });
            foreach (var word in new[] { "Aces", "Sixes", "Full House", "Chance", "Bonus Yahtzee(s)", "Grand Total", "Pal2" }) Check.True(Render.Has(html, word), word);
        });

        run("Triple Yahtzee: the lobby offers single or triple and both screens show the choice on both screens", () =>
        {
            var g = Game(out var t);
            var phone = Render.Html<YahtzeePlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Has(phone, "Triple") && Render.Has(phone, "Start Yahtzee"), "the phone lobby offers a choice");
            g.SetMode(t[0], YzMode.Triple);
            phone = Render.Html<YahtzeePlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Has(phone, "Start Triple Yahtzee"), "and the Start button says Triple");
            var tv = Render.Html<YahtzeeTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Has(tv, "white") && Render.Has(tv, "blue ×2") , "the TV announces Triple");
        });

        run("Triple Yahtzee: the phone chooses a column, and the card shows white, blue and red", () =>
        {
            var g = Game(out var t);
            g.SetMode(t[0], YzMode.Triple);
            g.Start(t[0]);
            g.Roll(t[0]);
            var html = Render.Html<YahtzeePlayerView>(PhoneArgs(g, t[0]));
            Check.True(Render.Has(html, "yz-col-white") && Render.Has(html, "yz-col-blue") && Render.Has(html, "yz-col-red"), "three column buttons");
            Check.Equal(13, Render.Count(html, "class=\"yz-box "), "thirteen boxes for the chosen column");
            var tv = Render.Html<YahtzeeTvView>(new() { ["Snapshot"] = g.Snapshot() });
            Check.True(Render.Has(tv, "GRAND TOTAL") && Render.Has(tv, "Blue") && Render.Has(tv, "Red") && Render.Has(tv, "Round 1 of 39"), "the TV card");
            var single = Game(out var ts);
            single.Start(ts[0]);
            Check.True(!Render.Has(Render.Html<YahtzeeTvView>(new() { ["Snapshot"] = single.Snapshot() }), "GRAND TOTAL"), "single keeps the single card");
        });
    }
}
