using BuzzerGames.Core.Zinger;

static class ZingerChecks
{
    static ZingerGame Game(int people, int bots, out List<Guid> t, int rounds = 3, int seed = 1)
    {
        var g = new ZingerGame("TEST", new Random(seed));
        t = [];
        for (var i = 0; i < people; i++) t.Add(g.JoinPlayer($"P{i}").Token);
        g.SetBots(t[0], bots);
        g.SetRounds(t[0], rounds);
        return g;
    }

    /// <summary>Plays to the end, everyone voting for the first answer they may.</summary>
    static void PlayOut(ZingerGame g, List<Guid> t)
    {
        for (var step = 0; step < 100000; step++)
        {
            var s = g.Snapshot();
            if (s.Phase == ZgPhase.GameOver) return;
            if (s.Phase == ZgPhase.Writing) foreach (var x in t) g.Submit(x, "ha");
            else if (s.Phase == ZgPhase.Voting) foreach (var x in t) g.Vote(x, s.Matchup, 0);
            else g.Next(t[0], s.Round, s.Matchup);
        }
        Check.True(false, "the game never ended");
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Zinger");

        run("Zinger: four players, computer players count, two people at least", () =>
        {
            var g = Game(3, 0, out var t);
            Check.True(!g.Start(t[0]).Ok, "three is not enough");
            g.SetBots(t[0], 1);
            Check.True(g.Start(t[0]).Ok, "three and a computer");
            var solo = Game(1, 2, out var s);
            Check.True(!solo.Start(s[0]).Ok, "one person can't");
        });

        run("Zinger: every size from 4 to 60 plays to the end, each writing once a round", () =>
        {
            for (var n = 4; n <= 60; n++)
            {
                var bots = n % 3;
                var g = Game(n - bots, bots, out var t, rounds: 2, seed: n);
                Check.True(g.Start(t[0]).Ok, $"start {n}");
                Check.Equal(n / 2, g.Snapshot().MatchupCount, "pairs, with one trio when odd");
                Check.Equal(n - bots, g.Snapshot().Waiting, "only people still to write");
                PlayOut(g, t);
                Check.True(g.Snapshot().Winners.Count >= 1, "a winner");
            }
        });

        run("Zinger: computer players use the two stored answers, and authors can't vote", () =>
        {
            var content = new ZgContent();
            var g = new ZingerGame("TEST", new Random(3), content);
            List<Guid> t = [g.JoinPlayer("A").Token, g.JoinPlayer("B").Token];
            g.SetBots(t[0], 2);
            g.SetRounds(t[0], 1);
            g.Start(t[0]);
            foreach (var x in t) g.Submit(x, "mine");
            var seen = 0;
            while (g.Snapshot().Phase != ZgPhase.GameOver)
            {
                var s = g.Snapshot();
                if (s.Phase == ZgPhase.Voting)
                {
                    Check.True(s.Entries.All(e => e.Author is null), "anonymous while voting");
                    foreach (var x in t)
                        if (g.Hand(x)!.IsAuthor) Check.True(!g.Vote(x, s.Matchup, 0).Ok, "no voting on your own");
                        else g.Vote(x, s.Matchup, 0);
                    continue;
                }
                var p = content.All().First(q => q.Prompt == s.Prompt);
                foreach (var e in s.Entries.Where(e => e.Author is "Zip" or "Zap"))
                {
                    Check.Equal(e.Author == "Zip" ? p.BotA : p.BotB, e.Text, "the stored answer");
                    seen++;
                }
                g.Next(t[0], s.Round, s.Matchup);
            }
            Check.Equal(2, seen, "both computer players answered");
        });

        run("Zinger: computer players vote, but never on their own setup", () =>
        {
            var botVotes = 0;
            for (var seed = 1; seed <= 20; seed++)
            {
                var g = Game(4, 2, out var t, rounds: 1, seed: seed);
                g.Start(t[0]);
                foreach (var x in t) g.Submit(x, "ha");
                while (g.Snapshot().Phase != ZgPhase.GameOver)
                {
                    var s = g.Snapshot();
                    if (s.Phase == ZgPhase.Voting) { g.SkipVoters(t[0], s.Matchup); continue; }
                    foreach (var e in s.Entries)
                    {
                        Check.True(!e.Voters.Contains(e.Author!), "no self votes");
                        botVotes += e.Voters.Count(v => v is "Zip" or "Zap");
                    }
                    Check.True(!s.Entries.Any(e => e.Author is "Zip") || !s.Entries.Any(e => e.Voters.Contains("Zip")), "an author doesn't vote");
                    g.Next(t[0], s.Round, s.Matchup);
                }
            }
            Check.True(botVotes > 20, "the computers voted");
        });

        run("Zinger: 100 a vote, 250 for a sweep, double in the last round", () =>
        {
            var g = Game(4, 0, out var t, rounds: 2);
            g.Start(t[0]);
            for (var round = 1; round <= 2; round++)
            {
                foreach (var x in t) g.Submit(x, "ha");
                var s = g.Snapshot();
                foreach (var x in t) g.Vote(x, s.Matchup, 0);
                var top = g.Snapshot().Entries[0];
                Check.True(top.Zinger, "both voters");
                Check.Equal((200 + 250) * round, top.Points, "points");
                while (g.Snapshot().Phase is ZgPhase.Result or ZgPhase.Voting)
                {
                    var n = g.Snapshot();
                    if (n.Phase == ZgPhase.Voting) g.SkipVoters(t[0], n.Matchup);
                    else g.Next(t[0], n.Round, n.Matchup);
                }
                if (round == 1) g.Next(t[0], 1, g.Snapshot().Matchup);
            }
            Check.True(g.Snapshot().Phase == ZgPhase.GameOver, "over");
        });

        run("Zinger editor: add, edit, remove, import, and it survives a restart", () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "zg" + Guid.NewGuid().ToString("N"));
            var c = new ZgContent(folder);
            var start = c.All().Count;
            Check.True(c.Save(null, "Setup one", "a", "b") is null, "added");
            Check.True(c.Save(null, "setup ONE", "a", "b") is not null, "no duplicates");
            Check.True(c.Save(null, "Setup two", "a", "") is not null, "needs two answers");
            Check.True(c.Save("z001", "Changed", "x", "y") is null, "edit a built-in");
            Check.True(c.Remove("z002") is null, "remove");
            Check.Equal(1, c.Import("Setup three | c | d\nbad line").Added, "import");
            var again = new ZgContent(folder);
            Check.Equal(start + 1, again.All().Count, "two added, one removed");
            Check.Equal("Changed", again.All().First(p => p.Id == "z001").Prompt, "edit kept");
            Directory.Delete(folder, true);
        });
    }
}
