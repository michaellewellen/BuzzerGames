using BuzzerGames.Core.Taboo;

/// <summary>A Taboo game with a fake clock: Ann and Cy (and Eve, if asked) against Bob and Dee.</summary>
sealed class TabooTable
{
    public DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public string Dir { get; } = Directory.CreateTempSubdirectory("taboo").FullName;
    public FolderTabooContent Content { get; }
    public TabooGame Game { get; }
    public Dictionary<string, Guid> Tokens { get; } = [];

    public TabooTable(bool five = false)
    {
        Content = new FolderTabooContent(Dir);
        Game = new TabooGame("TEST", Content, new Random(3), () => Now);
        string[] names = five ? ["Ann", "Bob", "Cy", "Dee", "Eve"] : ["Ann", "Bob", "Cy", "Dee"];
        for (var i = 0; i < names.Length; i++)
        {
            Tokens[names[i]] = Game.JoinPlayer(names[i]).Token;
            Check.Ok(Game.PickTeam(Tokens[names[i]], i % 2));
        }
    }

    public TabooSnapshot S => Game.Snapshot();
    public string Name(Guid? id) => S.Player(id)!.Name;
    public Guid Giver => Tokens[Name(S.ClueGiverId)];
    public Guid Judge => Tokens[S.Teams[1 - S.ActiveTeam].Players[0].Name];
    public Guid OtherJudge => Tokens[S.Teams[1 - S.ActiveTeam].Players[1].Name];
    public void Wait(double seconds) { Now = Now.AddSeconds(seconds); Game.Tick(); }
    public void Begin() { Check.Ok(Game.Start(Tokens["Ann"])); Check.Ok(Game.StartClock(Judge)); }

    /// <summary>Plays the turn that is waiting to start, scoring this many, then lets time run out.</summary>
    public void Turn(int correct)
    {
        Check.Ok(Game.StartClock(Judge));
        for (var i = 0; i < correct; i++) Check.Ok(Game.Correct(Judge, S.CardNumber));
        Wait(61);
        Check.Equal(TabooPhase.Recap, S.Phase, "recap after time");
    }
}

