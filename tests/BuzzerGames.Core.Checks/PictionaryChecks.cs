using BuzzerGames.Core.Jeopardy;
using BuzzerGames.Core.Pictionary;

/// <summary>A word bank for tests: thirty words of each kind, and a note of what was dealt and what was drawn.</summary>
sealed class FixedPictContent : IPictionaryContent
{
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);
    public int Picks { get; private set; }
    public List<string> Drawn { get; } = [];

    public static string Word(PictCategory c, int i) => $"{PictCategories.Letter(c)}-word-{i:00}";

    public string Pick(Random rng, PictCategory category, ICollection<string>? avoid = null)
    {
        Picks++;
        var fresh = Enumerable.Range(1, 30).Select(i => Word(category, i)).Where(w => !_used.Contains(w)).ToList();
        if (fresh.Count == 0)
        {
            foreach (var i in Enumerable.Range(1, 30)) _used.Remove(Word(category, i));
            fresh = Enumerable.Range(1, 30).Select(i => Word(category, i)).ToList();
        }
        return fresh[rng.Next(fresh.Count)];
    }

    public void MarkUsed(PictCategory category, string word)
    {
        _used.Add(word);
        Drawn.Add(word);
    }
}

/// <summary>A Pictionary game with a fake clock. Ann, Cy and Eve are team 0 (in that order); Bob, Dee and Fay are team 1.</summary>
sealed class PictTable
{
    public PictionaryGame Game { get; }
    public Guid Emcee { get; }
    public FixedPictContent Content { get; }
    public Dictionary<string, Guid> Tokens { get; } = [];
    public Dictionary<Guid, string> Names { get; } = [];
    public DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    public PictTable(int seed = 1, bool start = true)
    {
        Content = new FixedPictContent();
        Game = new PictionaryGame("TEST", Content, new Random(seed), () => Now);
        Emcee = Game.JoinEmcee().Token;
        foreach (var name in new[] { "Ann", "Bob", "Cy", "Dee", "Eve", "Fay" })
        {
            Tokens[name] = Game.JoinPlayer(name).Token;
            Names[Game.GetSeat(Tokens[name]).PlayerId!.Value] = name;
        }
        foreach (var (name, team) in new[] { ("Ann", 0), ("Bob", 1), ("Cy", 0), ("Dee", 1), ("Eve", 0), ("Fay", 1) })
            Check.Ok(Game.PickTeam(Tokens[name], team));
        if (start) Check.Ok(Game.Start(Emcee));
    }

    public PictSnapshot S => Game.Snapshot();

    public void Advance(int ms)
    {
        Now = Now.AddMilliseconds(ms);
        Game.Tick();
    }

    public Guid DrawerToken(int team)
    {
        var d = S.Drawers.First(x => x.Team == team);
        return Tokens[Names[d.PlayerId]];
    }

    public string DrawerName(int team) => Names[S.Drawers.First(x => x.Team == team).PlayerId];

    /// <summary>Everyone drawing taps ready, so the clock starts.</summary>
    public void BothReady()
    {
        foreach (var d in S.Drawers.ToList()) Check.Ok(Game.Ready(Tokens[Names[d.PlayerId]]));
        Check.Equal(PictPhase.Drawing, S.Phase, "drawing");
    }

    public Guid AnyOn(int team) => Tokens[Names.First(kv => S.Players.First(p => p.Id == kv.Key).Team == team).Value];

    /// <summary>Plays turns, with the active team winning each one, until the condition holds at the start of a turn.</summary>
    public void PlayUntil(Func<PictSnapshot, bool> condition, int maxTurns = 400)
    {
        for (var i = 0; i < maxTurns; i++)
        {
            var s = S;
            Check.Equal(PictPhase.Ready, s.Phase, "at the start of a turn");
            if (condition(s)) return;
            Check.Ok(Game.StartRound(Emcee));
            Check.Ok(Game.Award(Emcee, s.ActiveTeam));
            if (S.Phase == PictPhase.Roll) Check.Ok(Game.RollDie(Emcee));
            Check.Ok(Game.Continue(Emcee));
        }
        throw new Exception("never reached the situation looked for");
    }
}

