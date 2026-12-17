using BuzzerGames.Core.Telestrations;

sealed class FixedDie(int value) : Random(1)
{
    public override int Next(int minValue, int maxValue) => minValue == 1 && maxValue == 7 ? value : base.Next(minValue, maxValue);
}

sealed class TeleTable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("tele").FullName;
    public TeleGame Game { get; }
    public List<Guid> Tokens { get; } = [];

    public TeleTable(int players, int roll = 2)
    {
        Game = new TeleGame("TEST", new FolderTeleContent(Dir), new FixedDie(roll));
        for (var i = 0; i < players; i++) Tokens.Add(Game.JoinPlayer("P" + i).Token);
        Check.Ok(Game.Start(Tokens[0]));
        Check.Ok(Game.RollDie(Tokens[0]));
    }

    public TeleSnapshot S => Game.Snapshot();

    /// <summary>Does whatever is at the front of this player's pile. False if the pile is empty.</summary>
    public bool Act(int i)
    {
        var t = Tokens[i];
        if (Game.TaskFor(t) is not { } job) return false;
        if (job.Kind == TeleTaskKind.Choose) Check.Ok(Game.ChooseWord(t, job.Ticket, 4));
        else if (job.Kind == TeleTaskKind.Guess) Check.Ok(Game.PassGuess(t, job.Ticket, "guess by P" + i));
        else
        {
            Check.True(job.Prompt is not null, "something to draw");
            Check.Ok(Game.Draw(t, job.Ticket, 1, "#111111", 0.01, [0.1f, 0.1f, 0.5f, 0.5f], true));
            Check.Ok(Game.PassDrawing(t, job.Ticket));
        }
        return true;
    }

    public void PlayOut(params int[] except)
    {
        for (var guard = 0; guard < 500 && S.Phase == TelePhase.Playing; guard++)
            for (var i = 0; i < Tokens.Count; i++)
                if (!except.Contains(i)) Act(i);
    }

    /// <summary>Turns through the whole reveal and returns each book's pages.</summary>
    public List<(string Owner, string Word, List<TelePage> Pages)> ReadAll()
    {
        var books = new List<(string, string, List<TelePage>)>();
        for (var guard = 0; guard < 500 && S.Phase == TelePhase.Reveal; guard++)
        {
            var r = S.Reveal!;
            if (r.Shown == 1) books.Add((r.Owner, r.Word!, []));
            if (r.Page is not null) books[^1].Item3.Add(r.Page);
            Check.Ok(Game.Turn(Tokens[0], r.Book, r.Shown));
        }
        return books;
    }
}

static class TeleChecks
{
    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Telestrations");

        run("telestrations: every table size gets books that alternate, end on a guess, and never have more than 8 pages", () =>
        {
            for (var n = 4; n <= 12; n++)
            {
                var t = new TeleTable(n);
                t.PlayOut();
                Check.Equal(TelePhase.Reveal, t.S.Phase, $"{n}: finished");
                var books = t.ReadAll();
                Check.Equal(TelePhase.Done, t.S.Phase, $"{n}: done");
                Check.Equal(n, books.Count, $"{n}: a book each");
                var expected = Math.Min(n % 2 == 0 ? n : n - 1, 8);
                foreach (var (owner, _, pages) in books)
                {
                    Check.Equal(expected, pages.Count, $"{n}: pages");
                    for (var p = 0; p < pages.Count; p++) Check.Equal(p % 2 == 0, pages[p].Drawing is not null, $"{n}: draw, guess, draw...");
                    Check.Equal(n % 2 == 0, pages[0].Author == owner, $"{n}: who draws first");
                    Check.Equal(pages.Count, pages.Select(p => p.Author).Distinct().Count(), $"{n}: nobody gets the same book twice");
                }
            }
        });

