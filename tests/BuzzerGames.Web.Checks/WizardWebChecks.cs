using BuzzerGames.Core.Wizard;
using BuzzerGames.Web;
using BuzzerGames.Web.Components.Wizard;

/// <summary>What each Wizard screen may show. A phone shows only its own hand; the TV shows no hands at all.</summary>
static class WizardWebChecks
{
    static Guid G(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    static WizSeatInfo Seat(int n, string name, bool bot = false, int score = 0, int? bid = null, int won = 0, int mask = 0, bool dealer = false, bool actor = false) =>
        new(G(n), name, bot, bot ? "Hard" : null, score, bid, won, 2, mask, dealer, actor);

    static WizSnapshot Snap(int seats, WizPhase phase = WizPhase.Playing, IReadOnlyList<WizPlay>? trick = null, Guid? winner = null, IReadOnlyList<WizRoundRecord>? history = null, int mask = 0)
    {
        var list = Enumerable.Range(1, seats).Select(i => Seat(i, i == 1 ? "Mike" : $"Bot{i}", i != 1 && i != 2, bid: 1, mask: i == 2 ? mask : 0, dealer: i == 3)).ToList();
        return new WizSnapshot("TEST", phase, 1, 3, 60 / seats, seats, WizBotSetting.Medium, list, WizCard.Number(1, 9), 1, 0, trick ?? [], winner, G(1),
            history ?? [], []);
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Wizard screens");

        run("Home: games are sorted into four categories, each on its own page", () =>
        {
            var board = BuzzerGames.Web.Games.GameCatalog.In(BuzzerGames.Web.Games.GameCategory.BoardGames).Select(g => g.Name).OrderBy(x => x).ToList();
            Check.Equal("Green Team Wins,Pictionary,Qwixx,Taboo,Telestrations,Yahtzee", string.Join(",", board), "the board games");
            var shows = BuzzerGames.Web.Games.GameCatalog.In(BuzzerGames.Web.Games.GameCategory.GameShows).Select(g => g.Name).ToList();
            Check.Equal(12, shows.Count, "twelve game shows");
            Check.True(shows.All(n => !board.Contains(n)), "no game is on both pages");
            var boardPage = Render.Html<BuzzerGames.Web.Components.GameGrid>(new() { ["Category"] = BuzzerGames.Web.Games.GameCategory.BoardGames });
            Check.Equal(6, Render.Count(boardPage, "class=\"game-tile\""), "six tiles on the board games page");
            var cards = string.Join(",", BuzzerGames.Web.Games.GameCatalog.In(BuzzerGames.Web.Games.GameCategory.CardGames).Select(g => g.Name).OrderBy(x => x));
            Check.Equal("Hearts,Nertz,Wizard", cards, "the card games");
            Check.True(Render.Has(boardPage, "/qwixx") && !Render.Has(boardPage, "/jeopardy"), "Qwixx is there and Jeopardy is not");
            var home = Render.Html<BuzzerGames.Web.Components.Pages.Home>(new());
            Check.True(Render.Has(home, "href=\"/game-shows\"") && Render.Has(home, "href=\"/board-games\"") && Render.Has(home, "href=\"/card-games\"") && Render.Has(home, "href=\"/mike-box\""), "the home page offers all four");
            Check.True(!Render.Has(home, "/wizard"), "and lists no games itself");
        });

        run("Wizard: the table seats everyone round the edge, with a trump card in the middle and no void marks", () =>
        {
            foreach (var n in new[] { 3, 4, 5, 6 })
            {
                var html = Render.Html<WizardTableView>(new() { ["Snapshot"] = Snap(n, mask: 0b0101), ["MeId"] = G(1) });
                Check.Equal(n, Render.Count(html, "class=\"wz-seat"), $"{n} seats");
                Check.True(Render.Has(html, "wz-n" + n), "table shape class");
                Check.True(Render.Has(html, "wz-trumpcard"), "the trump card");
                Check.True(!Render.Shows(html, "no ♠") && !Render.Has(html, "wz-void"), "no void marks: counting cards is up to the player");
                Check.Equal(n >= 5 ? 1 : 0, Render.Count(html, "<polygon"), "a pentagon or hexagon from five seats");
            }
        });

        run("Wizard: a card played lies in front of its seat, and the trick's winner is marked", () =>
        {
            var trick = new List<WizPlay> { new(G(2), WizCard.Number(0, 14)), new(G(3), WizCard.FirstWizard) };
            var html = Render.Html<WizardTableView>(new() { ["Snapshot"] = Snap(4, trick: trick, winner: G(3)), ["MeId"] = G(1) });
            Check.Equal(2, Render.Count(html, "class=\"wz-play"), "two cards on the table");
            Check.Equal(1, Render.Count(html, "wz-play winner"), "one winner");
            Check.True(Render.Has(html, "/cards/AS.png") && Render.Has(html, "/cards/WZ1.png"), "the ace of spades and a Wizard");
        });

        run("Wizard: the table is drawn from the viewer's seat (their seat is the first one the bottom position takes)", () =>
        {
            var a = Render.Html<WizardTableView>(new() { ["Snapshot"] = Snap(4), ["MeId"] = G(1) });
            var b = Render.Html<WizardTableView>(new() { ["Snapshot"] = Snap(4), ["MeId"] = G(3) });
            Check.True(a != b, "a different seat sees a different arrangement");
            Check.True(Render.Has(a, " me "), "the viewer's own seat is marked");
        });

        run("Wizard: the score sheet stars the best score of each round and crowns the leader", () =>
        {
            var lines = new[]
            {
                new WizRoundLine(G(1), 1, 1, 30, 30), new WizRoundLine(G(2), 0, 1, -10, -10), new WizRoundLine(G(3), 0, 0, 20, 20)
            };
            var snap = Snap(3, WizPhase.RoundOver, history: [new WizRoundRecord(1, 1, G(3), 1, lines)]);
            snap = snap with { Seats = snap.Seats.Select(s => s with { Score = lines.First(l => l.SeatId == s.Id).Total }).ToList() };
            var html = Render.Html<WizardScoreSheet>(new() { ["Snapshot"] = snap });
            Check.Equal(1, Render.Count(html, "wz-cell best"), "one best cell");
            Check.Equal(1, Render.Count(html, "wz-crown\""), "one crown");
            Check.True(Render.Shows(html, "+30") && Render.Shows(html, "-10"), "points shown signed");
            Check.True(Render.Has(html, "wz-cell  neg") || Render.Has(html, "neg"), "negative marked");
        });

        run("Wizard: a phone shows only its own hand, and the TV shows no hands at all", () =>
        {
            var deck = new[] { WizCard.Number(0, 14), WizCard.Number(1, 13), WizCard.Number(2, 5), WizCard.Number(3, 2) };
            var clock = DateTime.UtcNow;
            var game = new WizardGame("TEST", new Random(4), () => clock, _ => deck.Concat(Enumerable.Range(0, 60).Where(c => !deck.Contains(c))).ToList(), 0);
            var t1 = game.JoinPlayer("Ann").Token;
            var t2 = game.JoinPlayer("Bob").Token;
            Check.Ok(game.SetTable(t1, 4, WizBotSetting.Easy));

            var lobby = Render.Html<WizardPlayerView>(new() { ["Game"] = game, ["Snapshot"] = game.Snapshot(), ["Hand"] = game.Hand(t1)!, ["Token"] = t1, ["PlayerId"] = game.GetSeat(t1).PlayerId! });
            Check.True(Render.Shows(lobby, "Seats at the table") && Render.Shows(lobby, "Deal the first round"), "the lobby has the table settings and a deal button");
            foreach (var level in new[] { "Easy", "Medium", "Hard", "Random" }) Check.True(Render.Shows(lobby, level), level + " is a choice");
            var tvLobby = Render.Html<WizardTvView>(new() { ["Snapshot"] = game.Snapshot() });
            Check.True(Render.Has(tvLobby, "id=\"qr-TEST\""), "the TV lobby has a QR code");

            Check.Ok(game.Start(t1));
            var s = game.Snapshot();
            var codes = deck.Select(WizCard.Code).ToList();
            foreach (var (token, other) in new[] { (t1, t2), (t2, t1) })
            {
                var mine = game.Hand(token)!.Cards;
                var theirs = game.Hand(other)!.Cards;
                var html = Render.Html<WizardPlayerView>(new() { ["Game"] = game, ["Snapshot"] = s, ["Hand"] = game.Hand(token)!, ["Token"] = token, ["PlayerId"] = game.GetSeat(token).PlayerId! });
                Check.Equal(1, Render.Count(html, "wz-card"), "one card in hand in round one");
                Check.True(Render.Has(html, WizardUi.Image(mine[0])), "my card is shown");
                Check.True(!Render.Has(html, "\"" + WizardUi.Image(theirs[0]) + "\"") , "the other human's card is not");
            }
            var tv = Render.Html<WizardTvView>(new() { ["Snapshot"] = s });
            Check.Equal(0, Render.Count(tv, "wz-card"), "no hands on the TV");
            foreach (var c in codes) Check.True(!Render.Has(tv, $"/cards/{c}.png"), $"{c} is not on the TV");
        });

        run("Wizard: the phone asks for a bid on your turn, and a trump suit when you deal a Wizard turned up", () =>
        {
            var clock = DateTime.UtcNow;
            var deck = new[] { 0, 1, 2, WizCard.FirstWizard };
            var game = new WizardGame("TEST", new Random(1), () => clock, _ => deck.Concat(Enumerable.Range(0, 60).Where(c => !deck.Contains(c))).ToList(), 5000);
            var tokens = new[] { game.JoinPlayer("A").Token, game.JoinPlayer("B").Token, game.JoinPlayer("C").Token };
            Check.Ok(game.SetTable(tokens[0], 3, WizBotSetting.Easy));
            game.Start(tokens[0]);
            var s = game.Snapshot();
            Check.Equal(WizPhase.ChoosingTrump, s.Phase, "dealer to choose");
            var dealer = tokens.First(t => game.GetSeat(t).PlayerId == s.Seats.First(x => x.IsDealer).Id);
            var html = Render.Html<WizardPlayerView>(new() { ["Game"] = game, ["Snapshot"] = s, ["Hand"] = game.Hand(dealer)!, ["Token"] = dealer, ["PlayerId"] = game.GetSeat(dealer).PlayerId! });
            Check.True(Render.Shows(html, "choose the trump"), "the dealer is asked");
            Check.Equal(4, Render.Count(html, "wz-suitbtn"), "four suits");
            var other = tokens.First(t => t != dealer);
            var html2 = Render.Html<WizardPlayerView>(new() { ["Game"] = game, ["Snapshot"] = s, ["Hand"] = game.Hand(other)!, ["Token"] = other, ["PlayerId"] = game.GetSeat(other).PlayerId! });
            Check.True(!Render.Shows(html2, "choose the trump"), "others are not");
            Check.Ok(game.ChooseTrump(dealer, 2));
            s = game.Snapshot();
            var bidder = tokens.First(t => game.GetSeat(t).PlayerId == s.Actor);
            var html3 = Render.Html<WizardPlayerView>(new() { ["Game"] = game, ["Snapshot"] = s, ["Hand"] = game.Hand(bidder)!, ["Token"] = bidder, ["PlayerId"] = game.GetSeat(bidder).PlayerId! });
            Check.True(Render.Shows(html3, "Your bid"), "asked to bid");
            Check.Equal(2, Render.Count(html3, "btn btn-quiet") - Render.Count(html3, "wz-scorebtn"), "buttons for 0 and 1 (round one)");
        });
    }
}
