using BuzzerGames.Core.OnePercent;

/// <summary>The rules of The 1% Club, played on a clock the check controls.</summary>
static class OnePercentChecks
{
    internal sealed class Bank : IOnePercentContent
    {
        public List<string> Used { get; } = [];
        public int Count => 45;

        // Question ids are "percent-n"; the answer to every question is "yes".
        public OpQuestion? Take(Random rng, int percent, ICollection<string> exclude) =>
            Enumerable.Range(1, 3).Where(n => !exclude.Contains($"{percent}-{n}"))
                .Select(n => new OpQuestion($"{percent}-{n}", percent, $"Q{percent}-{n}", "Zqyes", ["Zqyep"], [], "Because."))
                .FirstOrDefault();

        public bool IsUsed(string id) => Used.Contains(id);
        public void MarkUsed(string id) => Used.Add(id);
    }

    internal sealed class Table
    {
        public DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        public OnePercentGame Game { get; }
        public Guid Emcee { get; }
        public Guid[] P { get; }

        public Table(int players = 3, bool start = true)
        {
            Game = new OnePercentGame("TEST", new Bank(), new Random(1), () => Now);
            Emcee = Game.JoinEmcee().Token;
            P = Enumerable.Range(1, players).Select(i => Game.JoinPlayer($"Player {i}").Token).ToArray();
            if (start) Check.Ok(Game.Start(Emcee));
        }

        public OpSnapshot S => Game.Snapshot();
        public OpPlayerInfo Info(int i) => S.Players[i];
        public void Wait(double seconds) => Now = Now.AddSeconds(seconds);

        public void Open()
        {
            Check.Ok(Game.ShowQuestion(Emcee));
            Check.Ok(Game.StartClock(Emcee));
        }

        /// <summary>Put the question up and have each player answer: true = right, false = wrong, null = says nothing.</summary>
        public void Answer(params bool?[] right)
        {
            Open();
            for (var i = 0; i < right.Length; i++)
                if (right[i] is { } r && Game.Snapshot().Phase == OpPhase.Answering)
                    Game.LockIn(P[i], r ? "zqyes" : "no");
            if (S.Phase == OpPhase.Answering)
            {
                Wait(31);
                Check.Ok(Game.TimeUp());
            }
        }

        public void Question(params bool?[] right)
        {
            Answer(right);
            Check.Ok(Game.Reveal(Emcee));
            Check.Ok(Game.Next(Emcee));
        }

        /// <summary>Everyone listed gets every question right until the step wanted.</summary>
        public void ClimbTo(int step, params bool?[] right)
        {
            while (S.Step < step) Question(right);
        }
    }

