using BuzzerGames.Core.Telestrations;
using BuzzerGames.Web.Components.Telestrations;

static class TeleWebChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Telestrations screens");

        run("telestrations screens: the TV keeps the words to itself until the reveal, and each phone gets its own page", () =>
        {
            var game = new TeleGame("TEST", new FolderTeleContent(Directory.CreateTempSubdirectory("teleweb").FullName), new Random(4));
            var tokens = Enumerable.Range(0, 4).Select(i => game.JoinPlayer("P" + i).Token).ToList();
            string Phone(Guid t) => Render.Html<TelePlayerView>(new() { ["Game"] = game, ["Snapshot"] = game.Snapshot(), ["Token"] = t, ["PlayerId"] = game.GetSeat(t).PlayerId!.Value });
            string Tv() => Render.Html<TeleTvView>(new() { ["Snapshot"] = game.Snapshot() });
            void Need(bool ok, string what) { if (!ok) throw new Exception(what); }

            game.Start(tokens[0]);
            Need(Phone(tokens[1]).Contains(game.CardFor(tokens[1])[0]), "card before the roll");
            game.RollDie(tokens[0]);
            if (game.Snapshot().Roll == 6)
                foreach (var t in tokens) game.ChooseWord(t, game.TaskFor(t)!.Ticket, 0);
            var words = tokens.Select(t => game.WordFor(t)!).ToList();
            Need(words.All(w => !Tv().Contains(w)), "no words on the TV");
            Need(Phone(tokens[0]).Contains("SKETCH IT!") && Phone(tokens[0]).Contains(words[0]) && !Phone(tokens[0]).Contains(words[1]), "own word to draw");

            foreach (var t in tokens)
            {
                var job = game.TaskFor(t)!;
                game.Draw(t, job.Ticket, 1, "#111111", 0.01, [0.1f, 0.2f, 0.3f, 0.4f], true);
                game.PassDrawing(t, job.Ticket);
            }
            Need(Phone(tokens[0]).Contains("GUESS IT!") && Phone(tokens[0]).Contains("points=\"100,200 300,400\""), "the drawing to guess");

            while (game.Snapshot().Phase == TelePhase.Playing)
                foreach (var t in tokens)
                {
                    if (game.TaskFor(t) is not { } job) continue;
                    if (job.Kind == TeleTaskKind.Guess) game.PassGuess(t, job.Ticket, "a potato");
                    else { game.Draw(t, job.Ticket, 1, "#111111", 0.01, [0.5f, 0.5f], true); game.PassDrawing(t, job.Ticket); }
                }
            var r = game.Snapshot().Reveal!;
            Need(Phone(tokens[0]).Contains("Show the secret word"), "owner turns the pages");
            Need(!Phone(tokens[1]).Contains("Show the secret word"), "others don't");
            game.Turn(tokens[0], 0, 0);
            Need(Tv().Contains(words[0]), "the word on the TV");
            game.Turn(tokens[0], 0, 1);
            Need(Tv().Contains("<polyline"), "the drawing on the TV");
        });
    }
}
