using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Qwixx;

/// <summary>
/// One game of Qwixx for two to eight. Up to eight people join; computer players may be added, but only up to a table of five.
/// A turn: the roller throws six dice; everyone may cross off the sum of the two white dice (chosen secretly, shown together); then the roller alone
/// may cross off one white die plus one coloured die in that colour. A roller who crosses nothing takes a penalty. The game ends at once when two
/// rows are locked or somebody has four penalties. The server rolls the dice; computer players move on a timer so people can follow along.
/// </summary>
public sealed class QwixxGame
{
    public const int MaxPlayers = 8;
    public const int MaxTableWithBots = 5;
    public const int NameMaxLength = 16;
    public const int BotRollDelayMs = 3200;
    public const int BotChooseDelayMs = 2600;
    private static readonly string[] BotNames = ["Dot", "Pip", "Boxcar", "Snake Eyes", "Lucky", "Ace"];

    private sealed class Chair
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public bool IsBot { get; init; }
        public QxSheet Sheet { get; } = new();
        public bool Deciding { get; set; }
        public QxMark? Choice { get; set; }
    }

    private readonly object _gate = new();
    private readonly string _code;
    private readonly Random _rng;
    private readonly Func<int> _die;
    private readonly Func<DateTime> _clock;
    private readonly bool _clockGiven;
    private readonly List<Chair> _chairs = [];
    private readonly int[] _dice = new int[6];
    private readonly bool[] _closed = new bool[4];
    private QxPhase _phase = QxPhase.Lobby;
    private int _roller;
    private bool _rollerCrossed;
    private bool _penaltyAccepted;   // the roller had no coloured square, was told skipping costs, and answered
    private int _botsWanted;
    private int _rollSeq;
    private string? _news;
    private List<Guid> _winners = [];
    private DateTime? _botDueAt;
    private Timer? _timer;
    private int _version;
    private bool _dirty;

    public QwixxGame(string code, Random? rng = null, Func<int>? die = null, Func<DateTime>? clock = null)
    {
        _code = code;
        _rng = rng ?? new Random();
        _die = die ?? (() => _rng.Next(1, 7));
        _clockGiven = clock is not null;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    public string Code => _code;
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;

    /// <summary>Anything changed. Everyone redraws.</summary>
    public event Action? Changed;

    // ----------------------------------------------------------------------------------- the lobby

    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_phase != QxPhase.Lobby) return JoinResult.Fail("The game has already started.");
        if (_chairs.Count >= MaxPlayers) return JoinResult.Fail($"The table is full ({MaxPlayers} players).");
        var clean = string.Join(' ', new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > NameMaxLength) clean = clean[..NameMaxLength].Trim();
        if (clean.Length == 0) return JoinResult.Fail("Please enter a name.");
        if (_chairs.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase))) return JoinResult.Fail("Someone already has that name.");
        var chair = new Chair { Name = clean };
        _chairs.Add(chair);
        _dirty = true;
        return JoinResult.Success(chair.Token);
    });

    /// <summary>How many computer players to add. Held to what makes a table: at least two players, and no bots beyond a table of five.</summary>
    public Result SetBots(Guid token, int bots) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != QxPhase.Lobby) return Result.Fail("The game has already started.");
        _botsWanted = Math.Clamp(bots, 0, MaxTableWithBots - 1);
        _dirty = true;
        return Result.Success;
    });

    public Result Start(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can start the game.");
        if (_phase != QxPhase.Lobby) return Result.Fail("The game has already started.");
        var bots = BotCount();
        var names = BotNames.Where(b => _chairs.All(c => !string.Equals(c.Name, b, StringComparison.OrdinalIgnoreCase))).OrderBy(_ => _rng.Next()).ToList();
        for (var i = 0; i < bots; i++) _chairs.Add(new Chair { Name = names[i], IsBot = true });
        if (_chairs.Count < 2) return Result.Fail("Qwixx needs at least two players.");
        NewGame();
        return Result.Success;
    });

    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != QxPhase.GameOver) return Result.Fail("The game isn't over yet.");
        NewGame();
        return Result.Success;
    });

    public Result BackToLobby(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != QxPhase.GameOver) return Result.Fail("Finish the game first.");
        _chairs.RemoveAll(c => c.IsBot);
        ResetBoard();
        _phase = QxPhase.Lobby;
        _dirty = true;
        return Result.Success;
    });

    // ----------------------------------------------------------------------------------- a turn

    public Result Roll(Guid token) => Run(() =>
    {
        if (_phase != QxPhase.Roll) return Result.Fail("It isn't time to roll.");
        if (_chairs[_roller].Token != token) return Result.Fail("It isn't your roll.");
        DoRoll();
        return Result.Success;
    });

    /// <summary>Cross off one of the lit squares, or pass with null. In the white step everyone does this; in the colour step only the roller.</summary>
    public Result Choose(Guid token, QxMark? mark) => Run(() =>
    {
        var chair = _chairs.FirstOrDefault(c => !c.IsBot && c.Token == token);
        if (chair is null) return Result.Fail("Only players can do that.");
        if (_phase is not (QxPhase.White or QxPhase.Color) || !chair.Deciding) return Result.Fail("There is nothing to choose right now.");
        if (mark is { } m && !Legal(chair).Contains(m)) return Result.Fail("That square can't be crossed off now.");
        chair.Choice = mark;
        chair.Deciding = false;
        _dirty = true;
        return Result.Success;
    });

    /// <summary>Applies anything that is due: a computer player's roll or colour choice.</summary>
    public void Tick() => Run(() => Result.Success);

    // ----------------------------------------------------------------------------------- reading

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var p = _chairs.FirstOrDefault(x => !x.IsBot && x.Token == token);
            return p is null ? new Seat(Role.Spectator) : new Seat(Role.Player, p.Id);
        }
    }

    public QxSnapshot Snapshot()
    {
        lock (_gate)
        {
            var playing = _phase is not (QxPhase.Lobby or QxPhase.GameOver);
            var players = _chairs.Select((p, i) => new QxPlayerInfo(p.Id, p.Name, p.IsBot,
                p.Sheet.Crossed.Select(r => (IReadOnlyList<bool>)r.ToArray()).ToList(), p.Sheet.LockMark.ToArray(),
                Enumerable.Range(0, 4).Select(p.Sheet.RowScore).ToList(), p.Sheet.Penalties, p.Sheet.Total,
                playing && i == _roller, p.Deciding)).ToList();
            var humans = _chairs.Count(c => !c.IsBot);
            var bots = _phase == QxPhase.Lobby ? BotCount() : _chairs.Count - humans;
            return new QxSnapshot(_code, _phase, _version, players, playing ? _chairs[_roller].Id : null, _dice.ToArray(), _closed.ToArray(),
                _rollSeq, humans, bots, Math.Max(0, MaxTableWithBots - humans), _news, _winners.ToList());
        }
    }

    public QxHand? Hand(Guid token)
    {
        lock (_gate)
        {
            var idx = _chairs.FindIndex(p => !p.IsBot && p.Token == token);
            if (idx < 0) return null;
            var me = _chairs[idx];
            var roller = _phase is not (QxPhase.Lobby or QxPhase.GameOver) && idx == _roller;
            var legal = me.Deciding ? Legal(me) : [];
            var costs = me.Deciding && roller && (_phase == QxPhase.Color ? !_rollerCrossed : !HasColorMove(me.Sheet));
            return new QxHand(me.Id, me.Name, roller, roller && _phase == QxPhase.Roll, me.Deciding, legal, costs);
        }
    }

    // ----------------------------------------------------------------------------------- inside

    private int BotCount()
    {
        var humans = _chairs.Count(c => !c.IsBot);
        var room = Math.Max(0, MaxTableWithBots - humans);
        return Math.Clamp(_botsWanted, humans == 1 ? 1 : 0, room);
    }

    private void ResetBoard()
    {
        foreach (var c in _chairs) { c.Sheet.Clear(); c.Deciding = false; c.Choice = null; }
        Array.Clear(_dice); Array.Clear(_closed);
        _winners = [];
        _news = null;
        _botDueAt = null;
    }

    private void NewGame()
    {
        ResetBoard();
        _roller = _rng.Next(_chairs.Count);
        BeginTurn();
        if (!_clockGiven && _chairs.Any(c => c.IsBot)) _timer ??= new Timer(_ => Tick(), null, 300, 300);
    }

    private void BeginTurn()
    {
        _phase = QxPhase.Roll;
        _rollerCrossed = false;
        _botDueAt = _chairs[_roller].IsBot ? _clock().AddMilliseconds(BotRollDelayMs) : null;
        _dirty = true;
    }

    private void DoRoll()
    {
        for (var i = 0; i < 6; i++) _dice[i] = i >= 2 && _closed[i - 2] ? 0 : _die();
        _rollSeq++;
        _news = null;
        _phase = QxPhase.White;
        _botDueAt = null;
        foreach (var c in _chairs) { c.Choice = null; c.Deciding = false; }
        foreach (var c in _chairs.Where(c => !c.IsBot))
        {
            // nobody is asked who has nothing to choose, except a roller about to take a penalty, who should see it happen
            var roller = c == _chairs[_roller];
            c.Deciding = Legal(c).Count > 0 || (roller && !HasColorMove(c.Sheet));
        }
        foreach (var c in _chairs.Where(c => c.IsBot)) c.Choice = BotWhite(c);
        _penaltyAccepted = _chairs[_roller].Deciding && !HasColorMove(_chairs[_roller].Sheet);
        _dirty = true;
    }

    private IReadOnlyList<QxMark> Legal(Chair chair) => _phase switch
    {
        QxPhase.White => Enumerable.Range(0, 4).Select(r => new QxMark(r, _dice[0] + _dice[1])).Where(m => chair.Sheet.CanCross(m, _closed)).ToList(),
        QxPhase.Color when chair == _chairs[_roller] => ColorMoves(chair.Sheet),
        _ => []
    };

    private List<QxMark> ColorMoves(QxSheet sheet) =>
        (from r in Enumerable.Range(0, 4)
         where _dice[r + 2] > 0
         from white in new[] { _dice[0], _dice[1] }
         let m = new QxMark(r, white + _dice[r + 2])
         where sheet.CanCross(m, _closed)
         select m).Distinct().ToList();

    private bool HasColorMove(QxSheet sheet) => ColorMoves(sheet).Count > 0;

    /// <summary>Moves the game on for as long as nothing is being waited for.</summary>
    private void Advance()
    {
        while (true)
        {
            if (_phase == QxPhase.Roll && _botDueAt is { } rollAt && _clock() >= rollAt) { DoRoll(); continue; }
            if (_phase == QxPhase.White && _chairs.All(c => !c.Deciding)) { ResolveWhite(); continue; }
            if (_phase == QxPhase.Color)
            {
                var roller = _chairs[_roller];
                if (roller.IsBot)
                {
                    if (_botDueAt is { } at && _clock() < at) return;
                    roller.Choice = BotColor(roller);
                    roller.Deciding = false;
                }
                if (!roller.Deciding) { ResolveColor(); continue; }
            }
            return;
        }
    }

    private void ResolveWhite()
    {
        var locked = new List<int>();
        for (var i = 0; i < _chairs.Count; i++)
        {
            var c = _chairs[i];
            if (c.Choice is not { } m) continue;
            if (c.Sheet.Cross(m)) locked.Add(m.Row);
            if (i == _roller) _rollerCrossed = true;
            c.Choice = null;
        }
        Close(locked);
        _dirty = true;
        if (_closed.Count(x => x) >= 2) { Finish(); return; }

        var roller = _chairs[_roller];
        _phase = QxPhase.Color;
        // a roller with no coloured square to take is only asked when that means a penalty
        roller.Deciding = HasColorMove(roller.Sheet) || (!_rollerCrossed && !_penaltyAccepted && !roller.IsBot);
        _botDueAt = roller.IsBot ? _clock().AddMilliseconds(BotChooseDelayMs) : null;
    }

    private void ResolveColor()
    {
        var roller = _chairs[_roller];
        if (roller.Choice is { } m)
        {
            _rollerCrossed = true;
            if (roller.Sheet.Cross(m)) Close([m.Row]);
            roller.Choice = null;
        }
        if (!_rollerCrossed)
        {
            roller.Sheet.Penalties++;
            _news = $"{roller.Name} takes a penalty. {_news}".Trim();
        }
        _dirty = true;
        if (_closed.Count(x => x) >= 2 || roller.Sheet.Penalties >= QwixxRules.MaxPenalties) { Finish(); return; }
        _roller = (_roller + 1) % _chairs.Count;
        BeginTurn();
    }

    private void Close(IEnumerable<int> rows)
    {
        foreach (var r in rows.Distinct())
        {
            _closed[r] = true;
            _news = $"{_news} {QwixxRules.RowNames[r]} is locked!".Trim();
        }
    }

    private void Finish()
    {
        _phase = QxPhase.GameOver;
        foreach (var c in _chairs) { c.Deciding = false; c.Choice = null; }
        var top = _chairs.Max(c => c.Sheet.Total);
        _winners = _chairs.Where(c => c.Sheet.Total == top).Select(c => c.Id).ToList();
        _botDueAt = null;
        _timer?.Dispose();
        _timer = null;
        _dirty = true;
    }

    // ----------------------------------------------------------------------------------- the computer players

    /// <summary>Whether making this cross would end the game while this player is behind.</summary>
    private bool LosingEnd(Chair bot, QxMark m)
    {
        if (QwixxRules.PositionOf(m.Row, m.Number) != QwixxRules.Squares - 1 || _closed.Count(x => x) < 1) return false;
        var after = bot.Sheet.Copy();
        after.Cross(m);
        return _chairs.Any(c => c != bot && c.Sheet.Total > after.Total);
    }

    private double Worth(Chair bot, QxSheet sheet, QxMark m) => LosingEnd(bot, m) ? -20 : QwixxBot.Value(sheet, m);

    private QxMark? BotWhite(Chair bot)
    {
        var moves = Legal(bot);
        if (bot != _chairs[_roller])
        {
            var best = moves.Select(m => (Mark: m, Value: Worth(bot, bot.Sheet, m))).OrderByDescending(x => x.Value).FirstOrDefault();
            return best.Value > 0 ? best.Mark : null;
        }

        // the roller plans both steps together: white only, colour only, both, or neither
        var plans = new List<(double Value, QxMark? White, bool Any)>();
        foreach (var white in moves.Select(m => (QxMark?)m).Prepend(null))
        {
            var sheet = bot.Sheet.Copy();
            var value = 0.0;
            if (white is { } w) { value = Worth(bot, sheet, w); sheet.Cross(w); }
            plans.Add((value, white, white is not null));
            plans.AddRange(ColorMoves(sheet).Select(c => (value + Worth(bot, sheet, c), white, true)));
        }
        var choice = plans.OrderByDescending(p => p.Value).ThenByDescending(p => p.Any).First();
        return choice.Value > QwixxBot.PenaltyFloor ? choice.White : null;
    }

    private QxMark? BotColor(Chair bot)
    {
        var best = ColorMoves(bot.Sheet).Select(m => (Mark: m, Value: Worth(bot, bot.Sheet, m))).OrderByDescending(x => x.Value).ToList();
        if (best.Count == 0) return null;
        return best[0].Value > (_rollerCrossed ? 0 : QwixxBot.PenaltyFloor) ? best[0].Mark : null;
    }

    private bool IsMember(Guid token) => _chairs.Any(p => !p.IsBot && p.Token == token);

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        bool dirty;
        lock (_gate)
        {
            Advance();
            result = action();
            Advance();
            dirty = _dirty;
            if (dirty) _version++;
            _dirty = false;
        }
        if (dirty) Changed?.Invoke();
        return result;
    }

    public void Stop() { lock (_gate) { _timer?.Dispose(); _timer = null; } }
}

public sealed class QwixxRoomManager
{
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";
    private readonly ConcurrentDictionary<string, QwixxGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public QwixxGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12) && _games.TryRemove(old, out var gone)) gone.Stop();

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new QwixxGame(code);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public QwixxGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
