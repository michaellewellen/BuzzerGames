using BuzzerGames.Core.Nertz;
using BuzzerGames.Web;
using BuzzerGames.Web.Components.Nertz;

/// <summary>What each Nertz screen may show. The TV shows only the middle and the scores; a phone shows only its own layout.</summary>
static class NertzWebChecks
{
    private static string Tv(NertzTable t) => Render.Html<NertzTvView>(new() { ["Snapshot"] = t.S });

    private static string Phone(NertzTable t, int i) =>
        Render.Html<NertzPlayerView>(new()
        {
            ["Game"] = t.Game,
            ["Snapshot"] = t.S,
            ["Hand"] = t.H(i),
            ["Token"] = t.Tokens[i],
            ["PlayerId"] = t.Ids[i]
        });

    private static string WwwRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "BuzzerGames.Web", "wwwroot", "app.css"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? ".", "src", "BuzzerGames.Web", "wwwroot");
    }

    private static NertzTable Table(int players = 3, bool start = true, bool go = true) => new(players, start: start, go: go, deckFor: NertzDecks.Decks(new()
    {
        [0] = (["6C", "AH"], ["2C", "3C", "4C", "5C"]),
        [1] = (["QD", "JD"], ["KD", "9D", "10D", "8D"]),
    }));

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Nertz screens");

        run("Nertz: the TV's lobby shows a QR code, the room code and who has joined", () =>
        {
            var t = Table(start: false);
            var html = Tv(t);
            Check.True(Render.Has(html, "id=\"qr-TEST\""), "a place for the QR code");
            Check.True(Render.Has(html, "TEST"), "the room code");
            foreach (var name in new[] { "P0", "P1", "P2" }) Check.True(Render.Has(html, name), name + " on the board");
            Check.Equal(0, Render.Count(html, "<img"), "no cards yet");
        });

        run("Nertz: the TV shows only the middle: no card until something is played, then just the top card of each pile in its owner's color", () =>
        {
            var t = Table();
            var before = Tv(t);
            Check.Equal(0, Render.Count(before, "<img"), "an empty middle shows no cards");
            Check.True(!Render.Has(before, "2C.png") && !Render.Has(before, "KD.png"), "nobody's own cards are on the TV");

            Check.Ok(t.CenterNertz(0));   // A♥
            var html = Tv(t);
            Check.Equal(1, Render.Count(html, "<img"), "one pile, one card");
            Check.True(Render.Has(html, "/cards/AH.png"), "the ace of hearts");
            Check.True(Render.Has(html, "--c:" + NertzUi.Hex(t.H(0).Color)), "framed in P0's color");

            Check.Fails(t.CenterWork(0, 0), "2♣ with no clubs pile");   // nothing changes
            Check.Equal(1, Render.Count(Tv(t), "<img"), "still one pile");
        });

        run("Nertz: the TV's side shows each player's Nertz pile count, cards played and total, closest to out first", () =>
        {
            var t = Table();
            Check.Ok(t.CenterNertz(0));   // P0: 12 left, 1 played
            var html = Tv(t);
            Check.True(Render.Has(html, ">12<"), "P0 has 12 left");
            Check.True(Render.Shows(html, "+1"), "one card played");
            Check.True(html.IndexOf("P0", StringComparison.Ordinal) < html.IndexOf("P1", StringComparison.Ordinal), "the player with the fewest left is listed first");
        });

        run("Nertz: a phone shows its own layout and nobody else's, with only counts for the Nertz pile and the stream", () =>
        {
            var t = Table();
            var mine = Phone(t, 0);
            foreach (var card in new[] { "2C", "3C", "4C", "5C", "AH" }) Check.True(Render.Has(mine, $"/cards/{card}.png"), card + " is showing");
            Check.True(!Render.Has(mine, "/cards/6C.png"), "the card under the Nertz top stays hidden");
            Check.True(!Render.Has(mine, "/cards/KD.png"), "P1's king isn't on P0's phone");
            Check.True(!Render.Has(mine, "/cards/QD.png"), "P1's nertz top isn't either");
            Check.True(Render.Has(mine, ">13<"), "13 in the Nertz pile");
            Check.True(Render.Has(mine, ">35<"), "35 in the stream");
            Check.Equal(6, Render.Count(mine, "<img"), "four work piles, the Nertz top, and the back of the stream");
            var theirs = Phone(t, 1);
            Check.True(Render.Has(theirs, "/cards/KD.png") && Render.Has(theirs, "/cards/JD.png"), "P1 sees their own");
            Check.True(!Render.Has(theirs, "/cards/2C.png"), "and not P0's");
        });

        run("Nertz: a phone shows the cards it has turned over, and the pile it picked up", () =>
        {
            var t = Table();
            Check.Ok(t.Flip(0));
            var waste = t.H(0).WasteTop!.Value;
            var html = Phone(t, 0);
            Check.True(Render.Has(html, $"/cards/{waste.Code}.png"), "the top turned card is showing");
            Check.Equal(7, Render.Count(html, "<img"), "five, the turned card and the back of the stream");
            Check.True(Render.Has(html, ">32<"), "32 left in the stream");
        });

        run("Nertz: during the countdown both screens show it, and the phone's cards are visible but not playable", () =>
        {
            var t = Table(go: false);
            var tv = Tv(t);
            var phone = Phone(t, 0);
            foreach (var html in new[] { tv, phone })
            {
                Check.True(Render.Has(html, "get ready") || Render.Has(html, "Get ready"), "get ready");
                Check.True(Render.Has(html, "data-clock-ms=\"" + t.S.GoInMs + "\""), "a clock for the number to count down");
            }
            Check.True(Render.Has(phone, "/cards/2C.png"), "the layout can be studied");
            t.Go();
            Check.True(!Render.Has(Phone(t, 0), "Get ready"), "the countdown is gone");
            Check.True(Render.Has(Phone(t, 0), "GO!"), "GO!");
        });

        run("Nertz: when someone goes out, the TV and every phone show who and the scores, and anyone can deal the next round", () =>
        {
            var t = new NertzTable(3, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            for (var i = 0; i < 13; i++) Check.Ok(t.CenterNertz(0));
            var tv = Tv(t);
            Check.True(Render.Has(tv, "P0") && Render.Has(tv, "called"), "P0 called Nertz");
            Check.True(Render.Shows(tv, "+13") && Render.Shows(tv, "-26"), "the round's points");
            var phone = Phone(t, 2);
            Check.True(Render.Has(phone, "called NERTZ!"), "the phone says so");
            Check.True(Render.Has(phone, "Deal the next round"), "a button to deal the next round");
            Check.True(!Render.Has(phone, "nz-work"), "no layout to play");
        });

        run("Nertz: a stuck round and a won game each say so", () =>
        {
            var t = new NertzTable(2, start: true, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));
            Check.True(Render.Has(Tv(t), "The table is stuck"), "stuck");

            var u = new NertzTable(2, start: false, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            Check.Ok(u.Game.SetTargetScore(u.Tokens[0], 10));
            Check.Ok(u.Begin());
            u.Go();
            for (var i = 0; i < 13; i++) Check.Ok(u.CenterNertz(0));
            Check.True(Render.Has(Tv(u), "P0 wins!"), "the TV names the winner");
            Check.True(Render.Has(Phone(u, 1), "Play again"), "a button to play again");
        });

        run("Nertz: a stuck vote shows on the phone and the TV", () =>
        {
            var t = Table();
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));
            Check.True(Render.Shows(Phone(t, 1), "Stuck ✓"), "the voter's button");
            Check.True(Render.Has(Phone(t, 0), "1 of 2"), "everyone sees the count");
            Check.True(Render.Has(Tv(t), "stuck 1 of 2"), "the TV shows it too");
        });

        run("Nertz: the lobby on a phone shows the target score choices and a deal button", () =>
        {
            var t = Table(start: false);
            var html = Phone(t, 0);
            foreach (var target in new[] { "50", "100", "150", "200" }) Check.True(Render.Has(html, $">{target}<"), "target " + target);
            Check.True(Render.Has(html, "Deal the cards"), "the deal button");
            Check.True(Render.Has(html, "Navy"), "your deck's color is named");
        });

        run("Nertz: the lobby offers the table, backs and cards; the choice carries to the TV and to the cards shown", () =>
        {
            var t = Table(start: false);
            var phone = Phone(t, 0);
            foreach (var name in NertzUi.TableNames.Concat(NertzUi.FaceNames)) Check.True(Render.Has(phone, ">" + name + "<"), name + " on offer");
            Check.True(Render.Has(Phone(t, 0), "nz-t-0"), "the plain look to begin with");
            Check.Ok(t.Game.SetLook(t.Tokens[1], 3, 1));
            var tv = Tv(t);
            Check.True(Render.Has(tv, "nz-t-3"), "the TV takes the table");
            Check.True(Render.Has(tv, "Burgundy table") && Render.Has(tv, "Four-color cards"), "the TV says what was picked");
            Check.True(Render.Has(Phone(t, 0), "nz-t-3"), "so does every phone");
            Check.Ok(t.Begin());
            t.Go();
            Check.Ok(t.CenterNertz(0));   // A♥
            Check.True(Render.Has(Tv(t), "/cards4/AH.png"), "the middle uses the four-color pictures");
            Check.True(Render.Has(Phone(t, 0), "/cards4/2C.png") && !Render.Has(Phone(t, 0), "/cards/2C.png"), "and so does a phone");
        });

        run("Nertz: the lobby shows the twelve decks, marks the ones taken with the owner's name, and a pick changes the deck on the phone and the board", () =>
        {
            var t = Table(start: false);
            var html = Phone(t, 0);
            Check.Equal(12, Render.Count(html, "<button class=\"nz-deck "), "twelve decks to choose from");
            Check.True(Render.Has(html, "/backs/0.png") && Render.Has(html, "/backs/11.png"), "each with its own back");
            Check.True(Render.Has(html, ">P1<") && Render.Has(html, ">P2<"), "taken decks carry the name of who has them");
            Check.Equal(2, Render.Count(html, " taken\""), "and are dimmed");
            Check.Equal(1, Render.Count(html, "nz-deck mine"), "your own is marked");
            Check.Ok(t.Game.ChooseDeck(t.Tokens[0], 8));
            Check.True(System.Text.RegularExpressions.Regex.IsMatch(Phone(t, 0), "nz-deck mine\\s*\"\\s+style=\"--c:" + NertzUi.Hex(8)), "the new pick is marked");
            Check.True(Render.Has(Tv(t), "--c:" + NertzUi.Hex(8)), "and the board's chip follows");
        });

        run("Nertz: during play, backs show the player's own deck back and the face frames take its color", () =>
        {
            var t = Table();
            Check.True(Render.Has(Phone(t, 0), "/backs/0.png"), "P0's stream shows deck 1's back");
            Check.True(Render.Has(Phone(t, 1), "/backs/1.png") && !Render.Has(Phone(t, 1), "/backs/0.png"), "P1's shows deck 2's");
        });

        run("Nertz: the score sheet stars each round's best score, crowns the leader and keeps every round", () =>
        {
            var t = new NertzTable(3, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            for (var i = 0; i < 13; i++) Check.Ok(t.CenterNertz(0));
            var tv = Tv(t);
            Check.True(Render.Has(tv, ">R1<"), "a column for round 1");
            Check.True(Render.Has(tv, "nz-crown"), "the leader wears the crown");
            Check.Equal(1, Render.Count(tv, "nz-cell won"), "one round winner this round");
            Check.True(Render.Has(tv, "nz-star"), "starred");
            Check.Ok(t.Game.NextRound(t.Tokens[1]));
            t.Go();
            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));   // two of three ends the round
            var after = Tv(t);
            Check.True(Render.Has(after, ">R1<") && Render.Has(after, ">R2<"), "both rounds are on the sheet");
            var phone = Phone(t, 1);
            Check.True(Render.Has(phone, "nz-sheet compact"), "the phone has the compact sheet");
            Check.True(Render.Has(phone, ">R2<"), "with the rounds so far");
        });

        run("Nertz: the lobby is two steps: pick a deck, then deal once everyone has, on the phones and on the board", () =>
        {
            var t = Table(start: false);
            var phone = Phone(t, 0);
            Check.True(Render.Has(phone, "Step 1") && Render.Has(phone, "Step 2"), "both steps are laid out");
            Check.True(Render.Shows(phone, "Keep Deck 1 · Red"), "a button to keep the deck you were given");
            Check.True(Render.Has(phone, "Waiting for P0, P1, P2 to pick a deck."), "the phone says who is being waited for");
            Check.True(Render.Has(phone, "btn btn-start btn-wide\" disabled"), "and the deal button is not available yet");
            Check.True(Render.Shows(Tv(t), "Everyone picks a deck, then anyone can deal.") && Render.Shows(Tv(t), "picking a deck…"), "the board shows the same");
            Check.Ok(t.Game.ChooseDeck(t.Tokens[0], 4));
            Check.Ok(t.Game.SetDeckReady(t.Tokens[1], true));
            Check.True(Render.Has(Phone(t, 2), "Waiting for P2 to pick a deck."), "it narrows as people settle");
            Check.True(Render.Shows(Phone(t, 0), "is yours · tap to change"), "a settled player can change their mind");
            Check.Ok(t.Game.SetDeckReady(t.Tokens[2], true));
            foreach (var i in new[] { 0, 1, 2 })
            {
                var p = Phone(t, i);
                Check.True(!Render.Has(p, "btn btn-start btn-wide\" disabled"), "the deal button is open on every phone");
                Check.True(Render.Has(p, "Everyone is ready."), "and says so");
            }
            Check.True(Render.Has(Tv(t), "Everyone is ready. Deal from any phone."), "the board too");
        });

        run("Nertz: all 52 card pictures are there, and the home page has a Nertz tile with a picture", () =>
        {
            var missing = new List<string>();
            foreach (var folder in new[] { "cards", "cards4" })
                foreach (var suit in Enum.GetValues<NertzSuit>())
                    for (var rank = 1; rank <= 13; rank++)
                        if (!File.Exists(Path.Combine(WwwRoot(), folder, new NertzCard(0, suit, rank).Code + ".png"))) missing.Add(folder + "/" + new NertzCard(0, suit, rank).Code);
            Check.True(missing.Count == 0, "missing card pictures: " + string.Join(", ", missing));

            var tile = BuzzerGames.Web.Games.GameCatalog.All.Single(g => g.Name == "Nertz");
            Check.True(tile.IsPlayable, "playable");
            Check.Equal("/nertz", tile.Url, "address");
            Check.True(tile.Logo is not null && File.Exists(Path.Combine(WwwRoot(), "images", "games", tile.Logo)), "its picture is in the games folder");
        });

        run("Nertz: all 16 deck colors are different, and every name has a color", () =>
        {
            for (var d = 0; d < NertzUi.Colors.Length; d++) Check.True(File.Exists(Path.Combine(WwwRoot(), "backs", d + ".png")), "a back for deck " + d);
            Check.Equal(NertzGame.MaxPlayers, NertzUi.Colors.Distinct().Count(), "16 different colors");
            Check.Equal(NertzUi.Colors.Length, NertzUi.ColorNames.Distinct().Count(), "16 different names");
            Check.Equal(NertzUi.Colors[3], NertzUi.Hex(3 + 16), "colors wrap round");
        });
    }
}
