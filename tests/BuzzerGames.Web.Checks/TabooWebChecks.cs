using BuzzerGames.Core.Taboo;
using BuzzerGames.Web.Components.Taboo;

/// <summary>Who gets to see the card, and which buttons each phone has.</summary>
static class TabooWebChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Taboo screens");

        run("taboo screens: only the clue giver and the other team see the card, and never the TV", () =>
        {
            var game = new TabooGame("TEST", new FolderTabooContent(Directory.CreateTempSubdirectory("tabooweb").FullName), new Random(5));
            var tokens = new List<Guid>();
            string[] names = ["Ann", "Bob", "Cy", "Dee"];
            for (var i = 0; i < 4; i++)
            {
                tokens.Add(game.JoinPlayer(names[i]).Token);
                game.PickTeam(tokens[i], i % 2);
            }

            string Phone(Guid token) => Render.Html<TabooPlayerView>(new()
            {
                ["Game"] = game,
                ["Snapshot"] = game.Snapshot(),
                ["Token"] = token,
                ["PlayerId"] = game.GetSeat(token).PlayerId!.Value
            });
            string Tv() => Render.Html<TabooTvView>(new() { ["Snapshot"] = game.Snapshot() });
            void Need(bool ok, string what) { if (!ok) throw new Exception(what); }

            Need(Phone(tokens[0]).Contains("Which cards?"), "lobby offers pink or blue");
            Need(game.Start(tokens[0]).Ok, "start");

            var s = game.Snapshot();
            var giver = tokens.Single(t => game.GetSeat(t).PlayerId == s.ClueGiverId);
            var giverTeam = s.ActiveTeam;
            var mate = tokens.Where((_, i) => i % 2 == giverTeam).Single(t => t != giver);
            var judges = tokens.Where((_, i) => i % 2 != giverTeam).ToList();

            Need(Phone(judges[0]).Contains("Start the clock"), "judges start the clock");
            Need(!Phone(giver).Contains("Start the clock"), "the giver does not");
            Need(game.StartClock(judges[0]).Ok, "clock");

            var word = game.CardFor(giver)!.Word;
            Need(Phone(giver).Contains(">" + word + "<") && Phone(giver).Contains("Pass (free)"), "giver: card and pass");
            Need(Phone(judges[1]).Contains(">" + word + "<") && Phone(judges[1]).Contains("tb-buzzer") && Phone(judges[1]).Contains("Correct!"), "judges: card, buzzer, correct");
            Need(!Phone(mate).Contains(word) && Phone(mate).Contains("Listen and guess") && !Phone(mate).Contains("<button"), "teammate: no card, no buttons");
            Need(!Tv().Contains(">" + word + "<"), "the TV never shows the card in play");

            game.Buzz(judges[0], game.Snapshot().CardNumber);
            Need(Phone(judges[0]).Contains("No violation"), "ruling buttons");
            Need(!Phone(giver).Contains("No violation"), "not for the giver");
            Need(Tv().Contains("TABOO!") && !Tv().Contains(">" + word + "<"), "TV shows the buzz, not the card");
        });
    }
}
