using BuzzerGames.Core.Jeopardy;
using BuzzerGames.Core.Nertz;

/// <summary>Decks for tests, laid out by hand: you say which cards you want where, and the rest follow in order.</summary>
static class NertzDecks
{
    public static NertzCard C(int owner, string code)
    {
        var suit = code[^1] switch { 'S' => NertzSuit.Spades, 'H' => NertzSuit.Hearts, 'D' => NertzSuit.Diamonds, _ => NertzSuit.Clubs };
        var r = code[..^1];
        var rank = r switch { "A" => 1, "J" => 11, "Q" => 12, "K" => 13, _ => int.Parse(r) };
        return new NertzCard(owner, suit, rank);
    }

    /// <summary>
    /// A whole deck. <paramref name="nertz"/> is the cards nearest the top of the Nertz pile, bottom to top (so the last one is the face-up card),
    /// and <paramref name="work"/> is the card that starts each of the four work piles. Everything else follows in order.
    /// </summary>
    public static IEnumerable<NertzCard> Deck(int owner, string[]? nertz = null, string[]? work = null, string? wasteTop = null)
    {
        var slots = new NertzCard?[52];
        if (wasteTop is not null) slots[49] = C(owner, wasteTop);   // the third card turned over by the first flip
        nertz ??= [];
        for (var i = 0; i < nertz.Length; i++) slots[NertzGame.NertzSize - nertz.Length + i] = C(owner, nertz[i]);
        if (work is not null)
            for (var i = 0; i < work.Length; i++) slots[NertzGame.NertzSize + i] = C(owner, work[i]);
        var used = slots.Where(c => c is not null).Select(c => c!.Value).ToHashSet();
        var rest = new Queue<NertzCard>(Enum.GetValues<NertzSuit>()
            .SelectMany(s => Enumerable.Range(1, 13).Select(r => new NertzCard(owner, s, r)))
            .Where(c => !used.Contains(c)));
        for (var i = 0; i < 52; i++) slots[i] ??= rest.Dequeue();
        return slots.Select(c => c!.Value).ToList();
    }

    public static Func<int, IEnumerable<NertzCard>> Decks(Dictionary<int, (string[]? nertz, string[]? work)> spec) =>
        color => spec.TryGetValue(color, out var s) ? Deck(color, s.nertz, s.work) : Deck(color);

    /// <summary>K♠ down to A♠: a Nertz pile that can be played straight out, A♠ first.</summary>
    public static readonly string[] SpadesOut = ["KS", "QS", "JS", "10S", "9S", "8S", "7S", "6S", "5S", "4S", "3S", "2S", "AS"];
}

/// <summary>A Nertz game with a fake clock, a player named P0, P1, ... each, and the countdown already over unless asked otherwise.</summary>
sealed class NertzTable
{
    public NertzGame Game { get; }
    public DateTime Now { get; private set; } = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
    public List<Guid> Tokens { get; } = [];
    public List<Guid> Ids { get; } = [];

    public NertzTable(int players = 3, int seed = 1, Func<int, IEnumerable<NertzCard>>? deckFor = null, bool start = true, bool go = true)
    {
        Game = new NertzGame("TEST", new Random(seed), () => Now, deckFor);
        for (var i = 0; i < players; i++)
        {
            var join = Game.JoinPlayer($"P{i}");
            Check.Ok(join);
            Tokens.Add(join.Token);
            Ids.Add(Game.GetSeat(join.Token).PlayerId!.Value);
        }
        if (start) Check.Ok(Begin());
        if (start && go) Go();
    }

    /// <summary>Everyone settles on the deck they were given, then the cards are dealt.</summary>
    public Result Begin()
    {
        foreach (var token in Tokens) Check.Ok(Game.SetDeckReady(token, true));
        return Game.Start(Tokens[0]);
    }

    public NertzSnapshot S => Game.Snapshot();
    public NertzHand H(int i) => Game.Hand(Tokens[i])!;

    /// <summary>The countdown finishes.</summary>
    public void Go()
    {
        Now = Now.AddMilliseconds(NertzGame.CountdownMs + 1);
        Game.Tick();
    }

    public Result Flip(int i) => Game.Flip(Tokens[i]);

    public Result Center(int i, NertzSource src) => Game.PlayToCenter(Tokens[i], src);

    public Result CenterNertz(int i) => Center(i, NertzSource.NertzTop(H(i).NertzTop!.Value));

    public Result CenterWork(int i, int pile)
    {
        var w = H(i).Work[pile];
        return Center(i, NertzSource.Work(pile, w.Count - 1, w[^1]));
    }

    public Result MoveNertz(int i, int toWork) => Game.Move(Tokens[i], NertzSource.NertzTop(H(i).NertzTop!.Value), toWork);

    public Result MoveWork(int i, int fromPile, int fromIndex, int toWork) =>
        Game.Move(Tokens[i], NertzSource.Work(fromPile, fromIndex, H(i).Work[fromPile][fromIndex]), toWork);

    public NertzPileInfo? PileOf(NertzSuit suit) => S.Piles.FirstOrDefault(p => p.Suit == suit);
}