static class PictionaryChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Pictionary");

        run("pictionary board: 55 squares from START (P) to FINISH (AP), colors repeating, each square touching the last", () =>
        {
            Check.Equal(55, PictionaryBoard.Squares, "squares");
            Check.Equal(PictCategory.PeoplePlacesAnimals, PictionaryBoard.CategoryAt(1), "START is a P");
            Check.Equal(PictCategory.AllPlay, PictionaryBoard.CategoryAt(55), "FINISH is an AP");
            var order = new[] { "P", "O", "A", "D", "AP" };
            for (var s = 1; s <= 55; s++)
                Check.Equal(order[(s - 1) % 5], PictCategories.Letter(PictionaryBoard.CategoryAt(s)), $"square {s}");
            var cells = new HashSet<(int, int)>();
            for (var s = 1; s <= 55; s++)
            {
                var (c, r) = PictionaryBoard.CellAt(s);
                Check.True(c >= 0 && c < PictionaryBoard.Columns && r >= 0 && r < PictionaryBoard.Rows, $"square {s} is on the grid");
                Check.True(cells.Add((c, r)), $"square {s} has a cell of its own");
                if (s > 1)
                {
                    var (pc, pr) = PictionaryBoard.CellAt(s - 1);
                    Check.Equal(1, Math.Abs(c - pc) + Math.Abs(r - pr), $"square {s} touches square {s - 1}");
                }
            }
        });

        run("pictionary words: 250 starters of each kind, none in two lists, and the bank remembers what was drawn", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "pict-check-" + Guid.NewGuid().ToString("N"));
            try
            {
                var bank = new FolderPictionaryContent(dir);
                var all = new List<string>();
                foreach (var c in PictCategories.All)
                {
                    Check.Equal(250, bank.Words(c).Count, PictCategories.Name(c) + " words");
                    all.AddRange(bank.Words(c));
                }
                Check.Equal(1250, all.Distinct(StringComparer.OrdinalIgnoreCase).Count(), "no word in two lists");

                var rng = new Random(3);
                var word = bank.Pick(rng, PictCategory.Object);
                Check.True(bank.Words(PictCategory.Object).Contains(word), "a word from the right list");
                bank.MarkUsed(PictCategory.Object, word);
                Check.Equal(1, bank.UsedCount(PictCategory.Object), "one used");
                for (var i = 0; i < 400; i++) Check.True(bank.Pick(rng, PictCategory.Object) != word, "a used word doesn't come back");

                var again = new FolderPictionaryContent(dir);
                Check.Equal(1, again.UsedCount(PictCategory.Object), "used words survive a restart");

                // Use up a whole list: it starts over rather than running dry.
                foreach (var w in bank.Words(PictCategory.Action)) bank.MarkUsed(PictCategory.Action, w);
                Check.Equal(250, bank.UsedCount(PictCategory.Action), "all used");
                var fresh = bank.Pick(rng, PictCategory.Action);
                Check.True(bank.Words(PictCategory.Action).Contains(fresh), "still deals a word");
                Check.Equal(0, bank.UsedCount(PictCategory.Action), "the list started over");

                Check.Equal(2, bank.Add(PictCategory.Difficult, "brand new one\n  spaced   out  \nbrand new one"), "two new words, the repeat ignored");
                Check.Equal(0, bank.Add(PictCategory.Object, "umbrella"), "a word already in another list");
                Check.Equal(0, bank.Add(PictCategory.Object, "BRAND NEW ONE"), "a word already in the bank, ignoring case");
                Check.True(bank.Remove(PictCategory.Difficult, "spaced out"), "removed");
                var reloaded = new FolderPictionaryContent(dir);
                Check.True(reloaded.Words(PictCategory.Difficult).Contains("brand new one") && !reloaded.Words(PictCategory.Difficult).Contains("spaced out"), "edits survive a restart");
                reloaded.ResetToStarters();
                Check.Equal(250, reloaded.Words(PictCategory.Difficult).Count, "back to the starters");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });

        run("pictionary lobby: two teams of at least two, drawing order is joining order, only the emcee starts", () =>
        {
            var t = new PictTable(start: false);
            var s = t.S;
            Check.Equal(PictPhase.Lobby, s.Phase, "lobby");
            Check.Equal("Ann,Cy,Eve", string.Join(",", s.Teams[0].Players.Select(p => p.Name)), "team 0 order");
            Check.Equal("Bob,Dee,Fay", string.Join(",", s.Teams[1].Players.Select(p => p.Name)), "team 1 order");
            Check.Fails(t.Game.Start(t.Tokens["Ann"]), "a player can't start");
            Check.Fails(t.Game.JoinPlayer("ann"), "a duplicate name");
            Check.Fails(t.Game.PickTeam(t.Tokens["Ann"], 2), "there are two teams");

            // Cy moves over, so team 0 is Ann and Eve, and Cy goes last on team 1.
            Check.Ok(t.Game.PickTeam(t.Tokens["Cy"], 1));
            Check.Equal("Ann,Eve", string.Join(",", t.S.Teams[0].Players.Select(p => p.Name)), "team 0 after Cy left");
            Check.Equal("Bob,Dee,Fay,Cy", string.Join(",", t.S.Teams[1].Players.Select(p => p.Name)), "Cy joined last");
            Check.Ok(t.Game.MovePlayer(t.Emcee, t.S.Teams[1].Players[3].Id, 0));
            Check.Equal("Ann,Eve,Cy", string.Join(",", t.S.Teams[0].Players.Select(p => p.Name)), "the emcee moved Cy back");

            Check.Ok(t.Game.MovePlayer(t.Emcee, t.S.Teams[0].Players[2].Id, 1));
            Check.Ok(t.Game.MovePlayer(t.Emcee, t.S.Teams[0].Players[1].Id, 1));
            Check.Fails(t.Game.Start(t.Emcee), "team 0 has only one player");
            Check.Ok(t.Game.MovePlayer(t.Emcee, t.S.Teams[1].Players[4].Id, 0));
            Check.Ok(t.Game.JoinPlayer("Gus"));
            Check.Fails(t.Game.Start(t.Emcee), "Gus hasn't picked a team");
            Check.Ok(t.Game.RemovePlayer(t.Emcee, t.S.Players.First(p => p.Name == "Gus").Id));
            Check.Ok(t.Game.SetTeamName(t.Emcee, 0, "The Sketchers"));
            Check.Fails(t.Game.SetTeamName(t.Emcee, 1, "the sketchers"), "teams need different names");
            Check.Ok(t.Game.SetDrawSeconds(t.Emcee, 45));
            Check.Fails(t.Game.SetDrawSeconds(t.Emcee, 5), "too short");
            Check.Ok(t.Game.Start(t.Emcee));
            Check.Fails(t.Game.JoinPlayer("Late"), "nobody joins once it has started");
            Check.Equal(45, t.S.DrawSeconds, "the drawing time");
            Check.Equal("The Sketchers", t.S.TeamName(0), "the new team name");
            Check.True(t.S.Teams.All(x => x.Square == 1), "both teams start on square 1");
        });

        run("pictionary round: the word is secret until the clock starts, and only the drawer (and emcee) see it", () =>
        {
            var t = new PictTable(seed: 4);
            t.PlayUntil(s => !s.AllPlay && s.Category == PictCategory.Object);
            var s = t.S;
            Check.Equal(PictPhase.Ready, s.Phase, "ready");
            var team = s.ActiveTeam;
            var other = t.AnyOn(1 - team);
            Check.Fails(t.Game.Ready(other), "the other team isn't drawing in a regular round");
            Check.True(t.Game.WordFor(t.DrawerToken(team)) is null, "the drawer doesn't see it before the clock");
            Check.True(t.Game.WordFor(t.Emcee) is { } early && early.Word.Length > 0, "the emcee does");
            Check.Equal(1, s.Drawers.Count, "one drawer");
            Check.True(s.RevealedWord is null, "not on the public screen");
            var drawnBefore = t.Content.Drawn.Count;
            t.BothReady();
            var word = t.Game.WordFor(t.DrawerToken(team));
            Check.True(word is { Word.Length: > 0 }, "the drawer sees the word once the clock runs");
            Check.True(t.Game.WordFor(other) is null, "the other team doesn't");
            Check.True(t.Game.WordFor(t.AnyOn(team) == t.DrawerToken(team) ? other : t.AnyOn(team)) is null, "a guesser doesn't");
            Check.True(t.S.RevealedWord is null, "still hidden on the public snapshot");
            Check.Equal(drawnBefore + 1, t.Content.Drawn.Count, "the word that is drawn is used up");
            Check.Equal(word!.Word, t.Content.Drawn[^1], "and it is the one that was shown");
            Check.True(t.Content.Picks >= 5, "a whole card was dealt");
        });

        run("pictionary round: guessing it earns a roll of the die, then the same team draws again with a new drawer", () =>
        {
            var t = new PictTable(seed: 5);
            t.PlayUntil(s => !s.AllPlay);
            var s = t.S;
            var team = s.ActiveTeam;
            var firstDrawer = t.DrawerName(team);
            t.BothReady();
            Check.Fails(t.Game.GotIt(t.AnyOn(team) == t.DrawerToken(team) ? t.AnyOn(1 - team) : t.AnyOn(team)), "a guesser can't say it");
            Check.Fails(t.Game.RollDie(t.Emcee), "nothing to roll yet");
            var before = t.S.Teams[team].Square;
            Check.Ok(t.Game.GotIt(t.DrawerToken(team)));
            Check.Equal(PictPhase.Roll, t.S.Phase, "roll the die");
            Check.Equal(team, t.S.WinnerTeam, "the team that guessed it");
            Check.Equal(PictOutcome.Won, t.S.Outcome!.Value, "won");
            Check.True(t.S.RevealedWord is { Length: > 0 }, "the word is revealed");
            Check.Fails(t.Game.Continue(t.Emcee), "no moving on before the roll");
            var rival = t.AnyOn(1 - team);
            Check.Fails(t.Game.RollDie(rival), "the other team can't roll");
            Check.Ok(t.Game.RollDie(t.AnyOn(team)));
            Check.Fails(t.Game.RollDie(t.Emcee), "one roll only");
            var roll = t.S.Roll!.Value;
            Check.True(roll is >= 1 and <= 6, "a six-sided die");
            Check.Equal(Math.Min(before + roll, 55), t.S.Teams[team].Square, "the team moved that far");
            Check.Equal(before, t.S.RollFrom, "from");
            Check.Fails(t.Game.Continue(rival), "the other team can't move things along");
            Check.Ok(t.Game.Continue(t.AnyOn(team)));
            Check.Equal(PictPhase.Ready, t.S.Phase, "next drawing");
            Check.Equal(team, t.S.ActiveTeam, "the same team goes again");
            Check.True(t.S.Drawers.Any(d => d.Team == team && t.Names[d.PlayerId] != firstDrawer), "a different teammate draws");
        });

        run("pictionary round: running out of time passes the turn without moving anyone", () =>
        {
            var t = new PictTable(seed: 6);
            t.PlayUntil(s => !s.AllPlay);
            var team = t.S.ActiveTeam;
            var squares = t.S.Teams.Select(x => x.Square).ToList();
            t.BothReady();
            Check.True(t.S.Running && t.S.MsLeft == 60_000, "the clock is running");
            t.Advance(30_000);
            Check.Equal(30_000, t.S.MsLeft, "half way");
            t.Advance(30_001);
            Check.Equal(PictPhase.Result, t.S.Phase, "time up");
            Check.Equal(PictOutcome.TimedOut, t.S.Outcome!.Value, "timed out");
            Check.Equal(1 - team, t.S.NextTeam, "the turn passes");
            Check.True(t.S.RevealedWord is { Length: > 0 }, "the word is shown");
            Check.Equal(string.Join(",", squares), string.Join(",", t.S.Teams.Select(x => x.Square)), "nobody moved");
            Check.Fails(t.Game.Continue(t.AnyOn(team)), "the team that lost its turn can't continue");
            Check.Ok(t.Game.Continue(t.AnyOn(1 - team)));
            Check.Equal(1 - team, t.S.ActiveTeam, "the other team is up");
        });

        run("pictionary clock: pause stops it, the emcee can award or void a round, swap a drawer, or deal a new card", () =>
        {
            var t = new PictTable(seed: 7);
            t.PlayUntil(s => !s.AllPlay);
            var team = t.S.ActiveTeam;

            var firstName = t.DrawerName(team);
            Check.Ok(t.Game.SwapDrawer(t.Emcee, team));
            Check.True(t.DrawerName(team) != firstName, "the next teammate draws");
            Check.Fails(t.Game.SwapDrawer(t.Emcee, 1 - team), "the other team isn't drawing");
            var oldWord = t.Game.WordFor(t.Emcee)!.Word;
            Check.Ok(t.Game.NewCard(t.Emcee));
            Check.Equal(PictPhase.Ready, t.S.Phase, "still before the clock");
            _ = oldWord;
            Check.Fails(t.Game.Pause(t.Emcee), "nothing to pause yet");
            if (t.S.AllPlay) return;

            Check.Ok(t.Game.StartRound(t.Emcee));
            Check.Fails(t.Game.SwapDrawer(t.Emcee, team), "too late to swap");
            Check.Fails(t.Game.NewCard(t.Emcee), "too late for a new card");
            t.Advance(10_000);
            Check.Ok(t.Game.Pause(t.Emcee));
            Check.True(t.S.Paused && !t.S.Running, "paused");
            Check.Fails(t.Game.Draw(t.DrawerToken(team), 1, "#111111", 0.01, [0.1f, 0.1f], true), "no drawing while paused");
            t.Advance(120_000);
            Check.Equal(PictPhase.Drawing, t.S.Phase, "paused clocks don't run out");
            Check.Equal(50_000, t.S.MsLeft, "the time left is kept");
            Check.Ok(t.Game.Resume(t.Emcee));
            t.Advance(49_000);
            Check.Equal(1_000, t.S.MsLeft, "running again");
            Check.Fails(t.Game.Award(t.Tokens["Ann"], team), "only the emcee awards");
            Check.Fails(t.Game.Award(t.Emcee, 1 - team), "the other team wasn't drawing");
            Check.Ok(t.Game.Award(t.Emcee, null));
            Check.Equal(PictOutcome.TimedOut, t.S.Outcome!.Value, "nobody got it");
            Check.Equal(1 - team, t.S.NextTeam, "the turn passes");
        });

        run("pictionary all play: both teams draw the same word, whichever drawer taps first wins", () =>
        {
            var t = new PictTable(seed: 8);
            t.PlayUntil(s => s.AllPlay);
            var s = t.S;
            Check.Equal(2, s.Drawers.Count, "both teams draw");
            var team = s.ActiveTeam;
            var wordA = t.Game.WordFor(t.Emcee)!;
            Check.True(wordA.AllPlay, "marked all play");

            var a = t.DrawerToken(team);
            var b = t.DrawerToken(1 - team);
            Check.Ok(t.Game.Ready(a));
            Check.Equal(PictPhase.Ready, t.S.Phase, "waiting for the other drawer");
            Check.True(t.S.Drawers.First(d => d.Team == team).Ready && !t.S.Drawers.First(d => d.Team == 1 - team).Ready, "one ready, one not");
            Check.Ok(t.Game.Ready(b));
            Check.Equal(PictPhase.Drawing, t.S.Phase, "both ready, so go");
            Check.Equal(wordA.Word, t.Game.WordFor(a)!.Word, "the same word for both");
            Check.Equal(wordA.Word, t.Game.WordFor(b)!.Word, "the same word for both");
            Check.Equal(1, t.Content.Drawn.Count(w => w == wordA.Word), "it is used up once");
        });

        run("pictionary all play: the other team stealing gets the turn but no move; the active team winning rolls", () =>
        {
            for (var seed = 1; seed <= 6; seed++)
            {
                var t = new PictTable(seed: seed);
                t.PlayUntil(s => s.AllPlay && s.Teams[s.ActiveTeam].Square < 50);
                var team = t.S.ActiveTeam;
                var squares = t.S.Teams.Select(x => x.Square).ToList();
                var mine = t.DrawerToken(team);
                var rival = t.DrawerToken(1 - team);
                t.BothReady();
                Check.Ok(t.Game.GotIt(rival));
                Check.Equal(PictPhase.Result, t.S.Phase, "no roll for a steal");
                Check.Equal(PictOutcome.Stolen, t.S.Outcome!.Value, "stolen");
                Check.Equal(1 - team, t.S.WinnerTeam, "the other team");
                Check.Equal(1 - team, t.S.NextTeam, "and they take the turn");
                Check.Equal(string.Join(",", squares), string.Join(",", t.S.Teams.Select(x => x.Square)), "nobody moved");
                Check.Fails(t.Game.GotIt(mine), "a second claim is too late");
                Check.Ok(t.Game.Continue(t.Emcee));
                Check.Equal(1 - team, t.S.ActiveTeam, "the stealer draws next");

                // And the other way round: the team whose turn it was gets it first.
                t.PlayUntil(s => s.AllPlay && s.Teams[s.ActiveTeam].Square < 50);
                var up = t.S.ActiveTeam;
                t.BothReady();
                Check.Ok(t.Game.GotIt(t.DrawerToken(up)));
                Check.Equal(PictPhase.Roll, t.S.Phase, "the team that was up rolls");
                Check.Equal(up, t.S.WinnerTeam, "them");
            }
        });

        run("pictionary all play: some ordinary squares are all plays too (the diamond), but not most", () =>
        {
            var t = new PictTable(seed: 9);
            var diamonds = 0;
            var ordinary = 0;
            for (var i = 0; i < 300; i++)
            {
                var s = t.S;
                if (s.Phase != PictPhase.Ready) break;
                if (s.Category != PictCategory.AllPlay)
                {
                    ordinary++;
                    if (s.AllPlay) diamonds++;
                }
                else Check.True(s.AllPlay, "an AP square is always an all play");
                Check.Ok(t.Game.StartRound(t.Emcee));
                Check.Ok(t.Game.Award(t.Emcee, null));   // nobody gets it, so nobody moves and the turn just passes
                Check.Ok(t.Game.Continue(t.Emcee));
            }
            // On square 1 (a P) every turn is ordinary, so all 300 are, and about 1.5 of the 4 ordinary kinds carry a diamond.
            Check.True(ordinary >= 290, "all turns on an ordinary square");
            var share = diamonds / (double)ordinary;
            Check.True(share > 0.25 && share < 0.5, $"about 37% of ordinary words are diamonds ({share:P0})");
        });

        run("pictionary words: only the word that is drawn is used up, not the others dealt on the card", () =>
        {
            var t = new PictTable(seed: 10);
            for (var i = 0; i < 12; i++)
            {
                Check.Ok(t.Game.StartRound(t.Emcee));
                Check.Ok(t.Game.Award(t.Emcee, null));
                Check.Ok(t.Game.Continue(t.Emcee));
            }
            Check.Equal(12, t.Content.Drawn.Count, "one word per drawing");
            Check.True(t.Content.Picks >= 13 * 5, "a card of five was dealt each time");
            Check.Equal(12, t.Content.Drawn.Distinct().Count(), "and none repeated");
        });

        run("pictionary finish: standing on the finish square, winning the all play wins the game; a steal doesn't", () =>
        {
            for (var seed = 1; seed <= 5; seed++)
            {
                var t = new PictTable(seed: seed);
                t.PlayUntil(s => s.Teams[s.ActiveTeam].Square == 55 && s.Teams[1 - s.ActiveTeam].Square < 55);
                var s = t.S;
                var team = s.ActiveTeam;
                Check.Equal(PictCategory.AllPlay, s.Category!.Value, "the finish is an AP");
                Check.True(s.AllPlay, "an all play");
                t.BothReady();

                // The other team gets it first: they steal the turn, the game goes on.
                Check.Ok(t.Game.GotIt(t.DrawerToken(1 - team)));
                Check.Equal(PictPhase.Result, t.S.Phase, "a steal doesn't end it");
                Check.Equal(55, t.S.Teams[team].Square, "still on the finish");
                Check.Ok(t.Game.Continue(t.Emcee));
                Check.Equal(1 - team, t.S.ActiveTeam, "the stealer is up");

                // They fail; it comes back to the team on the finish square, who win it.
                Check.Ok(t.Game.StartRound(t.Emcee));
                Check.Ok(t.Game.Award(t.Emcee, null));
                Check.Ok(t.Game.Continue(t.Emcee));
                Check.Equal(team, t.S.ActiveTeam, "back to the team on the finish");
                Check.True(t.S.AllPlay, "the finish is always an all play");
                t.BothReady();
                Check.Ok(t.Game.GotIt(t.DrawerToken(team)));
                Check.Equal(PictPhase.GameOver, t.S.Phase, "game over");
                Check.Equal(team, t.S.WinnerTeam, "the team on the finish wins");
                Check.Fails(t.Game.Continue(t.Emcee), "nothing to continue");
                Check.Ok(t.Game.BackToLobby(t.Emcee));
                Check.Equal(PictPhase.Lobby, t.S.Phase, "lobby");
                Check.True(t.S.Teams.All(x => x.Square == 1), "squares reset");
                Check.Equal(3, t.S.Teams[0].Players.Count, "teams kept");
                Check.Ok(t.Game.Start(t.Emcee));
            }
        });

        run("pictionary drawing: only the drawer draws; strokes are checked, capped, relayed, undone and replayed", () =>
        {
            var t = new PictTable(seed: 11);
            t.PlayUntil(s => !s.AllPlay);
            var team = t.S.ActiveTeam;
            var drawer = t.DrawerToken(team);
            var guesser = t.AnyOn(team) == drawer ? t.AnyOn(1 - team) : t.AnyOn(team);

            Check.Fails(t.Game.Draw(drawer, 1, "#111111", 0.01, [0.1f, 0.1f], true), "not before the clock starts");
            t.BothReady();
            var seen = new List<PictDraw>();
            var changes = 0;
            t.Game.Drawn += seen.Add;
            t.Game.Changed += () => changes++;
            var version = t.S.Version;

            Check.Fails(t.Game.Draw(guesser, 1, "#111111", 0.01, [0.1f, 0.1f], true), "a guesser can't draw");
            Check.Fails(t.Game.Draw(drawer, 1, "red", 0.01, [0.1f, 0.1f], true), "a bad color");
            Check.Fails(t.Game.Draw(drawer, 1, "#111111", 0.01, [0.1f], true), "an odd number of coordinates");
            Check.Fails(t.Game.Draw(drawer, 1, "#111111", 0.01, [], true), "no points");
            Check.Fails(t.Game.Draw(drawer, 1, "#111111", 0.01, new float[PictionaryGame.MaxPointsPerCall * 2 + 2], true), "too many at once");
            Check.Fails(t.Game.Draw(drawer, 9, "#111111", 0.01, [0.1f, 0.1f], false), "continuing a stroke that was never started");

            Check.Ok(t.Game.Draw(drawer, 1, "#D62828", 0.02, [0.1f, 0.2f, 0.3f, 0.4f], true));
            Check.Ok(t.Game.Draw(drawer, 1, "#d62828", 0.02, [0.5f, 0.6f], false));
            Check.Fails(t.Game.Draw(drawer, 1, "#111111", 0.01, [0.1f, 0.1f], true), "a stroke id can't be reused");
            Check.Ok(t.Game.Draw(drawer, 2, "#111111", 5.0, [-1f, 2f, float.NaN, 0.5f], true));
            Check.Equal(3, seen.Count, "each change is relayed");
            Check.Equal(0, seen[0].From, "the first points of a stroke");
            Check.Equal(4, seen[1].From, "the next points start after them");
            Check.Equal(PictionaryGame.MaxPenWidth, seen[2].Width, "a silly pen width is limited");
            Check.True(seen[2].Xy.SequenceEqual(new[] { 0f, 1f, 0f, 0.5f }), "points are kept on the canvas");
            Check.Equal(team, seen[0].Team, "which team's canvas");
            Check.Equal(0, changes, "drawing doesn't redraw whole screens");
            Check.Equal(version, t.S.Version, "or touch the game's version");

            var canvas = t.Game.GetCanvas(team);
            Check.Equal(2, canvas.Strokes.Count, "two strokes");
            Check.Equal(6, canvas.Strokes[0].Xy.Length, "the first stroke is all there");
            Check.Equal(0, t.Game.GetCanvas(1 - team).Strokes.Count, "the other team's canvas is empty");

            Check.Fails(t.Game.UndoStroke(guesser), "a guesser can't undo");
            Check.Ok(t.Game.UndoStroke(drawer));
            Check.Equal(PictDrawKind.Undo, seen[^1].Kind, "undo is relayed");
            Check.Equal(2, seen[^1].StrokeId, "the last stroke went");
            Check.Equal(1, t.Game.GetCanvas(team).Strokes.Count, "one left");
            Check.Ok(t.Game.ClearCanvas(drawer));
            Check.Equal(PictDrawKind.Clear, seen[^1].Kind, "clear is relayed");
            Check.Equal(0, t.Game.GetCanvas(team).Strokes.Count, "empty");
            Check.Fails(t.Game.UndoStroke(drawer), "nothing to undo");

            Check.Ok(t.Game.Draw(drawer, 3, "#111111", 0.01, [0.1f, 0.1f], true));
            t.Advance(61_000);
            Check.Equal(PictPhase.Result, t.S.Phase, "time up");
            Check.Fails(t.Game.Draw(drawer, 3, "#111111", 0.01, [0.2f, 0.2f], false), "no drawing after time is up");
            var old = t.Game.GetCanvas(team).RoundId;
            Check.Ok(t.Game.Continue(t.Emcee));
            Check.True(t.Game.GetCanvas(team).RoundId != old && t.Game.GetCanvas(team).Strokes.Count == 0, "a new round starts on a blank canvas");
        });

        run("pictionary drawing: in an all play both teams have a canvas, and each only draws on its own", () =>
        {
            var t = new PictTable(seed: 12);
            t.PlayUntil(s => s.AllPlay);
            t.BothReady();
            var a = t.DrawerToken(0);
            var b = t.DrawerToken(1);
            Check.Ok(t.Game.Draw(a, 1, "#111111", 0.01, [0.1f, 0.1f, 0.2f, 0.2f], true));
            Check.Ok(t.Game.Draw(b, 1, "#1d4ed8", 0.01, [0.9f, 0.9f], true));
            Check.Equal(1, t.Game.GetCanvas(0).Strokes.Count, "team 0's canvas");
            Check.Equal(1, t.Game.GetCanvas(1).Strokes.Count, "team 1's canvas");
            Check.Equal("#111111", t.Game.GetCanvas(0).Strokes[0].Color, "its own color");
            Check.Equal("#1d4ed8", t.Game.GetCanvas(1).Strokes[0].Color, "its own color");
            Check.Fails(t.Game.UndoStroke(t.AnyOn(0) == a ? t.AnyOn(1) : t.AnyOn(0)), "a guesser can't undo");
        });

        run("pictionary room manager: four-letter codes with no vowels, found in any case", () =>
        {
            var rooms = new PictionaryRoomManager(new FixedPictContent());
            for (var i = 0; i < 40; i++)
            {
                var game = rooms.Create();
                Check.Equal(4, game.Code.Length, "length");
                Check.True(game.Code.All(c => !"AEIOU".Contains(c)), "no vowels");
                Check.True(rooms.Find(game.Code.ToLowerInvariant()) == game, "found in lowercase");
            }
            Check.True(rooms.Find("NOPE") is null && rooms.Find(null) is null, "unknown codes");
        });

        run("pictionary fuzz: whole games played at random always end, and nothing goes out of range", () =>
        {
            for (var seed = 1; seed <= 40; seed++)
            {
                var t = new PictTable(seed: seed);
                var rng = new Random(seed * 13);
                var steps = 0;
                while (t.S.Phase != PictPhase.GameOver && steps++ < 20_000)
                {
                    var s = t.S;
                    Check.True(s.Teams.All(x => x.Square is >= 1 and <= 55), "squares in range");
                    if (s.Phase is PictPhase.Ready or PictPhase.Drawing)
                        Check.True(s.Drawers.Count == (s.AllPlay ? 2 : 1) && s.Drawers.Any(d => d.Team == s.ActiveTeam), "the right drawers");
                    switch (s.Phase)
                    {
                        case PictPhase.Ready:
                            if (rng.Next(6) == 0) Check.Ok(t.Game.SwapDrawer(t.Emcee, s.ActiveTeam));
                            if (rng.Next(6) == 0) Check.Ok(t.Game.NewCard(t.Emcee));
                            if (rng.Next(2) == 0) t.BothReady(); else Check.Ok(t.Game.StartRound(t.Emcee));
                            break;
                        case PictPhase.Drawing:
                            var d = s.Drawers[rng.Next(s.Drawers.Count)];
                            var token = t.Tokens[t.Names[d.PlayerId]];
                            t.Game.Draw(token, rng.Next(1000), "#111111", 0.01, [0.5f, 0.5f], true);
                            t.Now = t.Now.AddMilliseconds(rng.Next(500, 25_000));
                            if (t.S.Phase != PictPhase.Drawing) break;   // time ran out while we weren't looking
                            switch (rng.Next(5))
                            {
                                case 0: Check.Ok(t.Game.GotIt(token)); break;
                                case 1: Check.Ok(t.Game.Award(t.Emcee, s.Drawers[rng.Next(s.Drawers.Count)].Team)); break;
                                case 2: t.Game.Pause(t.Emcee); t.Now = t.Now.AddSeconds(30); t.Game.Resume(t.Emcee); break;
                                default: t.Game.Tick(); break;
                            }
                            break;
                        case PictPhase.Roll:
                            Check.Ok(t.Game.RollDie(rng.Next(2) == 0 ? t.Emcee : t.AnyOn(s.WinnerTeam)));
                            Check.Ok(t.Game.Continue(t.Emcee));
                            break;
                        case PictPhase.Result:
                            Check.Ok(t.Game.Continue(t.AnyOn(s.NextTeam)));
                            break;
                        default:
                            throw new Exception("unexpected phase " + s.Phase);
                    }
                }
                Check.Equal(PictPhase.GameOver, t.S.Phase, $"seed {seed} finished");
            }
        });
    }
}