static class TabooChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Taboo");

        run("taboo cards: half pink, half blue, no repeats, and no card gives its own answer away", () =>
        {
            var t = new TabooTable();
            var cards = t.Content.Cards;
            Check.Equal(610, cards.Count, "cards");
            Check.Equal(305, t.Content.Total(TabooColor.Pink), "pink");
            Check.Equal(305, t.Content.Total(TabooColor.Blue), "blue");
            Check.Equal(cards.Count, cards.Select(c => FolderTabooContent.Key(c.Word)).Distinct().Count(), "distinct answers");
            var bad = cards.Where(c => c.Taboo.Count != 5 || c.Taboo.Any(w => FolderTabooContent.GivesAway(c.Word, w))
                                       || c.Taboo.Select(FolderTabooContent.Key).Distinct().Count() != 5).Select(c => c.Word).ToList();
            Check.True(bad.Count == 0, "bad cards: " + string.Join(", ", bad));
        });

        run("taboo cards: a used card stays used, even after a restart, until reset", () =>
        {
            var t = new TabooTable();
            var rng = new Random(1);
            var seen = new HashSet<string>();
            while (t.Content.Draw(rng, TabooColor.Pink) is { } card)
            {
                Check.Equal(TabooColor.Pink, card.Color, "color");
                Check.True(seen.Add(card.Word), "no repeats: " + card.Word);
            }
            Check.Equal(305, seen.Count, "every pink card once");
            var again = new FolderTabooContent(t.Dir);
            Check.Equal(0, again.Fresh(TabooColor.Pink), "still used after a restart");
            Check.Equal(305, again.Fresh(TabooColor.Blue), "blue untouched");
            again.ResetUsed(TabooColor.Pink);
            Check.Equal(305, again.Fresh(TabooColor.Pink), "fresh after reset");
        });

        run("taboo editor: duplicates and give-aways are refused, and new cards are kept", () =>
        {
            var t = new TabooTable();
            string[] five = ["One", "Two", "Three", "Four", "Five"];
            Check.True(t.Content.Save("pizza", five) is not null, "same word in another case");
            Check.True(t.Content.Save("Brownies", five) is not null, "plural of a card");
            Check.True(t.Content.Save("Moon Rover", ["Moon", "Two", "Three", "Four", "Five"]) is not null, "taboo word in the answer");
            Check.True(t.Content.Save("Kazoo", ["One", "one", "Three", "Four", "Five"]) is not null, "repeated taboo word");
            Check.True(t.Content.Save("Kazoo", ["One"]) is not null, "too few");
            Check.True(t.Content.Save("Kazoo", five) is null, "a new card");
            Check.True(new FolderTabooContent(t.Dir).Find("kazoo") is not null, "survives a restart");
            Check.True(t.Content.Save("Kazoo", ["Hum", "Two", "Three", "Four", "Five"], TabooColor.Blue, "Kazoo") is null, "edit in place");
            Check.Equal(611, t.Content.Cards.Count, "still one kazoo");
            var (added, skipped) = t.Content.Import("Zither | a1 | b1 | c1 | d1 | e1\nPizza | a | b | c | d | e");
            Check.Equal(1, added, "imported");
            Check.Equal(1, skipped.Count, "skipped");
        });

        run("taboo turn: correct +1, violation -1, first pass free, and the clock stops for a buzz", () =>
        {
            var t = new TabooTable();
            t.Begin();
            var g = t.Game;
            Check.Fails(g.Correct(t.Giver, t.S.CardNumber), "the clue giver can't score");
            Check.Fails(g.Pass(t.Judge, t.S.CardNumber), "judges can't pass");
            var first = t.S.CardNumber;
            Check.Ok(g.Correct(t.Judge, first));
            Check.Fails(g.Correct(t.OtherJudge, first), "a second tap on the same card");
            Check.Ok(g.Correct(t.Judge, t.S.CardNumber));
            Check.Ok(g.Correct(t.Judge, t.S.CardNumber));
            Check.Ok(g.Pass(t.Giver, t.S.CardNumber));
            Check.Equal(3, t.S.TurnScore, "free pass");
            Check.Ok(g.Pass(t.Giver, t.S.CardNumber));
            Check.Equal(2, t.S.TurnScore, "second pass costs one");
            t.Wait(10);
            var held = g.CardFor(t.Judge)!.Word;
            Check.Ok(g.Buzz(t.Judge, t.S.CardNumber));
            t.Wait(300);
            Check.Equal(TabooPhase.Buzzed, t.S.Phase, "clock stopped");
            Check.Equal(50000, t.S.MsLeft, "ms left");
            Check.Ok(g.Rule(t.Judge, false));
            Check.Equal(held, g.CardFor(t.Judge)!.Word, "not a violation: same card");
            Check.Ok(g.Buzz(t.Judge, t.S.CardNumber));
            Check.Ok(g.Rule(t.Judge, true));
            Check.Equal(1, t.S.TurnScore, "violation");
            Check.True(g.CardFor(t.Judge)!.Word != held, "new card");
            var team = t.S.ActiveTeam;
            t.Wait(51);
            Check.Equal(TabooPhase.Recap, t.S.Phase, "time");
            Check.Equal(1, t.S.Teams[team].Score, "banked");
            Check.Equal(TabooResult.TimeUp, t.S.Played[^1].Result, "last card scores nothing");
            Check.Equal(7, t.S.Played.Count, "recap");
        });

        run("taboo turn: never below zero", () =>
        {
            var t = new TabooTable();
            t.Begin();
            for (var i = 0; i < 4; i++) Check.Ok(t.Game.Pass(t.Giver, t.S.CardNumber));
            var team = t.S.ActiveTeam;
            t.Wait(61);
            Check.Equal(0, t.S.Teams[team].Score, "floor");
        });

        run("taboo game: everyone on the bigger team gives clues, teams get equal turns, and a tie plays on", () =>
        {
            var t = new TabooTable(five: true);
            Check.Ok(t.Game.Start(t.Tokens["Ann"]));
            var first = t.S.ActiveTeam;
            var givers = new List<string>();
            for (var turn = 0; turn < 6; turn++)
            {
                Check.Equal(turn % 2 == 0 ? first : 1 - first, t.S.ActiveTeam, "teams alternate");
                givers.Add(t.Name(t.S.ClueGiverId));
                t.Turn(0);
                Check.Ok(t.Game.Continue(t.Tokens["Ann"]));
            }
            Check.Equal(5, givers.Distinct().Count(), "everyone gave clues");
            Check.Equal(4, t.S.Rounds, "tied, so one more round");
            t.Turn(2);
            Check.Ok(t.Game.Continue(t.Tokens["Ann"]));
            Check.Equal(TabooPhase.Ready, t.S.Phase, "the other team still gets its turn");
            t.Turn(1);
            Check.Ok(t.Game.Continue(t.Tokens["Ann"]));
            Check.Equal(TabooPhase.GameOver, t.S.Phase, "over");
            Check.Equal(first, t.S.WinnerTeam, "winner");
        });

        run("taboo game: running out of cards ends the turn and waits for a reset", () =>
        {
            var t = new TabooTable();
            var rng = new Random(2);
            for (var i = 0; i < 304; i++) t.Content.Draw(rng, TabooColor.Pink);
            t.Begin();
            Check.Ok(t.Game.Correct(t.Judge, t.S.CardNumber));
            Check.Equal(TabooPhase.Recap, t.S.Phase, "turn over");
            Check.Ok(t.Game.Continue(t.Tokens["Ann"]));
            Check.True(t.S.OutOfCards, "flagged");
            Check.Fails(t.Game.StartClock(t.Judge), "no cards");
            Check.Ok(t.Game.ResetCards(t.Tokens["Ann"]));
            Check.Ok(t.Game.StartClock(t.Judge));
        });
    }
}
