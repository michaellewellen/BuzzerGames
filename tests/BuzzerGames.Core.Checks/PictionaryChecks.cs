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
    /// <summary>Any player will do for things anyone may do (starting the game, dealing a card).</summary>
    public Guid Host { get; private set; }
    public FixedPictContent Content { get; }
    public Dictionary<string, Guid> Tokens { get; } = [];
    public Dictionary<Guid, string> Names { get; } = [];
    public DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    public PictTable(int seed = 1, bool start = true)
    {
        Content = new FixedPictContent();
        Game = new PictionaryGame("TEST", Content, new Random(seed), () => Now);
        foreach (var name in new[] { "Ann", "Bob", "Cy", "Dee", "Eve", "Fay" })
        {
            Tokens[name] = Game.JoinPlayer(name).Token;
            Names[Game.GetSeat(Tokens[name]).PlayerId!.Value] = name;
        }
        foreach (var (name, team) in new[] { ("Ann", 0), ("Bob", 1), ("Cy", 0), ("Dee", 1), ("Eve", 0), ("Fay", 1) })
            Check.Ok(Game.PickTeam(Tokens[name], team));
        Host = Tokens["Ann"];
        if (start) Check.Ok(Game.Start(Host));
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

    /// <summary>The other team judges: someone on it says "they got it". In an all play it is whoever is on the opposite team to the winner.</summary>
    public void Win(int team)
    {
        Check.True(S.AllPlay || team == S.ActiveTeam, "only the drawing team can win an ordinary round");
        Check.Ok(Game.TheyGotIt(AnyOn(1 - team)));
    }

    /// <summary>Nobody gets it: the clock runs out and the turn passes on.</summary>
    public void PassTurn()
    {
        Check.Ok(Game.StartRound(Host));
        Advance(S.DrawSeconds * 1000 + 1);
        Check.Equal(PictOutcome.TimedOut, S.Outcome!.Value, "timed out");
        Check.Ok(Game.Continue(AnyOn(S.NextTeam)));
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
            Check.Ok(Game.StartRound(Host));
            Win(s.ActiveTeam);
            if (S.Phase == PictPhase.Roll) Check.Ok(Game.RollDie(AnyOn(S.WinnerTeam)));
            Check.Ok(Game.Continue(AnyOn(S.NextTeam)));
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

        run("pictionary lobby: two teams of at least two, drawing order is joining order, anyone can start", () =>
        {
            var t = new PictTable(start: false);
            var s = t.S;
            Check.Equal(PictPhase.Lobby, s.Phase, "lobby");
            Check.Equal("Ann,Cy,Eve", string.Join(",", s.Teams[0].Players.Select(p => p.Name)), "team 0 order");
            Check.Equal("Bob,Dee,Fay", string.Join(",", s.Teams[1].Players.Select(p => p.Name)), "team 1 order");
            Check.Fails(t.Game.Start(Guid.NewGuid()), "a stranger can't start");
            Check.Fails(t.Game.JoinPlayer("ann"), "a duplicate name");
            Check.Fails(t.Game.PickTeam(t.Tokens["Ann"], 2), "there are two teams");

            // Cy moves over, so team 0 is Ann and Eve, and Cy goes last on team 1.
            Check.Ok(t.Game.PickTeam(t.Tokens["Cy"], 1));
            Check.Equal("Ann,Eve", string.Join(",", t.S.Teams[0].Players.Select(p => p.Name)), "team 0 after Cy left");
            Check.Equal("Bob,Dee,Fay,Cy", string.Join(",", t.S.Teams[1].Players.Select(p => p.Name)), "Cy joined last");
            Check.Ok(t.Game.MovePlayer(t.Host, t.S.Teams[1].Players[3].Id, 0));
            Check.Equal("Ann,Eve,Cy", string.Join(",", t.S.Teams[0].Players.Select(p => p.Name)), "the emcee moved Cy back");

            Check.Ok(t.Game.MovePlayer(t.Host, t.S.Teams[0].Players[2].Id, 1));
            Check.Ok(t.Game.MovePlayer(t.Host, t.S.Teams[0].Players[1].Id, 1));
            Check.Fails(t.Game.Start(t.Host), "team 0 has only one player");
            Check.Ok(t.Game.MovePlayer(t.Host, t.S.Teams[1].Players[4].Id, 0));
            Check.Ok(t.Game.JoinPlayer("Gus"));
            Check.Fails(t.Game.Start(t.Host), "Gus hasn't picked a team");
            Check.Ok(t.Game.RemovePlayer(t.Host, t.S.Players.First(p => p.Name == "Gus").Id));
            Check.Ok(t.Game.SetTeamName(t.Host, 0, "The Sketchers"));
            Check.Fails(t.Game.SetTeamName(t.Host, 1, "the sketchers"), "teams need different names");
            Check.Ok(t.Game.SetDrawSeconds(t.Host, 45));
            Check.Fails(t.Game.SetDrawSeconds(t.Host, 5), "too short");
            Check.Ok(t.Game.Start(t.Host));
            Check.Fails(t.Game.JoinPlayer("Late"), "nobody joins once it has started");
            Check.Equal(45, t.S.DrawSeconds, "the drawing time");
            Check.Equal("The Sketchers", t.S.TeamName(0), "the new team name");
            Check.True(t.S.Teams.All(x => x.Square == 1), "both teams start on square 1");
        });

        run("pictionary round: the word is secret until the clock starts; then only the drawer and the judging team see it", () =>
        {
            var t = new PictTable(seed: 4);
            t.PlayUntil(s => !s.AllPlay && s.Category == PictCategory.Object);
            var s = t.S;
            Check.Equal(PictPhase.Ready, s.Phase, "ready");
            var team = s.ActiveTeam;
            var other = t.AnyOn(1 - team);
            Check.Fails(t.Game.Ready(other), "the other team isn't drawing in a regular round");
            Check.True(t.Game.WordFor(t.DrawerToken(team)) is null, "the drawer doesn't see it before the clock");
            Check.True(t.Game.WordFor(other) is null, "the judging team doesn't see it before the clock either");
            Check.Equal(1, s.Drawers.Count, "one drawer");
            Check.True(s.RevealedWord is null, "not on the public screen");
            var drawnBefore = t.Content.Drawn.Count;
            t.BothReady();
            var word = t.Game.WordFor(t.DrawerToken(team));
            Check.True(word is { Word.Length: > 0 }, "the drawer sees the word once the clock runs");
            Check.True(t.Game.WordFor(other) is { } judged && judged.Word == word.Word, "the other team judges, so it sees the word");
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
            Check.Fails(t.Game.TheyGotIt(t.AnyOn(team)), "the drawing team can't judge itself");
            Check.Fails(t.Game.TheyGotIt(Guid.NewGuid()), "and a stranger can't judge");
            Check.Fails(t.Game.RollDie(t.AnyOn(team)), "nothing to roll yet");
            var before = t.S.Teams[team].Square;
            Check.Ok(t.Game.TheyGotIt(t.AnyOn(1 - team)));
            Check.Equal(PictPhase.Roll, t.S.Phase, "roll the die");
            Check.Equal(team, t.S.WinnerTeam, "the team that guessed it");
            Check.Equal(PictOutcome.Won, t.S.Outcome!.Value, "won");
            Check.True(t.S.RevealedWord is { Length: > 0 }, "the word is revealed");
            Check.Fails(t.Game.Continue(t.AnyOn(team)), "no moving on before the roll");
            var rival = t.AnyOn(1 - team);
            Check.Fails(t.Game.RollDie(rival), "the other team can't roll");
            Check.Ok(t.Game.RollDie(t.AnyOn(team)));
            Check.Fails(t.Game.RollDie(t.AnyOn(team)), "one roll only");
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

        run("pictionary lobby tools: anyone can swap an absent drawer or deal a new card, but only before the clock starts", () =>
        {
            var t = new PictTable(seed: 7);
            t.PlayUntil(s => !s.AllPlay);
            var team = t.S.ActiveTeam;

            var firstName = t.DrawerName(team);
            Check.Ok(t.Game.SwapDrawer(t.Host, team));
            Check.True(t.DrawerName(team) != firstName, "the next teammate draws");
            Check.Fails(t.Game.SwapDrawer(t.Host, 1 - team), "the other team isn't drawing");
            Check.Fails(t.Game.SwapDrawer(Guid.NewGuid(), team), "a stranger can't");
            Check.Ok(t.Game.NewCard(t.Host));
            Check.Equal(PictPhase.Ready, t.S.Phase, "still before the clock");
            if (t.S.AllPlay) return;

            Check.Ok(t.Game.StartRound(t.Host));
            Check.Fails(t.Game.SwapDrawer(t.Host, team), "too late to swap");
            Check.Fails(t.Game.NewCard(t.Host), "too late for a new card");
            t.Advance(59_000);
            Check.Equal(1_000, t.S.MsLeft, "the clock ran");
            Check.Ok(t.Game.TheyGotIt(t.AnyOn(1 - team)));
            Check.Equal(PictPhase.Roll, t.S.Phase, "judged just in time");
        });

        run("pictionary all play: both teams draw the same word, whichever drawer taps first wins", () =>
        {
            var t = new PictTable(seed: 8);
            t.PlayUntil(s => s.AllPlay);
            var s = t.S;
            Check.Equal(2, s.Drawers.Count, "both teams draw");
            var team = s.ActiveTeam;
            var a = t.DrawerToken(team);
            var b = t.DrawerToken(1 - team);
            Check.Ok(t.Game.Ready(a));
            Check.Equal(PictPhase.Ready, t.S.Phase, "waiting for the other drawer");
            Check.True(t.S.Drawers.First(d => d.Team == team).Ready && !t.S.Drawers.First(d => d.Team == 1 - team).Ready, "one ready, one not");
            Check.Ok(t.Game.Ready(b));
            Check.Equal(PictPhase.Drawing, t.S.Phase, "both ready, so go");
            var wordA = t.Game.WordFor(a)!;
            Check.True(wordA.AllPlay, "marked all play");
            Check.Equal(wordA.Word, t.Game.WordFor(b)!.Word, "the same word for both");
            Check.True(t.Tokens.Values.Where(tok => tok != a && tok != b).All(tok => t.Game.WordFor(tok) is null), "guessers never see it, even though each team judges the other");
            // Each team can tap "they got it" when the other team says the word; here the team that was up says the other got it first.
            Check.Fails(t.Game.TheyGotIt(Guid.NewGuid()), "a stranger can't judge");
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
                t.BothReady();
                Check.Ok(t.Game.TheyGotIt(t.AnyOn(team)));   // the team that was up says the other team got it
                Check.Equal(PictPhase.Result, t.S.Phase, "no roll for a steal");
                Check.Equal(PictOutcome.Stolen, t.S.Outcome!.Value, "stolen");
                Check.Equal(1 - team, t.S.WinnerTeam, "the other team");
                Check.Equal(1 - team, t.S.NextTeam, "and they take the turn");
                Check.Equal(string.Join(",", squares), string.Join(",", t.S.Teams.Select(x => x.Square)), "nobody moved");
                Check.Fails(t.Game.TheyGotIt(t.AnyOn(1 - team)), "a second claim is too late");
                Check.Ok(t.Game.Continue(t.AnyOn(1 - team)));
                Check.Equal(1 - team, t.S.ActiveTeam, "the stealer draws next");

                // And the other way round: the team whose turn it was gets it first.
                t.PlayUntil(s => s.AllPlay && s.Teams[s.ActiveTeam].Square < 50);
                var up = t.S.ActiveTeam;
                t.BothReady();
                Check.Ok(t.Game.TheyGotIt(t.AnyOn(1 - up)));   // the other team says the team that was up got it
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
                t.PassTurn();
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
                t.PassTurn();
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
                Check.Ok(t.Game.TheyGotIt(t.AnyOn(team)));
                Check.Equal(PictPhase.Result, t.S.Phase, "a steal doesn't end it");
                Check.Equal(55, t.S.Teams[team].Square, "still on the finish");
                Check.Ok(t.Game.Continue(t.AnyOn(1 - team)));
                Check.Equal(1 - team, t.S.ActiveTeam, "the stealer is up");

                // They fail; it comes back to the team on the finish square, who win it.
                t.PassTurn();
                Check.Equal(team, t.S.ActiveTeam, "back to the team on the finish");
                Check.True(t.S.AllPlay, "the finish is always an all play");
                t.BothReady();
                Check.Ok(t.Game.TheyGotIt(t.AnyOn(1 - team)));
                Check.Equal(PictPhase.GameOver, t.S.Phase, "game over");
                Check.Equal(team, t.S.WinnerTeam, "the team on the finish wins");
                Check.Fails(t.Game.Continue(t.Host), "nothing to continue");
                Check.Ok(t.Game.BackToLobby(t.Host));
                Check.Equal(PictPhase.Lobby, t.S.Phase, "lobby");
                Check.True(t.S.Teams.All(x => x.Square == 1), "squares reset");
                Check.Equal(3, t.S.Teams[0].Players.Count, "teams kept");
                Check.Ok(t.Game.Start(t.Host));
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
            Check.Ok(t.Game.Continue(t.AnyOn(t.S.NextTeam)));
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
                            if (rng.Next(6) == 0) Check.Ok(t.Game.SwapDrawer(t.Host, s.ActiveTeam));
                            if (rng.Next(6) == 0) Check.Ok(t.Game.NewCard(t.Host));
                            if (rng.Next(2) == 0) t.BothReady(); else Check.Ok(t.Game.StartRound(t.Host));
                            break;
                        case PictPhase.Drawing:
                            var d = s.Drawers[rng.Next(s.Drawers.Count)];
                            var token = t.Tokens[t.Names[d.PlayerId]];
                            t.Game.Draw(token, rng.Next(1000), "#111111", 0.01, [0.5f, 0.5f], true);
                            t.Now = t.Now.AddMilliseconds(rng.Next(500, 25_000));
                            if (t.S.Phase != PictPhase.Drawing) break;   // time ran out while we weren't looking
                            if (rng.Next(3) == 0) { t.Game.Tick(); break; }
                            // Someone on the judging side says "they got it": in an ordinary round the other team, in an all play either.
                            var judging = s.AllPlay ? rng.Next(2) : 1 - s.ActiveTeam;
                            Check.Ok(t.Game.TheyGotIt(t.AnyOn(judging)));
                            break;
                        case PictPhase.Roll:
                            Check.Ok(t.Game.RollDie(t.AnyOn(s.WinnerTeam)));
                            Check.Ok(t.Game.Continue(t.AnyOn(s.NextTeam)));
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