static class NertzChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Nertz: the lobby and the deal");

        run("Nertz: players join with unique names and colors, up to 16, and one is enough to start", () =>
        {
            var game = new NertzGame("TEST", new Random(1));
            Check.Fails(game.JoinPlayer("   "), "a blank name");
            var first = game.JoinPlayer("  Ann  ");
            Check.Ok(first);
            Check.Fails(game.JoinPlayer("ann"), "a duplicate name, ignoring case");
            Check.Equal("Ann", game.Snapshot().Players[0].Name, "names are tidied");
            Check.Fails(game.Start(Guid.NewGuid()), "a stranger starting");
            Check.Ok(game.JoinPlayer(new string('x', 40)));
            Check.Equal(NertzGame.NameMaxLength, game.Snapshot().Players[1].Name.Length, "long names are cut short");
        });

        run("Nertz: the table takes 16 players, each with their own color, and no more", () =>
        {
            var game = new NertzGame("TEST", new Random(1));
            for (var i = 0; i < NertzGame.MaxPlayers; i++) Check.Ok(game.JoinPlayer($"Player {i}"));
            Check.Fails(game.JoinPlayer("One too many"), "a 17th player");
            var s = game.Snapshot();
            Check.Equal(NertzGame.MaxPlayers, s.Players.Select(p => p.Color).Distinct().Count(), "every player has a different color");
            Check.True(s.Players.All(p => p.Color is >= 0 and < NertzGame.MaxPlayers), "colors are 0 to 15");
        });

        run("Nertz: a color freed by someone leaving goes to the next person who joins", () =>
        {
            var game = new NertzGame("TEST", new Random(1));
            var a = game.JoinPlayer("A").Token;
            var b = game.JoinPlayer("B");
            game.JoinPlayer("C");
            var bId = game.GetSeat(b.Token).PlayerId!.Value;
            var bColor = game.Snapshot().Players.First(p => p.Id == bId).Color;
            Check.Ok(game.RemovePlayer(a, bId));
            game.JoinPlayer("D");
            Check.Equal(bColor, game.Snapshot().Players.First(p => p.Name == "D").Color, "D takes B's old color");
            Check.Fails(game.RemovePlayer(a, Guid.NewGuid()), "removing someone who isn't there");
        });

        run("Nertz: the deal gives everyone a 13-card Nertz pile, four single-card work piles and a 35-card stream, all of their own color", () =>
        {
            var t = new NertzTable(players: 5, seed: 9);
            Check.Equal(NertzPhase.Playing, t.S.Phase, "phase");
            foreach (var i in Enumerable.Range(0, 5))
            {
                var h = t.H(i);
                Check.Equal(13, h.NertzCount, "nertz pile");
                Check.True(h.NertzTop is not null, "a face-up Nertz card");
                Check.Equal(4, h.Work.Count, "four work piles");
                Check.True(h.Work.All(w => w.Count == 1), "one card each");
                Check.Equal(35, h.StockCount, "stream");
                Check.Equal(0, h.WasteCount, "nothing turned over yet");
                var seen = h.Work.SelectMany(w => w).Append(h.NertzTop!.Value).ToList();
                Check.True(seen.All(c => c.Owner == h.Color), "every card is the player's own color");
                Check.Equal(0, h.Played, "nothing played");
            }
            Check.True(t.Game.Audit().Count == 0, "audit: " + string.Join("; ", t.Game.Audit()));
        });

        run("Nertz: decks are shuffled, differently for each player and each round", () =>
        {
            var t = new NertzTable(players: 3, seed: 4);
            var layout1 = Enumerable.Range(0, 3).Select(i => t.H(i).NertzTop!.Value.Code + string.Join("", t.H(i).Work.Select(w => w[0].Code))).ToList();
            Check.True(layout1.Distinct().Count() == 3, "three different layouts");
            Check.Ok(t.Game.BackToLobby(t.Tokens[0]));
            Check.Ok(t.Begin());
            t.Go();
            var layout2 = Enumerable.Range(0, 3).Select(i => t.H(i).NertzTop!.Value.Code + string.Join("", t.H(i).Work.Select(w => w[0].Code))).ToList();
            Check.True(!layout1.SequenceEqual(layout2), "a new deal differs from the last");
        });

        run("Nertz: nobody can move during the countdown, and everybody can the moment it ends", () =>
        {
            var t = new NertzTable(players: 2, seed: 2, go: false);
            Check.Equal(NertzPhase.Countdown, t.S.Phase, "phase");
            Check.True(t.S.GoInMs > 3000, "about four seconds to go");
            Check.True(t.H(0).Work.Count == 4, "players can already see their cards");
            Check.Fails(t.Flip(0), "flipping before GO");
            Check.Fails(t.CenterNertz(0), "playing before GO");
            Check.Fails(t.Game.SetStuck(t.Tokens[0], true), "voting before GO");
            t.Go();
            Check.Equal(NertzPhase.Playing, t.S.Phase, "phase after GO");
            Check.Ok(t.Flip(0));
        });

        run("Nertz: only players can act, and nothing works outside a round", () =>
        {
            var t = new NertzTable(players: 2, seed: 2);
            var stranger = Guid.NewGuid();
            Check.Fails(t.Game.Flip(stranger), "a stranger flipping");
            Check.True(t.Game.Hand(stranger) is null, "a stranger has no hand");
            Check.Equal(Role.Spectator, t.Game.GetSeat(stranger).Role, "a stranger is a spectator");
            Check.Fails(t.Game.JoinPlayer("Late"), "joining mid-round");
            Check.Fails(t.Game.NextRound(t.Tokens[0]), "dealing the next round mid-round");
            Check.Fails(t.Game.PlayAgain(t.Tokens[0]), "playing again before the game is over");
            var lobby = new NertzGame("LOBBY", new Random(1));
            var token = lobby.JoinPlayer("Ann").Token;
            Check.Fails(lobby.Flip(token), "flipping in the lobby");
            Check.Fails(lobby.BackToLobby(token), "going back to the lobby from the lobby");
        });

        Console.WriteLine("Nertz: the stream");

        run("Nertz: the stream turns over three cards at a time and the top one is the third", () =>
        {
            var t = new NertzTable(players: 1, seed: 3);
            Check.Ok(t.Flip(0));
            var h = t.H(0);
            Check.Equal(3, h.WasteCount, "three turned");
            Check.Equal(32, h.StockCount, "32 left");
            Check.True(h.WasteTop is not null, "a top card to play");
            Check.Ok(t.Flip(0));
            Check.Equal(6, t.H(0).WasteCount, "six turned");
        });

        run("Nertz: when the stream runs out, one tap turns the pile back over (nothing turned), and the next turns over the same first three", () =>
        {
            var t = new NertzTable(players: 1, seed: 5);
            var tops = new List<string>();
            for (var i = 0; i < 12; i++) { Check.Ok(t.Flip(0)); tops.Add(t.H(0).WasteTop!.Value.Code); }
            Check.Equal(0, t.H(0).StockCount, "the stream is used up (11 flips of three and one of two)");
            Check.Equal(35, t.H(0).WasteCount, "all 35 are turned over");
            Check.Ok(t.Flip(0));
            Check.Equal(35, t.H(0).StockCount, "the pile is turned back over, whole");
            Check.Equal(0, t.H(0).WasteCount, "and nothing is turned yet");
            Check.True(t.H(0).WasteTop is null, "no card to play until the next tap");
            Check.Ok(t.Flip(0));
            Check.Equal(32, t.H(0).StockCount, "then three are drawn again");
            Check.Equal(tops[0], t.H(0).WasteTop!.Value.Code, "the same three cards come up first");
            for (var i = 1; i < 12; i++) { Check.Ok(t.Flip(0)); Check.Equal(tops[i], t.H(0).WasteTop!.Value.Code, $"flip {i + 1} of the second time through"); }
            Check.True(t.Game.Audit().Count == 0, "audit: " + string.Join("; ", t.Game.Audit()));
        });

        Console.WriteLine("Nertz: the work piles");

        run("Nertz: a work pile builds down in alternating colors, and an empty one takes anything", () =>
        {
            var t = new NertzTable(players: 1, deckFor: NertzDecks.Decks(new() { [0] = (["4C", "5D"], ["6S", "7D", "5H", "KC"]) }));
            Check.Fails(t.MoveNertz(0, 2), "5♦ onto 5♥ (same rank)");
            Check.Fails(t.MoveNertz(0, 3), "5♦ onto K♣");
            Check.Ok(t.MoveNertz(0, 0));   // 5♦ onto 6♠
            Check.Equal(12, t.H(0).NertzCount, "the Nertz pile is one smaller");
            Check.Fails(t.MoveNertz(0, 1), "4♣ onto 7♦ (too far)");
            Check.Fails(t.MoveNertz(0, 3), "4♣ onto K♣");
        });

        run("Nertz: black on red and red on black both work, one rank down", () =>
        {
            var t = new NertzTable(players: 1, deckFor: NertzDecks.Decks(new() { [0] = (["4C", "5D"], ["6S", "7D", "5H", "KC"]) }));
            Check.Ok(t.MoveNertz(0, 0));   // 5♦ red onto 6♠ black
            Check.Ok(t.MoveNertz(0, 2));   // 4♣ black onto 5♥ red
            Check.Equal(2, t.H(0).Work[0].Count, "6♠ and 5♦");
            Check.Equal(2, t.H(0).Work[2].Count, "5♥ and 4♣");
            Check.Equal("5D", t.H(0).Work[0][1].Code, "5♦ on top of 6♠");
        });

        run("Nertz: a run of cards moves together, and a pile can be emptied and refilled with a king", () =>
        {
            var t = new NertzTable(players: 1, deckFor: NertzDecks.Decks(new() { [0] = (["4C", "5D"], ["6S", "7D", "5H", "KC"]) }));
            Check.Ok(t.MoveNertz(0, 0));   // 5♦ onto 6♠
            Check.Ok(t.MoveNertz(0, 0));   // 4♣ onto 5♦
            Check.Equal(3, t.H(0).Work[0].Count, "6♠ 5♦ 4♣");
            Check.Fails(t.MoveWork(0, 0, 1, 3), "5♦ 4♣ onto K♣");
            Check.Ok(t.MoveWork(0, 0, 0, 1));   // the whole run onto 7♦
            Check.Equal(0, t.H(0).Work[0].Count, "pile 1 is empty");
            Check.Equal(4, t.H(0).Work[1].Count, "7♦ 6♠ 5♦ 4♣");
            Check.Ok(t.MoveWork(0, 3, 0, 0));   // K♣ into the empty pile
            Check.Equal("KC", t.H(0).Work[0][0].Code, "K♣ moved");
            Check.True(t.Game.Audit().Count == 0, "audit: " + string.Join("; ", t.Game.Audit()));
        });

        run("Nertz: a card can't move onto its own pile, from a pile that isn't there, or when the phone's picture is out of date", () =>
        {
            var t = new NertzTable(players: 1, deckFor: NertzDecks.Decks(new() { [0] = (["4C", "5D"], ["6S", "7D", "5H", "KC"]) }));
            var five = t.H(0).NertzTop!.Value;
            Check.Fails(t.Game.Move(t.Tokens[0], NertzSource.Work(0, 0, t.H(0).Work[0][0]), 0), "onto itself");
            Check.Fails(t.Game.Move(t.Tokens[0], NertzSource.Work(7, 0, five), 0), "pile 7");
            Check.Fails(t.Game.Move(t.Tokens[0], NertzSource.Work(0, 3, five), 1), "an index that isn't there");
            Check.Fails(t.Game.Move(t.Tokens[0], new NertzSource(NertzZone.Work, 0, 0, t.H(0).Work[1][0].Id), 1), "the wrong card for that spot");
            Check.Fails(t.Game.Move(t.Tokens[0], NertzSource.NertzTop(t.H(0).Work[1][0]), 0), "a card that isn't the Nertz top");
            Check.Fails(t.Game.Move(t.Tokens[0], NertzSource.NertzTop(five), 4), "work pile 4");
            Check.Fails(t.Game.Move(t.Tokens[0], NertzSource.NertzTop(five), -1), "work pile -1");
            Check.Fails(t.Game.Move(t.Tokens[0], new NertzSource(NertzZone.Waste, 0, 0, five.Id), 0), "the stream when nothing is turned over");
        });

        run("Nertz: a double tap can't move a card twice (the second tap is out of date and is refused)", () =>
        {
            var t = new NertzTable(players: 1, deckFor: NertzDecks.Decks(new() { [0] = (["4C", "5D"], ["6S", "7D", "5H", "KC"]) }));
            var src = NertzSource.NertzTop(t.H(0).NertzTop!.Value);
            Check.Ok(t.Game.Move(t.Tokens[0], src, 0));
            Check.Fails(t.Game.Move(t.Tokens[0], src, 0), "the same request again");
            Check.Equal(2, t.H(0).Work[0].Count, "6♠ and 5♦ only");
        });

        run("Nertz: the top card of the stream goes where it fits, and only the top one can", () =>
        {
            var t = new NertzTable(players: 1, deckFor: c => NertzDecks.Deck(c, ["KS"], ["5H", "7D", "KD", "KC"], wasteTop: "4C"));
            Check.Ok(t.Flip(0));
            Check.Equal("4C", t.H(0).WasteTop!.Value.Code, "4♣ on top of the turned-over cards");
            var src = NertzSource.WasteTop(t.H(0).WasteTop!.Value);
            Check.Fails(t.Game.Move(t.Tokens[0], src, 1), "4♣ onto 7♦");
            Check.Fails(t.Game.Move(t.Tokens[0], new NertzSource(NertzZone.Waste, 0, 0, t.H(0).Work[0][0].Id), 1), "a card that isn't the top of the stream");
            Check.Fails(t.Game.PlayToCenter(t.Tokens[0], src), "4♣ in the middle with nothing there");
            Check.Ok(t.Game.Move(t.Tokens[0], src, 0));   // black 4 on red 5
            Check.Equal(2, t.H(0).WasteCount, "two left turned over");
            Check.Equal("4C", t.H(0).Work[0][^1].Code, "4♣ is on 5♥");
            Check.True(t.H(0).WasteTop!.Value.Code != "4C", "the next card is showing");
            Check.Equal(0, t.Game.Audit().Count, "audit: " + string.Join("; ", t.Game.Audit()));
        });

        Console.WriteLine("Nertz: the middle");

        run("Nertz: an ace starts a pile in the middle, and each card on it scores a point for whoever played it", () =>
        {
            var t = new NertzTable(players: 2, deckFor: NertzDecks.Decks(new()
            {
                [0] = (["2H", "AH"], ["3C", "AS", "2S", "9D"]),
                [1] = (["3H", "AD"], ["4C", "KS", "2D", "9C"]),
            }));
            Check.Ok(t.CenterNertz(0));   // A♥ starts a pile
            Check.Equal(1, t.S.Piles.Count, "one pile");
            Check.Equal(1, t.S.Piles[0].Top, "an ace on top");
            Check.Equal(0, t.S.Piles[0].TopOwner, "P0's card");
            Check.Ok(t.CenterNertz(0));   // 2♥ on it
            Check.Equal(2, t.S.Piles[0].Top, "a two on top");
            Check.Ok(t.CenterNertz(1));   // P1's A♦ starts a different pile
            Check.Equal(2, t.S.Piles.Count, "a second pile");
            Check.Ok(t.CenterNertz(1));   // P1's 3♥ goes on P0's 2♥
            Check.Equal(3, t.S.Piles.First(p => p.Suit == NertzSuit.Hearts).Count, "A♥ 2♥ 3♥");
            Check.Equal(2, t.S.Players[0].Played, "P0 played two cards");
            Check.Equal(2, t.S.Players[1].Played, "P1 played two cards");
        });

        run("Nertz: a card goes on the right pile only: same suit, next rank up", () =>
        {
            var t = new NertzTable(players: 2, deckFor: NertzDecks.Decks(new()
            {
                [0] = (["AH"], ["2H", "3C", "AS", "5S"]),
                [1] = (["2S", "3H"], ["4H", "5C", "KD", "QD"]),
            }));
            Check.Ok(t.CenterNertz(0));            // A♥
            Check.Fails(t.CenterWork(0, 1), "3♣: no clubs pile");
            Check.Fails(t.CenterWork(0, 3), "5♠: no spades pile");
            Check.Ok(t.CenterWork(0, 0));          // 2♥ on A♥
            Check.Ok(t.CenterNertz(1));            // P1's 3♥ on P0's 2♥: anybody's card goes on anybody's pile
            Check.Equal(1, t.S.Piles.Count, "still one hearts pile");
            Check.Equal(3, t.S.Piles[0].Top, "now at 3");
            Check.Equal(1, t.S.Piles[0].TopOwner, "P1's card on top");
            Check.Equal(3, t.S.Piles[0].Count, "three cards");
            Check.Equal(2, t.S.Players[0].Played, "P0 played two");
            Check.Equal(1, t.S.Players[1].Played, "P1 played one");
            Check.Ok(t.CenterWork(1, 0));          // P1's 4♥ goes on next
            Check.Equal(4, t.S.Piles[0].Top, "now at 4");
            Check.Equal(2, t.S.Players[1].Played, "P1 played two");
        });

        run("Nertz: only a pile's top card goes to the middle, and a work pile's top is the last card of the run", () =>
        {
            var t = new NertzTable(players: 1, deckFor: NertzDecks.Decks(new() { [0] = (["2S"], ["AS", "9D", "5H", "KC"]) }));
            Check.Fails(t.MoveNertz(0, 3), "2♠ onto K♣");
            Check.Ok(t.CenterWork(0, 0));   // A♠
            Check.Ok(t.CenterNertz(0));     // 2♠
            Check.Equal(2, t.S.Piles[0].Count, "A♠ 2♠");
            Check.Equal(0, t.H(0).Work[0].Count, "the first work pile is empty now");
            Check.Fails(t.Game.PlayToCenter(t.Tokens[0], NertzSource.Work(0, 0, t.H(0).Work[1][0])), "an index that has no card");
        });

        run("Nertz: with two piles that would take a card, the older one gets it, and a second ace starts another pile", () =>
        {
            var t = new NertzTable(players: 2, deckFor: NertzDecks.Decks(new()
            {
                [0] = (["2S"], ["AS", "9D", "5H", "KC"]),
                [1] = (["AS"], ["9D", "9C", "5H", "KC"]),
            }));
            Check.Ok(t.CenterWork(0, 0));   // P0's A♠, pile 1
            Check.Ok(t.CenterNertz(1));     // P1's A♠ starts pile 2
            Check.Equal(2, t.S.Piles.Count, "two spade piles");
            Check.Ok(t.CenterNertz(0));     // P0's 2♠ goes on the older pile
            Check.Equal(2, t.S.Piles.First(p => p.Id == 1).Top, "pile 1 is at 2");
            Check.Equal(1, t.S.Piles.First(p => p.Id == 2).Top, "pile 2 is still at ace");
        });

        run("Nertz: a pile built all the way to the king is finished and takes nothing more", () =>
        {
            var t = new NertzTable(players: 2, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut[..], null) }));
            for (var i = 0; i < 12; i++) Check.Ok(t.CenterNertz(0));
            Check.Equal(12, t.S.Piles[0].Count, "up to the queen");
            Check.True(!t.S.Piles[0].Complete, "not finished yet");
            Check.Ok(t.CenterNertz(0));
            Check.True(t.S.Piles[0].Complete, "finished at the king");
        });

        run("Nertz: 12 phones go for the same card in the middle at the same instant: exactly one wins (200 trials)", () =>
        {
            for (var trial = 0; trial < 200; trial++)
            {
                var spec = new Dictionary<int, (string[]? nertz, string[]? work)> { [0] = (["AH"], null) };
                for (var c = 1; c < 12; c++) spec[c] = (["2H"], null);
                var t = new NertzTable(players: 12, seed: trial, deckFor: NertzDecks.Decks(spec));
                Check.Ok(t.CenterNertz(0));   // the ace of hearts is out

                var sources = Enumerable.Range(1, 11).Select(i => NertzSource.NertzTop(t.H(i).NertzTop!.Value)).ToArray();
                var barrier = new Barrier(11);
                var wins = 0;
                var tasks = Enumerable.Range(1, 11).Select(i => Task.Run(() =>
                {
                    barrier.SignalAndWait();
                    if (t.Game.PlayToCenter(t.Tokens[i], sources[i - 1]).Ok) Interlocked.Increment(ref wins);
                })).ToArray();
                Task.WaitAll(tasks);

                Check.Equal(1, wins, $"winners in trial {trial}");
                Check.Equal(2, t.S.Piles[0].Top, "the pile is at 2");
                Check.Equal(2, t.S.Piles[0].Count, "two cards on it");
                Check.Equal(1, t.S.Players.Sum(p => p.Played) - 1, "exactly one card was credited besides the ace");
                Check.Equal(0, t.Game.Audit().Count, "audit: " + string.Join("; ", t.Game.Audit()));
            }
        });

        run("Nertz: 12 phones at once, each also racing to start piles, never double-count or lose a card (50 trials)", () =>
        {
            for (var trial = 0; trial < 50; trial++)
            {
                var t = new NertzTable(players: 12, seed: 100 + trial);
                var barrier = new Barrier(12);
                var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
                {
                    var rng = new Random(trial * 100 + i);
                    barrier.SignalAndWait();
                    for (var step = 0; step < 300; step++) NertzBot.Step(t, i, rng);
                })).ToArray();
                Task.WaitAll(tasks);
                Check.Equal(0, t.Game.Audit().Count, $"audit after trial {trial}: " + string.Join("; ", t.Game.Audit()));
            }
        });

        Console.WriteLine("Nertz: going out and scoring");

        run("Nertz: playing the last card of the Nertz pile ends the round at once: +1 for each card in the middle, -2 for each left in the Nertz pile", () =>
        {
            var t = new NertzTable(players: 3, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            for (var i = 0; i < 12; i++)
            {
                Check.Ok(t.CenterNertz(0));
                Check.Equal(NertzPhase.Playing, t.S.Phase, $"still playing after {i + 1} cards");
            }
            Check.Ok(t.CenterNertz(0));
            var s = t.S;
            Check.Equal(NertzPhase.RoundOver, s.Phase, "phase");
            Check.Equal<Guid?>(t.Ids[0], s.Caller, "P0 went out");
            var winner = s.Result.First(l => l.PlayerId == t.Ids[0]);
            Check.Equal(13, winner.Played, "P0 played 13");
            Check.Equal(0, winner.NertzLeft, "P0 has no Nertz cards left");
            Check.Equal(13, winner.Points, "P0 scores 13");
            var other = s.Result.First(l => l.PlayerId == t.Ids[1]);
            Check.Equal(0, other.Played, "P1 played nothing");
            Check.Equal(13, other.NertzLeft, "P1 has all 13 left");
            Check.Equal(-26, other.Points, "P1 loses 26");
            Check.Equal(s.Result[0].PlayerId, t.Ids[0], "the result is listed best first");
            Check.Equal(13, s.Players.First(p => p.Id == t.Ids[0]).Score, "P0's total");
            Check.Equal(-26, s.Players.First(p => p.Id == t.Ids[2]).Score, "P2's total");
            Check.Fails(t.Flip(1), "playing after the round is over");
            Check.Fails(t.CenterNertz(1), "playing after the round is over");
        });

        run("Nertz: going out by moving the last Nertz card onto a work pile ends the round too", () =>
        {
            // K♣ is the last card of the Nertz pile, with A♠ to Q♠ above it. Work pile 1 starts with A♥, which goes to the middle and leaves a space for the king.
            var spec = new Dictionary<int, (string[]? nertz, string[]? work)>
            {
                [0] = (["KC", "QS", "JS", "10S", "9S", "8S", "7S", "6S", "5S", "4S", "3S", "2S", "AS"], ["AH", "9D", "5H", "JD"]),
            };
            var t = new NertzTable(players: 2, deckFor: NertzDecks.Decks(spec));
            Check.Ok(t.CenterWork(0, 0));   // A♥ out, so work pile 1 is empty
            for (var i = 0; i < 12; i++) Check.Ok(t.CenterNertz(0));   // A♠ to Q♠
            Check.Equal(1, t.H(0).NertzCount, "only the king is left");
            Check.Equal(NertzPhase.Playing, t.S.Phase, "not out yet");
            Check.Ok(t.MoveNertz(0, 0));    // K♣ into the empty space
            var s = t.S;
            Check.Equal(NertzPhase.RoundOver, s.Phase, "that was the last Nertz card");
            Check.Equal<Guid?>(t.Ids[0], s.Caller, "P0 went out");
            var line = s.Result.First(l => l.PlayerId == t.Ids[0]);
            Check.Equal(13, line.Played, "A♥ and A♠ to Q♠");
            Check.Equal(13, line.Points, "13 points");
        });

        run("Nertz: if the table is stuck, two thirds of the players saying so ends the round with nobody going out", () =>
        {
            var t = new NertzTable(players: 3, seed: 6);
            Check.Equal(2, t.S.StuckNeeded, "two of three");
            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Equal(NertzPhase.Playing, t.S.Phase, "one vote isn't enough");
            Check.Equal(1, t.S.StuckVotes, "one vote");
            Check.Ok(t.Game.SetStuck(t.Tokens[0], false));
            Check.Equal(0, t.S.StuckVotes, "a vote can be taken back");
            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));
            var s = t.S;
            Check.Equal(NertzPhase.RoundOver, s.Phase, "two votes end it");
            Check.True(s.Caller is null, "nobody went out");
            Check.True(s.Result.All(l => l.Points == -26), "everyone is 13 cards short of going out");
        });

        run("Nertz: any move cancels a stuck vote, and any card played to the middle cancels everybody's", () =>
        {
            var t = new NertzTable(players: 3, deckFor: NertzDecks.Decks(new()
            {
                [0] = (["AS"], null),
                [1] = (["AH"], null),
            }));
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));
            Check.Ok(t.Flip(1));
            Check.Equal(0, t.S.StuckVotes, "flipping cancels your own vote");
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));
            Check.Ok(t.CenterNertz(0));   // an ace goes out
            Check.Equal(0, t.S.StuckVotes, "a card in the middle cancels everyone's");
            Check.True(!t.H(1).Stuck, "and P1's phone knows");
        });

        run("Nertz: a lone player can practice: going stuck ends the round on their own vote", () =>
        {
            var t = new NertzTable(players: 1, seed: 8);
            Check.Equal(1, t.S.StuckNeeded, "one of one");
            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Equal(NertzPhase.RoundOver, t.S.Phase, "done");
        });

        Console.WriteLine("Nertz: rounds and the game");

        run("Nertz: the next round is dealt fresh with the scores carried over", () =>
        {
            var t = new NertzTable(players: 2, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            for (var i = 0; i < 13; i++) Check.Ok(t.CenterNertz(0));
            Check.Equal(1, t.S.Round, "round 1");
            Check.Fails(t.Game.NextRound(Guid.NewGuid()), "a stranger dealing");
            Check.Ok(t.Game.NextRound(t.Tokens[1]));
            Check.Equal(NertzPhase.Countdown, t.S.Phase, "a countdown again");
            Check.Equal(2, t.S.Round, "round 2");
            Check.Equal(0, t.S.Piles.Count, "an empty middle");
            Check.Equal(13, t.S.Players[0].Score, "scores carry over");
            Check.Equal(13, t.H(0).NertzCount, "a full Nertz pile again");
            Check.Equal(0, t.H(0).Played, "nothing played yet");
            Check.Fails(t.CenterNertz(0), "playing during the countdown");
        });

        run("Nertz: the table's look is picked in the lobby by a player, validated, shown to everyone and kept for later rounds", () =>
        {
            var t = new NertzTable(players: 2, start: false);
            Check.Equal(0, t.S.Style.Table + t.S.Style.Face, "plain look to begin with");
            Check.Fails(t.Game.SetLook(Guid.NewGuid(), 1, 1), "a stranger changing it");
            Check.Fails(t.Game.SetLook(t.Tokens[0], NertzLook.Tables, 0), "a table off the list");
            Check.Fails(t.Game.SetLook(t.Tokens[0], -1, 0), "a table below the list");
            Check.Fails(t.Game.SetLook(t.Tokens[0], 0, NertzLook.Faces), "a face off the list");
            Check.Ok(t.Game.SetLook(t.Tokens[1], 2, 1));
            Check.Equal(new NertzLook(2, 1), t.S.Style, "the look");
            Check.Ok(t.Begin());
            t.Go();
            Check.Fails(t.Game.SetLook(t.Tokens[0], 1, 0), "changing it once the cards are dealt");
            Check.Equal(new NertzLook(2, 1), t.S.Style, "unchanged");
        });

        run("Nertz: each player chooses one of the twelve decks in the lobby, and no two players can hold the same one", () =>
        {
            var t = new NertzTable(players: 3, start: false);
            Check.Equal("0,1,2", string.Join(",", t.S.Players.Select(p => p.Color)), "decks handed out in order at first");
            Check.Fails(t.Game.ChooseDeck(Guid.NewGuid(), 5), "a stranger choosing");
            Check.Fails(t.Game.ChooseDeck(t.Tokens[0], -1), "a deck below the list");
            Check.Fails(t.Game.ChooseDeck(t.Tokens[0], NertzGame.DeckChoices), "an extra deck (they are only handed out automatically)");
            Check.Fails(t.Game.ChooseDeck(t.Tokens[0], 1), "somebody else's deck");
            Check.Ok(t.Game.ChooseDeck(t.Tokens[0], 7));
            Check.Equal(7, t.H(0).Color, "the phone's own deck");
            Check.Equal(7, t.S.Player(t.Ids[0])!.Color, "the table sees it");
            Check.Ok(t.Game.ChooseDeck(t.Tokens[0], 7));   // the same one again is fine
            Check.Ok(t.Game.ChooseDeck(t.Tokens[1], 0));   // the deck player 0 just gave up
            Check.Ok(t.Begin());
            t.Go();
            Check.Equal(0, t.H(1).WasteCount, "dealt");
            Check.Fails(t.Game.ChooseDeck(t.Tokens[2], 9), "changing deck once the cards are dealt");
            Check.True(t.H(0).Work.All(w => w.All(c => c.Owner == 7)), "the cards dealt are from the chosen deck");
        });

        run("Nertz: the cards can't be dealt until every player has settled on a deck, and picking a deck settles it", () =>
        {
            var t = new NertzTable(players: 3, start: false);
            Check.True(t.S.Players.All(p => !p.Ready), "nobody is ready when they join");
            var early = t.Game.Start(t.Tokens[0]);
            Check.Fails(early, "dealing before anyone has picked");
            Check.True(early.Error!.Contains("P0") && early.Error.Contains("P2"), "it says who is being waited for");
            Check.Ok(t.Game.ChooseDeck(t.Tokens[0], 5));
            Check.True(t.S.Player(t.Ids[0])!.Ready, "picking a deck settles it");
            Check.Ok(t.Game.SetDeckReady(t.Tokens[1], true));
            Check.Fails(t.Game.Start(t.Tokens[0]), "one player still hasn't picked");
            Check.Ok(t.Game.SetDeckReady(t.Tokens[1], false));
            Check.True(!t.S.Player(t.Ids[1])!.Ready, "and a player can take it back to change their mind");
            Check.Ok(t.Game.SetDeckReady(t.Tokens[1], true));
            Check.Ok(t.Game.SetDeckReady(t.Tokens[2], true));
            Check.Fails(t.Game.SetDeckReady(Guid.NewGuid(), true), "a stranger");
            var late = t.Game.JoinPlayer("Late");
            Check.Ok(late);
            Check.Fails(t.Game.Start(t.Tokens[0]), "somebody joined after everyone was ready");
            Check.Ok(t.Game.SetDeckReady(late.Token, true));
            Check.Ok(t.Game.Start(t.Tokens[0]));
            t.Go();
            Check.Fails(t.Game.SetDeckReady(t.Tokens[0], false), "changing it once the cards are dealt");
        });

        run("Nertz: the score sheet remembers every round: who won it, who went out, and the running leader", () =>
        {
            var t = new NertzTable(players: 3, start: false, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            Check.Equal(0, t.S.History.Count, "no rounds yet");
            Check.Equal(0, t.S.Leaders.Count, "no leader before a round is played");
            Check.Ok(t.Begin());
            t.Go();
            for (var i = 0; i < 13; i++) Check.Ok(t.CenterNertz(0));
            var s = t.S;
            Check.Equal(1, s.History.Count, "one round on the sheet");
            Check.Equal(1, s.History[0].Round, "its number");
            Check.Equal<Guid?>(t.Ids[0], s.History[0].Caller, "who went out");
            Check.Equal(1, s.History[0].Winners.Count, "one winner");
            Check.Equal(t.Ids[0], s.History[0].Winners[0], "the one with the most points");
            Check.Equal(3, s.History[0].Lines.Count, "everyone's line");
            Check.Equal(t.Ids[0], s.Leaders.Single(), "and the overall leader");
            Check.Ok(t.Game.NextRound(t.Tokens[1]));
            t.Go();
            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));   // two of three ends the round
            s = t.S;
            Check.Equal(2, s.History.Count, "a stuck round is on the sheet too");
            Check.True(s.History[1].Caller is null, "nobody went out");
            Check.True(s.History[1].Winners.Count >= 1, "someone still scored the most");
            Check.Ok(t.Game.BackToLobby(t.Tokens[0]));
            Check.Equal(0, t.S.History.Count, "the sheet is cleared with the game");
        });

        run("Nertz: the first to reach the target score at the end of a round wins the game", () =>
        {
            var t = new NertzTable(players: 2, start: false, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            Check.Fails(t.Game.SetTargetScore(t.Tokens[0], 5), "a target under 10");
            Check.Fails(t.Game.SetTargetScore(t.Tokens[0], 501), "a target over 500");
            Check.Fails(t.Game.SetTargetScore(Guid.NewGuid(), 50), "a stranger setting it");
            Check.Ok(t.Game.SetTargetScore(t.Tokens[0], 30));
            Check.Equal(30, t.S.TargetScore, "target");
            Check.Ok(t.Begin());
            t.Go();
            Check.Fails(t.Game.SetTargetScore(t.Tokens[0], 50), "changing it mid-game");
            for (var i = 0; i < 13; i++) Check.Ok(t.CenterNertz(0));
            Check.Equal(NertzPhase.RoundOver, t.S.Phase, "13 is short of 30");
            Check.Ok(t.Game.NextRound(t.Tokens[0])); t.Go();
            for (var i = 0; i < 13; i++) Check.Ok(t.CenterNertz(0));
            Check.Equal(NertzPhase.RoundOver, t.S.Phase, "26 is short of 30");
            Check.Ok(t.Game.NextRound(t.Tokens[0])); t.Go();
            for (var i = 0; i < 13; i++) Check.Ok(t.CenterNertz(0));
            var s = t.S;
            Check.Equal(NertzPhase.GameOver, s.Phase, "39 reaches 30");
            Check.True(s.Winners.SequenceEqual([t.Ids[0]]), "P0 wins");
        });

        run("Nertz: a tie at the top above the target means one more round", () =>
        {
            var spec = new Dictionary<int, (string[]? nertz, string[]? work)>
            {
                [0] = (NertzDecks.SpadesOut, null),
                [1] = (NertzDecks.SpadesOut, null),
            };
            var t = new NertzTable(players: 2, start: false, deckFor: NertzDecks.Decks(spec));
            Check.Ok(t.Game.SetTargetScore(t.Tokens[0], 10));
            Check.Ok(t.Begin());
            t.Go();
            for (var i = 0; i < 12; i++) { Check.Ok(t.CenterNertz(0)); Check.Ok(t.CenterNertz(1)); }   // each plays A♠ to Q♠
            Check.Equal(NertzPhase.Playing, t.S.Phase, "nobody out yet");
            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));
            var s = t.S;
            Check.Equal(NertzPhase.RoundOver, s.Phase, "the round ends");
            Check.True(s.Players.All(p => p.Score == 10), "12 played and 1 left makes 10 each");
            Check.True(s.TieAtTheTop, "level at the top");
            Check.True(s.Winners.Count == 0, "no winner yet");
        });

        run("Nertz: play again after the game starts everyone from zero, and back to the lobby lets people join", () =>
        {
            var t = new NertzTable(players: 2, start: false, deckFor: NertzDecks.Decks(new() { [0] = (NertzDecks.SpadesOut, null) }));
            Check.Ok(t.Game.SetTargetScore(t.Tokens[0], 10));
            Check.Ok(t.Begin());
            t.Go();
            for (var i = 0; i < 13; i++) Check.Ok(t.CenterNertz(0));
            Check.Equal(NertzPhase.GameOver, t.S.Phase, "P0 reached 10");
            Check.Fails(t.Game.NextRound(t.Tokens[0]), "another round after the game is over");
            Check.Ok(t.Game.PlayAgain(t.Tokens[1]));
            Check.Equal(NertzPhase.Countdown, t.S.Phase, "a new game");
            Check.True(t.S.Players.All(p => p.Score == 0), "scores are cleared");
            Check.Equal(1, t.S.Round, "round 1 again");
            Check.Ok(t.Game.BackToLobby(t.Tokens[0]));
            Check.Equal(NertzPhase.Lobby, t.S.Phase, "back in the lobby");
            Check.Ok(t.Game.JoinPlayer("Newcomer"));
            Check.Equal(3, t.S.Players.Count, "a third player");
            Check.Equal(10, t.S.TargetScore, "the target is kept");
        });

        run("Nertz: someone can join between rounds and is dealt in from the next one", () =>
        {
            var t = new NertzTable(players: 2, seed: 12);
            Check.Fails(t.Game.JoinPlayer("Early"), "joining mid-round");
            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));
            Check.Equal(NertzPhase.RoundOver, t.S.Phase, "between rounds");
            var join = t.Game.JoinPlayer("Newcomer");
            Check.Ok(join);
            Check.Equal(NertzPhase.RoundOver, t.S.Phase, "still between rounds");
            Check.Equal(0, t.Game.Hand(join.Token)!.NertzCount, "nothing dealt yet");
            Check.Ok(t.Game.NextRound(t.Tokens[0]));
            t.Go();
            Check.Equal(13, t.Game.Hand(join.Token)!.NertzCount, "dealt in");
            Check.True(t.S.Result.Count == 0, "the new round's result is empty");
            Check.Equal(0, t.Game.Audit().Count, "audit: " + string.Join("; ", t.Game.Audit()));
        });

        Console.WriteLine("Nertz: plumbing");

        run("Nertz: events: a flip redraws only that phone, a card in the middle redraws the TV and that phone, a new round redraws everyone", () =>
        {
            var t = new NertzTable(players: 3, deckFor: NertzDecks.Decks(new() { [0] = (["AS"], null) }));
            var changed = 0;
            var tableChanged = 0;
            var hands = new List<Guid>();
            t.Game.Changed += () => changed++;
            t.Game.TableChanged += () => tableChanged++;
            t.Game.HandChanged += id => hands.Add(id);

            Check.Ok(t.Flip(1));
            Check.Equal(0, changed, "no phase change");
            Check.Equal(0, tableChanged, "a flip isn't on the TV");
            Check.True(hands.SequenceEqual([t.Ids[1]]), "only P1's phone");

            hands.Clear();
            Check.Ok(t.CenterNertz(0));
            Check.Equal(0, changed, "no phase change");
            Check.Equal(1, tableChanged, "the TV hears about the middle");
            Check.True(hands.SequenceEqual([t.Ids[0]]), "only P0's phone");

            hands.Clear();
            tableChanged = 0;
            Check.Fails(t.CenterWork(2, 3), "4♥ with no hearts in the middle");
            Check.Fails(t.Game.Flip(Guid.NewGuid()), "a stranger");
            Check.Equal(0, tableChanged + hands.Count + changed, "failures tell nobody");

            Check.Ok(t.Game.SetStuck(t.Tokens[0], true));
            Check.Equal(1, changed, "a stuck vote tells everyone, so the count on every phone is right");
            Check.Ok(t.Game.SetStuck(t.Tokens[1], true));
            Check.Equal(2, changed, "and so does the end of the round");
        });

        run("Nertz: the version number goes up with every change and the Changed event also fires when the countdown ends by itself", () =>
        {
            var t = new NertzTable(players: 2, go: false);
            var changed = 0;
            t.Game.Changed += () => changed++;
            var v = t.S.Version;
            t.Go();
            Check.Equal(1, changed, "GO is announced");
            Check.True(t.S.Version > v, "version went up");
            var v2 = t.S.Version;
            Check.Ok(t.Flip(0));
            Check.True(t.S.Version > v2, "version went up again");
        });

        run("Nertz: room codes are unique, 4 letters with no vowels, and found regardless of case", () =>
        {
            var manager = new NertzRoomManager();
            var games = Enumerable.Range(0, 100).Select(_ => manager.Create()).ToList();
            Check.Equal(100, games.Select(g => g.Code).Distinct().Count(), "distinct codes");
            Check.True(games.All(g => g.Code.Length == 4 && g.Code.All(ch => char.IsUpper(ch) && !"AEIOU".Contains(ch))), "four consonants");
            Check.True(ReferenceEquals(games[0], manager.Find(games[0].Code.ToLowerInvariant())), "lookup ignores case");
            Check.True(manager.Find("ZZZZ-nope") is null, "unknown code");
            Check.True(manager.Find(null) is null, "null code");
        });

        run("Nertz: a deck of the wrong shape is refused instead of dealt", () =>
        {
            var game = new NertzGame("TEST", new Random(1), deckFor: _ => NertzDecks.Deck(0).Take(40));
            var token = game.JoinPlayer("Ann").Token;
            var threw = false;
            Check.Ok(game.SetDeckReady(token, true));
            try { game.Start(token); } catch (InvalidOperationException) { threw = true; }
            Check.True(threw, "Start should throw for a 40-card deck");
        });

        Console.WriteLine("Nertz: whole games");

        run("Nertz: bots playing random legal moves for thousands of turns never lose, double or invent a card (30 games)", () =>
        {
            var rounds = 0;
            var played = 0;
            for (var seed = 0; seed < 30; seed++)
            {
                var players = 2 + seed % 8;
                var t = new NertzTable(players: players, seed: seed);
                var rng = new Random(seed);
                for (var step = 0; step < 4000; step++)
                {
                    if (t.S.Phase == NertzPhase.RoundOver)
                    {
                        rounds++;
                        Check.Equal(0, t.Game.Audit().Count, $"audit at the end of a round (seed {seed}): " + string.Join("; ", t.Game.Audit()));
                        Check.Ok(t.Game.NextRound(t.Tokens[0]));
                        t.Go();
                        continue;
                    }
                    if (t.S.Phase == NertzPhase.GameOver) break;
                    if (step % 500 == 499)   // now and then the table gets stuck, so rounds end and new ones are dealt
                        for (var i = 0; i < players; i++) t.Game.SetStuck(t.Tokens[i], true);
                    else NertzBot.Step(t, rng.Next(players), rng);
                    if (step % 200 == 0) Check.Equal(0, t.Game.Audit().Count, $"audit at step {step} (seed {seed}): " + string.Join("; ", t.Game.Audit()));
                }
                played += t.S.Players.Sum(p => p.Played);
                Check.Equal(0, t.Game.Audit().Count, $"final audit (seed {seed}): " + string.Join("; ", t.Game.Audit()));
            }
            Console.WriteLine($"          ({rounds} rounds finished, {played} cards played in the rounds still going)");
        });
    }
}

/// <summary>A player who taps at random: tries the middle, tries moves, and flips, and ignores whatever the rules refuse.</summary>
static class NertzBot
{
    public static void Step(NertzTable t, int i, Random rng)
    {
        var h = t.H(i);
        if (h.Phase != NertzPhase.Playing) return;
        var sources = new List<NertzSource>();
        if (h.NertzTop is { } n) sources.Add(NertzSource.NertzTop(n));
        if (h.WasteTop is { } w) sources.Add(NertzSource.WasteTop(w));
        for (var p = 0; p < NertzGame.WorkPiles; p++)
            if (h.Work[p].Count > 0)
            {
                var index = rng.Next(h.Work[p].Count);
                sources.Add(NertzSource.Work(p, index, h.Work[p][index]));
            }

        var roll = rng.Next(10);
        if (roll == 0 || sources.Count == 0) { t.Game.Flip(t.Tokens[i]); return; }
        var src = sources[rng.Next(sources.Count)];
        if (roll <= 5) t.Game.PlayToCenter(t.Tokens[i], src);
        else t.Game.Move(t.Tokens[i], src, rng.Next(NertzGame.WorkPiles));
    }
}