        run("telestrations: a roll of 6 lets everyone choose; 1 to 5 picks that line of the card", () =>
        {
            var six = new TeleTable(5, roll: 6);
            var job = six.Game.TaskFor(six.Tokens[0])!;
            Check.Equal(TeleTaskKind.Choose, job.Kind, "choose");
            var want = job.Choices![3];
            Check.Ok(six.Game.ChooseWord(six.Tokens[0], job.Ticket, 3));
            Check.Fails(six.Game.ChooseWord(six.Tokens[0], job.Ticket, 1), "only once");
            Check.Equal(want, six.Game.WordFor(six.Tokens[0]), "their word");
            Check.True(six.Game.TaskFor(six.Tokens[1])!.Kind == TeleTaskKind.Choose, "the next one still chooses first");

            var three = new TeleTable(4, roll: 3);
            Check.Equal(three.Game.CardFor(three.Tokens[1])[2], three.Game.WordFor(three.Tokens[1]), "third word");
            Check.Equal(20, Enumerable.Range(0, 4).SelectMany(i => three.Game.CardFor(three.Tokens[i])).Distinct().Count(), "no shared words");
        });

        run("telestrations: books pile up behind a slow player, and nothing is revealed early", () =>
        {
            var t = new TeleTable(6);
            t.PlayOut(except: 3);
            Check.Equal(TelePhase.Playing, t.S.Phase, "waiting on P3");
            Check.True(t.S.Players[3].Waiting > 1, "a stack");
            Check.True(t.S.Reveal is null, "no peeking");
            t.PlayOut();
            Check.Equal(TelePhase.Reveal, t.S.Phase, "finished");
        });

        run("telestrations: a phone that wanders off can be skipped, and can come back", () =>
        {
            var t = new TeleTable(5, roll: 6);
            var gone = t.S.Players[2].Id;
            Check.Fails(t.Game.Skip(t.Tokens[2], gone), "not yourself");
            Check.Ok(t.Game.Skip(t.Tokens[0], gone));
            t.PlayOut(except: 2);
            Check.Equal(TelePhase.Reveal, t.S.Phase, "finishes without them");
            Check.True(t.ReadAll().All(b => b.Pages.All(p => p.Author != "P2")), "no pages from P2");
            Check.Ok(t.Game.BackToLobby(t.Tokens[0]));
            Check.True(!t.S.Players[2].Away, "back for the next game");
        });

        run("telestrations: stale taps, blank pages and reloads", () =>
        {
            var t = new TeleTable(4);
            var me = t.Tokens[0];
            var job = t.Game.TaskFor(me)!;
            Check.Fails(t.Game.PassDrawing(me, job.Ticket), "blank page");
            Check.Fails(t.Game.PassGuess(me, job.Ticket, "cat"), "it's a drawing page");
            Check.Ok(t.Game.Draw(me, job.Ticket, 1, "#111111", 0.01, [0.1f, 0.1f], true));
            Check.Ok(t.Game.Draw(me, job.Ticket, 1, "#111111", 0.01, [0.2f, 0.2f], false));
            Check.Ok(t.Game.Draw(me, job.Ticket, 1, "#d62828", 0.01, [0.9f, 0.9f], true));
            Check.Equal(2, t.Game.Draft(me, job.Ticket).Count, "a reloaded phone's stroke 1 is a new stroke");
            Check.Ok(t.Game.Undo(me, job.Ticket));
            Check.Equal(4, t.Game.Draft(me, job.Ticket)[0].Xy.Length, "first stroke kept");
            Check.Ok(t.Game.PassDrawing(me, job.Ticket));
            Check.Fails(t.Game.Draw(me, job.Ticket, 9, "#111111", 0.01, [0.1f, 0.1f], true), "late points");
            Check.True(!t.Game.JoinPlayer("Late").Ok, "no joining mid game");
        });

        run("telestrations words: a good bank, no duplicates, and additions are kept", () =>
        {
            var dir = Directory.CreateTempSubdirectory("telew").FullName;
            var bank = new FolderTeleContent(dir);
            Check.True(bank.Words.Count >= 250, "enough words");
            Check.Equal(bank.Words.Count, bank.Words.Select(FolderTeleContent.Key).Distinct().Count(), "distinct");
            Check.True(bank.Add("SANDCASTLE") is not null, "duplicate");
            Check.True(bank.Add("Yodeling goat") is null, "new");
            Check.True(new FolderTeleContent(dir).Words.Contains("Yodeling goat"), "survives a restart");
        });
    }
}