    public static void Run(Action<string, Action> run)
    {
        run("1%: a question pack brings its pictures, skips what is already loaded and refuses bad ones", () =>
        {
            var dir = Directory.CreateTempSubdirectory("op-pack-").FullName;
            try
            {
                byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
                byte[] other = [.. png, 5];
                const string list = """
                    {"questions":[
                      {"percent":90,"question":"Which one?","answer":"B","choices":["A","B"],"picture":"p/main.png","choicePictures":["p/a.png","p/b.png"]},
                      {"percent":90,"question":"Which one?","answer":"B","choices":["A","B"],"choicePictures":["p/b.png","p/a.png"]},
                      {"percent":50,"question":"Say yes","answer":"yes","accept":["yep"],"why":"Because."},
                      {"percent":50,"question":"Missing","answer":"x","picture":"p/none.png"},
                      {"percent":50,"question":"Not a picture","answer":"x","picture":"p/text.png"},
                      {"percent":33,"question":"Bad rung","answer":"x"}
                    ]}
                    """;
                byte[] Zip(string json)
                {
                    using var memory = new MemoryStream();
                    using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create))
                        foreach (var (name, data) in new (string, byte[])[]
                                 {
                                     ("pack.json", System.Text.Encoding.UTF8.GetBytes(json)), ("p/main.png", png), ("p/a.png", png),
                                     ("p/b.png", other), ("p/text.png", "hello"u8.ToArray())
                                 })
                        {
                            using var entry = zip.CreateEntry(name).Open();
                            entry.Write(data);
                        }
                    return memory.ToArray();
                }

                var bank = new FolderOnePercentContent(dir);
                var first = bank.ImportPack(new MemoryStream(Zip(list)));
                Check.Equal(3, first.Added, "added");
                Check.Equal(3, first.Problems.Count, "problems");
                var pictured = bank.Questions()[0];
                Check.True(pictured.Picture is not null && bank.TryGetPicture(pictured.ChoicePicture(1)!, out _, out _), "pictures saved");
                var files = Directory.GetFiles(Path.Combine(dir, "onepercent", "pictures")).Length;
                Check.Equal(5, files, "a refused question leaves no picture behind");

                var again = new FolderOnePercentContent(dir).ImportPack(new MemoryStream(Zip(list)));
                Check.Equal(0, again.Added, "nothing new");
                Check.Equal(3, again.Duplicates, "all skipped");

                Check.Equal(1, bank.ImportPack(new MemoryStream("not a zip"u8.ToArray())).Problems.Count, "not a zip");
                Check.Equal(1, bank.ImportPack(new MemoryStream(Zip("{oops"))).Problems.Count, "damaged list");
                Check.Equal(3, bank.Count, "bank untouched");
            }
            finally { Directory.Delete(dir, true); }
        });

        run("1%: typed answers forgive case, spacing, 'the word' and numbers in words", () =>
        {
            Check.Equal(OnePercentAnswers.Normalize("Short"), OnePercentAnswers.Normalize("  the word SHORT. "), "short");
            Check.Equal("21", OnePercentAnswers.Normalize("Twenty-one"), "twenty one");
            Check.Equal("1000", OnePercentAnswers.Normalize("a thousand"), "a thousand");
            Check.Equal("0.5", OnePercentAnswers.Normalize("$0.50"), "money");
            Check.Equal("-4", OnePercentAnswers.Normalize("-4"), "negative");
            Check.Equal("a", OnePercentAnswers.Normalize("A"), "a single letter A stays");
            Check.Equal("e", OnePercentAnswers.Normalize("the letter E"), "the letter E");
            Check.Equal("●", OnePercentAnswers.Normalize("●"), "a shape");
            Check.True(OnePercentAnswers.Normalize("●") != OnePercentAnswers.Normalize("▲"), "shapes differ");
        });

        run("1%: the question is hidden until the emcee puts it up, the answer until the reveal", () =>
        {
            var t = new Table();
            Check.Equal(OpPhase.Ready, t.S.Phase, "ready");
            Check.Equal(90, t.S.Percent, "starts at 90");
            Check.True(t.S.Question is null && t.S.Answer is null, "nothing shown yet");
            Check.True(t.Game.Key(t.Emcee) is not null && t.Game.Key(t.P[0]) is null, "only the emcee has the key");
            Check.Ok(t.Game.ShowQuestion(t.Emcee));
            Check.True(t.S.Question is not null && t.S.Answer is null, "question, no answer");
            Check.Equal(OpPhase.Reading, t.S.Phase, "reading");
            Check.Fails(t.Game.LockIn(t.P[0], "zqyes"), "clock not started");
            Check.Ok(t.Game.StartClock(t.Emcee));
            Check.Equal(30d, t.S.SecondsLeft, "30 seconds");
        });

        run("1%: it closes when everyone has locked in, and not before time otherwise", () =>
        {
            var t = new Table(2);
            t.Open();
            Check.Ok(t.Game.LockIn(t.P[0], "zqyes"));
            Check.Fails(t.Game.LockIn(t.P[0], "other"), "locked already");
            Check.Fails(t.Game.TimeUp(), "time left");
            Check.Ok(t.Game.LockIn(t.P[1], "no"));
            Check.Equal(OpPhase.Review, t.S.Phase, "review");
        });

        run("1%: what was typed counts even if it wasn't locked in, but nothing typed after time", () =>
        {
            var t = new Table(2);
            t.Open();
            t.Game.Typing(t.P[0], "zqyes");
            t.Wait(31);
            t.Game.Typing(t.P[1], "zqyes");
            Check.Fails(t.Game.LockIn(t.P[1], "zqyes"), "too late");
            Check.Ok(t.Game.TimeUp());
            var rows = t.Game.Review(t.Emcee);
            Check.True(rows[0].Right && !rows[1].Right, "first counts, second doesn't");
        });

        run("1%: the emcee overrules before anyone is out, and can take a reveal back", () =>
        {
            var t = new Table();
            t.Answer(true, false, false);
            Check.True(t.Game.Review(t.P[0]).Count == 0, "players can't see the review");
            var rows = t.Game.Review(t.Emcee);
            Check.Equal(rows[1].Group, rows[2].Group, "same answer, same group");
            Check.Fails(t.Game.SetMark(t.P[1], [rows[1].Id], true), "only the emcee");
            Check.Ok(t.Game.SetMark(t.Emcee, [rows[1].Id], true));
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.Equal(OpStanding.In, t.Info(1).Standing, "overruled to right");
            Check.Equal(OpStanding.Out, t.Info(2).Standing, "still wrong");
            Check.Equal(1000, t.S.Pot, "one stake in the pot");
            Check.Ok(t.Game.BackToChecking(t.Emcee));
            Check.Equal(0, t.S.Pot, "pot restored");
            Check.Equal(OpStanding.In, t.Info(2).Standing, "back in");
            Check.Equal(0, t.Info(0).RightCount, "right count restored");
            Check.Ok(t.Game.SetMark(t.Emcee, [t.Info(2).Id], true));
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.Equal(3, t.S.InCount, "all through");
        });

        run("1%: if everyone still in misses, nobody goes out", () =>
        {
            var t = new Table();
            t.Question(true, true, false);
            t.Answer(false, null, true);      // player 3 is already out, so their right answer saves nobody
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.True(t.S.Wipeout, "wipeout");
            Check.Equal(2, t.S.InCount, "both stay");
            Check.Equal(1000, t.S.Pot, "pot unchanged");
        });

        run("1%: one pass each, from the 50% question, never on the 1%", () =>
        {
            var t = new Table();
            t.Open();
            Check.Fails(t.Game.Pass(t.P[0]), "too early");
            Check.Ok(t.Game.CloseAnswers(t.Emcee));
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.Ok(t.Game.Next(t.Emcee));
            t.ClimbTo(OnePercentRules.PassFromStep, true, true, true);
            Check.Equal(50, t.S.Percent, "at 50");
            t.Open();
            Check.Ok(t.Game.Pass(t.P[0]));
            Check.Ok(t.Game.LockIn(t.P[1], "zqyes"));
            Check.Ok(t.Game.LockIn(t.P[2], "no"));
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.Equal(OpStanding.In, t.Info(0).Standing, "passer stays");
            Check.Equal(2000, t.S.Pot, "passer's stake and the knocked-out one");
            Check.Ok(t.Game.Next(t.Emcee));
            t.Open();
            Check.Fails(t.Game.Pass(t.P[0]), "only one pass");
            Check.Fails(t.Game.Pass(t.P[2]), "knocked out players don't pass");
            Check.Ok(t.Game.LockIn(t.P[0], "no"));
            Check.Ok(t.Game.LockIn(t.P[1], "zqyes"));
            Check.Ok(t.Game.CloseAnswers(t.Emcee));
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.Equal(2000, t.S.Pot, "a passer's stake isn't paid twice");
        });

        run("1%: finalists buy out or play, and the winners split the pot", () =>
        {
            var t = new Table(4);
            t.ClimbTo(OnePercentRules.FinalStep, true, true, true, false);
            Check.Equal(OpPhase.FinalChoice, t.S.Phase, "choice");
            Check.Equal(1, t.S.Percent, "the 1%");
            Check.Equal(1000, t.S.Pot, "one stake");
            Check.Equal(266, t.S.BuyoutOffer, "4 x 200 over 3 finalists");
            Check.True(t.S.Question is null, "not shown while choosing");
            Check.Fails(t.Game.Choose(t.P[3], OpChoice.Play), "not a finalist");
            Check.Ok(t.Game.Choose(t.P[0], OpChoice.Buyout));
            Check.Ok(t.Game.Choose(t.P[1], OpChoice.Play));
            t.Open();      // player 3 never chose, so they play
            Check.Equal(3000, t.S.Pot, "players of the 1% put their own stake in");
            Check.Ok(t.Game.LockIn(t.P[1], "zqyes"));
            Check.Ok(t.Game.LockIn(t.P[2], "zqyes"));
            Check.Equal(OpPhase.Answering, t.S.Phase, "the others get their go for pride");
            Check.Ok(t.Game.LockIn(t.P[0], "zqyes"));
            Check.Ok(t.Game.LockIn(t.P[3], "no"));
            Check.Equal(OpPhase.Review, t.S.Phase, "everyone is in");
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.Equal(266, t.Info(0).Winnings, "buyout");
            Check.Equal(1500, t.Info(1).Winnings, "half the pot");
            Check.Equal(1500, t.Info(2).Winnings, "half the pot");
            Check.Equal(0, t.Info(3).Winnings, "nothing");
            Check.Ok(t.Game.Next(t.Emcee));
            Check.Equal(OpPhase.Over, t.S.Phase, "over");
            Check.Ok(t.Game.PlayAgain(t.Emcee));
            Check.True(t.S.InCount == 4 && t.S.Pot == 0 && t.S.Step == 0, "fresh game");
        });

        run("1%: a lone survivor can jump to the 1%", () =>
        {
            var t = new Table(2);
            t.Answer(true, false);
            Check.Ok(t.Game.Reveal(t.Emcee));
            Check.True(t.S.CanSkipToFinal, "offered");
            Check.Ok(t.Game.SkipToFinal(t.Emcee));
            Check.Equal(OpPhase.FinalChoice, t.S.Phase, "final");
            Check.Equal(400, t.S.BuyoutOffer, "the whole buyout pool");
        });

        run("1%: names are unique, latecomers play for pride, and questions don't repeat", () =>
        {
            var t = new Table(2);
            Check.Fails(t.Game.JoinPlayer(" player 1 "), "same name");
            var late = t.Game.JoinPlayer("Late");
            Check.Ok(late);
            Check.Equal(OpStanding.Out, t.S.Players[2].Standing, "pride");
            var first = t.Game.Key(t.Emcee)!.Question;
            Check.Ok(t.Game.Swap(t.Emcee));
            Check.True(t.Game.Key(t.Emcee)!.Question != first, "swapped");
        });

        run("1%: choices of symbols are told apart, and picture choices are kept with their question", () =>
        {
            var dir = Directory.CreateTempSubdirectory("op").FullName;
            var bank = new FolderOnePercentContent(dir);
            var added = bank.Add(new OpDraft(50, "Which grade?", "A-", [], ["A+", "A-", "++--"]));
            Check.True(added.Ok, added.Error ?? "");
            var q = bank.Questions()[0];
            Check.True(OnePercentAnswers.Matches(q, "A-") && !OnePercentAnswers.Matches(q, "A+"), "plus is not minus");
            Check.True(!bank.Add(new OpDraft(50, "Twice", "x", [], ["x", "X"])).Ok, "same choice twice");

            byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
            Check.True(bank.SetChoicePicture(q.Id, 1, png).Ok && bank.SetChoicePicture(q.Id, 2, png).Ok, "pictures on choices");
            var keys = bank.Questions()[0].ChoicePictures!;
            Check.True(keys[0] is null && keys[1] is not null && keys[2] != keys[1], "one each");

            // keep B's picture, drop C's
            Check.True(bank.Update(q.Id, new OpDraft(50, "Which grade?", "A-", [], ["A+", "A-", "++--"], ChoicePictures: [null, keys[1], null])).Ok, "edit");
            Check.True(bank.TryGetPicture(keys[1]!, out _, out _) && !bank.TryGetPicture(keys[2]!, out _, out _), "dropped one is deleted");
            var other = bank.Add(new OpDraft(50, "Thief", "a", [], ["a", "b"], ChoicePictures: [keys[1], null]));
            Check.True(other.Ok && bank.Questions().Single(x => x.Id == other.Id).ChoicePictures is null, "can't take another question's picture");
            bank.Delete(q.Id);
            Check.True(!bank.TryGetPicture(keys[1]!, out _, out _), "deleted with the question");
            Directory.Delete(dir, true);
        });

        run("1%: everyone has a seat number, and a light goes out on the stage after the question that lost it", () =>
        {
            var t = new Table();
            Check.Equal("1,2,3", string.Join(',', t.S.Players.Select(p => p.Number)), "numbered as they join");
            t.Question(true, false, true);
            Check.True(t.S.Players[1].DroppedLast && !t.S.Players[0].DroppedLast, "just dropped");
            t.Question(true, false, true);
            Check.True(!t.S.Players[1].DroppedLast, "only the once");
        });

        run("1%: the bank saves, edits, imports, keeps pictures, and loads the starters", () =>
        {
            var dir = Directory.CreateTempSubdirectory("op").FullName;
            var bank = new FolderOnePercentContent(dir);
            var starters = bank.LoadStarters();
            Check.True(starters.Problems.Count == 0, string.Join("; ", starters.Problems));
            Check.Equal(60, starters.Added, "sixty starters");
            Check.Equal(60, bank.LoadStarters().Duplicates, "loading twice adds nothing");
            foreach (var percent in OnePercentRules.Ladder) Check.Equal(4, bank.Counts(percent).Total, $"{percent}% questions");
            foreach (var q in bank.Questions())
            {
                Check.True(OnePercentAnswers.Matches(q, q.Answer), $"answer matches itself: {q.Text}");
                if (q.Choices.Count > 0)
                    Check.Equal(1, q.Choices.Count(c => OnePercentAnswers.Matches(q, c)), $"one right choice: {q.Text}");
            }

            var added = bank.Add(new OpDraft(50, "What is in the picture?", "Cat", ["kitten"], []));
            Check.True(added.Ok, added.Error ?? "");
            Check.True(!bank.SetPicture(added.Id!, [1, 2, 3, 4]).Ok, "not a picture");
            byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
            Check.True(bank.SetPicture(added.Id!, png).Ok, "png");
            var key = bank.Questions().Single(q => q.Id == added.Id).Picture!;
            Check.True(bank.TryGetPicture(key, out _, out var type) && type == "image/png", "served");
            Check.True(!bank.TryGetPicture("../questions", out _, out _), "no path tricks");
            Check.True(bank.Update(added.Id!, new OpDraft(45, "Which pet?", "Cat", [], ["Cat", "Dog"])).Ok, "edit");
            Check.True(!bank.Add(new OpDraft(45, "Bad", "Cow", [], ["Cat", "Dog"])).Ok, "answer not a choice");
            Check.True(!bank.Add(new OpDraft(33, "Bad", "Cow", [], [])).Ok, "not a rung");

            bank.MarkUsed(added.Id!);
            var again = new FolderOnePercentContent(dir);
            Check.True(again.IsUsed(added.Id!) && again.Questions().Single(q => q.Id == added.Id).Picture == key, "reloaded");
            Check.Equal(60, again.RemoveStarters(), "starters removed");
            Check.Equal(1, again.Count, "mine stays");
            again.Delete(added.Id!);
            Check.True(!again.TryGetPicture(key, out _, out _), "picture deleted with it");

            var report = again.Import("# note\n40 | Q\\nline two | A | B; C\nnonsense\n");
            Check.True(report.Added == 1 && report.Problems.Count == 1, "import report");
            Check.True(again.Questions()[0].Text.Contains('\n') && again.Questions()[0].Accept.Count == 2, "import fields");
            Directory.Delete(dir, true);
        });
    }
}
