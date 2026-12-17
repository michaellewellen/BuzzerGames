using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Telestrations;

/// <summary>
/// The telephone game, sketched. Everyone has a sketch book with a secret word. The books go round the table in joining order,
/// alternating between drawing the last words and guessing the last drawing. There is no clock: books queue up in front of
/// whoever is slow. With an even number of players you draw your own word first; with an odd number your neighbor draws it,
/// so a book always ends on a guess. A book never has more than <see cref="MaxPages"/> pages after the word.
/// </summary>
public sealed partial class TeleGame
{
    public const int MinPlayers = 4;
    public const int MaxPlayers = 12;
    public const int MaxPages = 8;
    public const int NameMaxLength = 20;
    public const int GuessMaxLength = 60;
    public const int CardSize = 5;
    public const int MaxPointsPerCall = 400;
    public const int MaxPointsPerPage = 30_000;
    public const int MaxStrokes = 600;

    private sealed class Player
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public bool Away { get; set; }
        public int Done { get; set; }
        public List<Book> Inbox { get; } = [];
        public IReadOnlyList<string> Card { get; set; } = [];
    }

    private sealed class Stroke(int id, string color, double width)
    {
        public int Id { get; } = id;
        public string Color { get; } = color;
        public double Width { get; } = width;
        public List<float> Xy { get; } = [];
        public TeleStroke Copy() => new(Id, Color, Width, [.. Xy]);
    }

    private sealed class Book
    {
        public required Player Owner { get; init; }
        public string? Word { get; set; }
        public Queue<Player> Route { get; } = new();
        public List<TelePage> Pages { get; } = [];
        public List<Stroke> Draft { get; } = [];
        public int Points { get; set; }
        public int Ticket { get; set; }
        public bool Finished => Word is not null && Route.Count == 0;
    }

    private readonly object _gate = new();
    private readonly ITeleContent _content;
    private readonly Random _rng;
    private readonly List<Player> _players = [];
    private readonly List<Book> _books = [];
    private TelePhase _phase = TelePhase.Lobby;
    private int _roll;
    private int _pagesPerBook;
    private int _tickets;
    private int _revealBook;
    private int _shown;
    private int _version;

    public TeleGame(string code, ITeleContent content, Random? rng = null)
    {
        Code = code;
        _content = content;
        _rng = rng ?? new Random();
    }

    public string Code { get; }
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;
    public event Action? Changed;

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorPattern();

    // ---- the lobby ----

    public JoinResult JoinPlayer(string name)
    {
        JoinResult result;
        lock (_gate)
        {
            var clean = Tidy(name, NameMaxLength);
            if (_phase != TelePhase.Lobby) result = JoinResult.Fail("This game has already started. You can join the next one.");
            else if (_players.Count >= MaxPlayers) result = JoinResult.Fail($"The game is full ({MaxPlayers} players).");
            else if (clean.Length == 0) result = JoinResult.Fail("Please enter a name.");
            else if (_players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase))) result = JoinResult.Fail("Someone already has that name.");
            else
            {
                var player = new Player { Name = clean };
                _players.Add(player);
                _version++;
                result = JoinResult.Success(player.Token);
            }
        }
        if (result.Ok) Changed?.Invoke();
        return result;
    }

    public Result RemovePlayer(Guid token, Guid playerId) => Run(token, _ =>
    {
        if (_phase != TelePhase.Lobby) return Result.Fail("Players can only be removed in the lobby.");
        return _players.RemoveAll(p => p.Id == playerId) > 0 ? Result.Success : Result.Fail("That player isn't here.");
    });

    /// <summary>Deals everyone a card of five words and waits for the die.</summary>
    public Result Start(Guid token) => Run(token, _ =>
    {
        if (_phase != TelePhase.Lobby) return Result.Fail("The game has already started.");
        if (_players.Count < MinPlayers) return Result.Fail($"You need at least {MinPlayers} players ({_players.Count} so far).");
        Clear();
        var words = _content.Deal(_rng, _players.Count * CardSize);
        for (var i = 0; i < _players.Count; i++) _players[i].Card = [.. words.Skip(i * CardSize).Take(CardSize)];
        _phase = TelePhase.Rolling;
        return Result.Success;
    });

    /// <summary>One roll for the whole table: 1 to 5 is that word on your card, 6 means everyone picks their own.</summary>
    public Result RollDie(Guid token) => Run(token, _ =>
    {
        if (_phase != TelePhase.Rolling) return Result.Fail("The die has been rolled.");
        _roll = _rng.Next(1, 7);
        _phase = TelePhase.Playing;

        var n = _players.Count;
        var even = n % 2 == 0;
        // An even number of pages, so that a book ends on a guess.
        _pagesPerBook = Math.Min(even ? n : n - 1, MaxPages);
        for (var i = 0; i < n; i++)
        {
            var book = new Book { Owner = _players[i] };
            var first = even ? 0 : 1;
            for (var step = 0; step < _pagesPerBook; step++) book.Route.Enqueue(_players[(i + first + step) % n]);
            _books.Add(book);
        }
        foreach (var book in _books)
        {
            if (_roll <= CardSize) SetWord(book, book.Owner.Card[_roll - 1]);
            else
            {
                book.Ticket = ++_tickets;
                book.Owner.Inbox.Add(book);
            }
        }
        return Result.Success;
    });

    // ---- playing ----

    public Result ChooseWord(Guid token, int ticket, int index) => Run(token, player =>
    {
        var book = Job(player, ticket, TeleTaskKind.Choose);
        if (book is null) return Result.Fail("That's already done.");
        if (index < 0 || index >= player.Card.Count) return Result.Fail("Pick one of the five.");
        player.Inbox.Remove(book);
        SetWord(book, player.Card[index]);
        return Result.Success;
    });

    /// <summary>Pen points from a drawing phone. Nobody else is watching, so the other screens aren't told.</summary>
    public Result Draw(Guid token, int ticket, int strokeId, string color, double width, float[] xy, bool start)
    {
        lock (_gate)
        {
            var book = Job(Find(token), ticket, TeleTaskKind.Draw);
            if (book is null) return Result.Fail("That page has already been passed on.");
            if (xy is null || xy.Length < 2 || xy.Length % 2 != 0 || xy.Length > MaxPointsPerCall * 2) return Result.Fail("That stroke wasn't understood.");
            if (color is null || !ColorPattern().IsMatch(color)) return Result.Fail("That color isn't allowed.");
            if (book.Points + xy.Length / 2 > MaxPointsPerPage) return Result.Fail("That's a lot of drawing! Clear it and start over.");

            // A phone that reloaded numbers its strokes from 1 again, so a continued stroke is the newest one with that number.
            var stroke = start ? null : book.Draft.LastOrDefault(s => s.Id == strokeId);
            if (stroke is null)
            {
                if (!start) return Result.Fail("That stroke isn't on the page.");
                if (book.Draft.Count >= MaxStrokes) return Result.Fail("That's a lot of strokes! Clear it and start over.");
                stroke = new Stroke(strokeId, color.ToLowerInvariant(), Math.Clamp(double.IsFinite(width) ? width : 0.01, 0.002, 0.08));
                book.Draft.Add(stroke);
            }
            stroke.Xy.AddRange(xy.Select(v => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f));
            book.Points += xy.Length / 2;
            return Result.Success;
        }
    }

    public Result Undo(Guid token, int ticket)
    {
        lock (_gate)
        {
            var book = Job(Find(token), ticket, TeleTaskKind.Draw);
            if (book is null || book.Draft.Count == 0) return Result.Fail("There's nothing to undo.");
            book.Points -= book.Draft[^1].Xy.Count / 2;
            book.Draft.RemoveAt(book.Draft.Count - 1);
            return Result.Success;
        }
    }

    public Result ClearPage(Guid token, int ticket)
    {
        lock (_gate)
        {
            var book = Job(Find(token), ticket, TeleTaskKind.Draw);
            if (book is null) return Result.Fail("That page has already been passed on.");
            book.Draft.Clear();
            book.Points = 0;
            return Result.Success;
        }
    }

    /// <summary>The drawing so far, so a phone that reloads gets its page back.</summary>
    public IReadOnlyList<TeleStroke> Draft(Guid token, int ticket)
    {
        lock (_gate) return Job(Find(token), ticket, TeleTaskKind.Draw)?.Draft.Select(s => s.Copy()).ToList() ?? [];
    }

    public Result PassDrawing(Guid token, int ticket) => Run(token, player =>
    {
        var book = Job(player, ticket, TeleTaskKind.Draw);
        if (book is null) return Result.Fail("That page has already been passed on.");
        if (book.Draft.Count == 0) return Result.Fail("Draw something first!");
        TurnPage(player, book, new TelePage(player.Name, [.. book.Draft.Select(s => s.Copy())], null));
        return Result.Success;
    });

    public Result PassGuess(Guid token, int ticket, string guess) => Run(token, player =>
    {
        var book = Job(player, ticket, TeleTaskKind.Guess);
        if (book is null) return Result.Fail("That page has already been passed on.");
        var clean = Tidy(guess, GuessMaxLength);
        if (clean.Length == 0) return Result.Fail("Write a guess first. A wild one is fine.");
        TurnPage(player, book, new TelePage(player.Name, null, clean));
        return Result.Success;
    });

    /// <summary>
    /// Somebody's phone has died or they have wandered off: their books go on without them. Skipping a page means that book may
    /// end on a drawing, which is better than a table that never finishes.
    /// </summary>
    public Result Skip(Guid token, Guid playerId) => Run(token, me =>
    {
        if (_phase != TelePhase.Playing) return Result.Fail("There's nobody to skip right now.");
        var gone = _players.FirstOrDefault(p => p.Id == playerId);
        if (gone is null || gone == me) return Result.Fail("You can't skip that player.");
        gone.Away = true;
        foreach (var book in gone.Inbox.ToList())
        {
            gone.Inbox.Remove(book);
            book.Draft.Clear();
            book.Points = 0;
            if (book.Word is null) SetWord(book, gone.Card[_rng.Next(gone.Card.Count)]);
            else
            {
                book.Route.Dequeue();
                Deliver(book);
            }
        }
        CheckFinished();
        return Result.Success;
    });

    public Result ImBack(Guid token) => Run(token, player =>
    {
        if (!player.Away) return Result.Fail("You're already in.");
        player.Away = false;
        return Result.Success;
    });

    // ---- the reveal ----

    /// <summary>Turns one page forward (or back). The book and page are the ones on the phone, so two taps turn only once.</summary>
    public Result Turn(Guid token, int book, int shown, bool back = false) => Run(token, _ =>
    {
        if (_phase != TelePhase.Reveal || book != _revealBook || shown != _shown) return Result.Fail("The page has already turned.");
        if (back)
        {
            if (_shown == 0) return Result.Fail("That's the cover.");
            _shown--;
        }
        else if (_shown < 1 + _books[_revealBook].Pages.Count) _shown++;
        else if (_revealBook + 1 < _books.Count) { _revealBook++; _shown = 0; }
        else _phase = TelePhase.Done;
        return Result.Success;
    });

    public Result LookAgain(Guid token) => Run(token, _ =>
    {
        if (_phase != TelePhase.Done) return Result.Fail("The reveal isn't over.");
        _revealBook = _shown = 0;
        _phase = TelePhase.Reveal;
        return Result.Success;
    });

    public Result BackToLobby(Guid token) => Run(token, _ =>
    {
        if (_phase == TelePhase.Lobby) return Result.Fail("You're already in the lobby.");
        Clear();
        _phase = TelePhase.Lobby;
        return Result.Success;
    });

    // ---- reading ----

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var player = Find(token);
            return player is null ? new Seat(Role.Spectator) : new Seat(Role.Player, player.Id);
        }
    }

    public IReadOnlyList<string> CardFor(Guid token)
    {
        lock (_gate) return Find(token)?.Card ?? [];
    }

    /// <summary>The secret word in this player's own book, once it has one.</summary>
    public string? WordFor(Guid token)
    {
        lock (_gate)
        {
            var player = Find(token);
            return _books.FirstOrDefault(b => b.Owner == player)?.Word;
        }
    }

    /// <summary>The job at the front of this player's pile, or null if the pile is empty.</summary>
    public TeleTask? TaskFor(Guid token)
    {
        lock (_gate)
        {
            var player = Find(token);
            if (_phase != TelePhase.Playing || player is null || player.Inbox.Count == 0) return null;
            var book = player.Inbox[0];
            if (book.Word is null) return new TeleTask(book.Ticket, TeleTaskKind.Choose, book.Owner.Name, null, null, player.Card, null);

            var kind = KindOf(book);
            var passTo = book.Route.Skip(1).FirstOrDefault(p => !p.Away)?.Name;
            var prompt = kind == TeleTaskKind.Draw ? (book.Pages.Count == 0 ? book.Word : book.Pages[^1].Guess) : null;
            var picture = kind == TeleTaskKind.Guess ? book.Pages[^1].Drawing : null;
            return new TeleTask(book.Ticket, kind, book.Owner.Name, prompt, picture, null, passTo);
        }
    }

    public TeleSnapshot Snapshot()
    {
        lock (_gate)
        {
            TeleReveal? reveal = null;
            if (_phase == TelePhase.Reveal)
            {
                var book = _books[_revealBook];
                reveal = new TeleReveal(_revealBook, _books.Count, book.Owner.Id, book.Owner.Name, _shown, 1 + book.Pages.Count,
                    _shown >= 1 ? book.Word : null, _shown >= 2 ? book.Pages[_shown - 2] : null);
            }
            return new TeleSnapshot(Code, _phase, _version,
                [.. _players.Select(p => new TelePlayerInfo(p.Id, p.Name, p.Inbox.Count, p.Done, p.Away))],
                _roll, _pagesPerBook, _books.Count(b => b.Finished), reveal);
        }
    }

    // ---- internals ----

    private Result Run(Guid token, Func<Player, Result> action)
    {
        Result result;
        lock (_gate)
        {
            var player = Find(token);
            result = player is null ? Result.Fail("Only players can do that.") : action(player);
            if (result.Ok) _version++;
        }
        if (result.Ok) Changed?.Invoke();
        return result;
    }

    private Player? Find(Guid token) => _players.FirstOrDefault(p => p.Token == token);

    private static TeleTaskKind KindOf(Book book) => book.Pages.Count % 2 == 0 ? TeleTaskKind.Draw : TeleTaskKind.Guess;

    /// <summary>The book at the front of the pile, if it is still the job the phone thinks it is.</summary>
    private Book? Job(Player? player, int ticket, TeleTaskKind kind)
    {
        if (_phase != TelePhase.Playing || player is null || player.Inbox.Count == 0) return null;
        var book = player.Inbox[0];
        if (book.Ticket != ticket) return null;
        var actual = book.Word is null ? TeleTaskKind.Choose : KindOf(book);
        return actual == kind ? book : null;
    }

    private void SetWord(Book book, string word)
    {
        book.Word = word;
        _content.MarkUsed(word);
        Deliver(book);
    }

    /// <summary>Puts the book on the next person's pile, passing over anyone who is away.</summary>
    private void Deliver(Book book)
    {
        while (book.Route.Count > 0 && book.Route.Peek().Away) book.Route.Dequeue();
        if (book.Route.Count == 0) return;
        book.Ticket = ++_tickets;
        book.Route.Peek().Inbox.Add(book);
    }

    private void TurnPage(Player player, Book book, TelePage page)
    {
        book.Pages.Add(page);
        book.Draft.Clear();
        book.Points = 0;
        player.Inbox.Remove(book);
        player.Done++;
        book.Route.Dequeue();
        Deliver(book);
        CheckFinished();
    }

    private void CheckFinished()
    {
        if (_phase != TelePhase.Playing || !_books.All(b => b.Finished)) return;
        _phase = TelePhase.Reveal;
        _revealBook = _shown = 0;
    }

    private void Clear()
    {
        _books.Clear();
        _roll = _pagesPerBook = _revealBook = _shown = 0;
        foreach (var p in _players)
        {
            p.Inbox.Clear();
            p.Done = 0;
            p.Away = false;
            p.Card = [];
        }
    }

    private static string Tidy(string? text, int max)
    {
        var clean = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length > max ? clean[..max].TrimEnd() : clean;
    }
}

public sealed class TeleRoomManager(ITeleContent content)
{
    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);
    private readonly ConcurrentDictionary<string, TeleGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public TeleGame Create()
    {
        foreach (var (code, game) in _games)
            if (DateTime.UtcNow - game.CreatedAtUtc > MaxAge) _games.TryRemove(code, out _);

        while (true)
        {
            var code = new string([.. Enumerable.Range(0, 4).Select(_ => Letters[Random.Shared.Next(Letters.Length)])]);
            var game = new TeleGame(code, content);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public TeleGame? Find(string? code) => code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
