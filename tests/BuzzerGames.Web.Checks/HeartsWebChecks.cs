using BuzzerGames.Core.Hearts;
using BuzzerGames.Core.Wizard;
using BuzzerGames.Web.Components.Hearts;

static class HeartsWebChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Hearts screens");

        run("hearts screens: each phone shows only its own hand, the TV shows no hands, and passing then playing works from the page", () =>
        {
            var now = DateTime.UtcNow;
            var game = new HeartsGame("TEST", new Random(6), () => now, h => Enumerable.Range(0, 52).ToList());
            var tokens = Enumerable.Range(0, 4).Select(i => game.JoinPlayer("P" + i).Token).ToList();
            string Phone(Guid t) => Render.Html<HeartsPlayerView>(new() { ["Game"] = game, ["Snapshot"] = game.Snapshot(), ["Hand"] = game.Hand(t), ["Token"] = t, ["PlayerId"] = game.GetSeat(t).PlayerId!.Value });
            string Tv() => Render.Html<HeartsTvView>(new() { ["Snapshot"] = game.Snapshot() });
            void Need(bool ok, string what) { if (!ok) throw new Exception(what); }
            int Cards(string html) => Render.Count(html, "class=\"wz-card");

            Need(Phone(tokens[0]).Contains("Deal the first hand") && Phone(tokens[0]).Contains("Easy") && Phone(tokens[0]).Contains("Random"), "lobby offers the bot levels");
            game.Start(tokens[0]);
            // identity deal: seat 0 holds the spades (cards 0 to 12), seat 1 the hearts (13 to 25)
            var p0 = Phone(tokens[0]);
            Need(Cards(p0) == 13 && p0.Contains("/cards/AS.png") && !p0.Contains("/cards/AH.png"), "seat 0 sees its spades only");
            Need(Phone(tokens[1]).Contains("/cards/AH.png") && !Phone(tokens[1]).Contains("/cards/AS.png"), "seat 1 sees its hearts only");
            Need(Render.Count(Tv(), "/cards/") == 0, "no cards on the TV while passing");
            Need(p0.Contains("Tap three cards to pass to") && p0.Contains("Pass 0/3"), "passing is explained");
            foreach (var t in tokens) game.PassCards(t, game.Hand(t)!.Cards.Take(3).ToList());
            Need(Phone(tokens[0]).Contains("hs-new"), "the cards you were passed are marked");
            var lead = tokens.First(t => game.Hand(t)!.ToPlay);
            Need(Phone(lead).Contains("2 of clubs"), "the leader is told it is the 2 of clubs");
            game.Play(lead, game.Hand(lead)!.Legal[0]);
            Need(Render.Count(Tv(), "wz-play") == 1, "the trick shows on the TV");
            Need(Render.Count(Tv(), "<img") >= 1 && Render.Count(Tv(), "class=\"wz-card") == 0, "and still no hands");
        });
    }
}
