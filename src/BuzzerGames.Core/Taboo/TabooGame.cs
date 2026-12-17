using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Taboo;

/// <summary>
/// Taboo for two teams, any size (two or more each), with no emcee. On a turn one player gives clues and their team guesses out loud.
/// The other team sees the card too: they start the clock, buzz a taboo word (which stops the clock while they decide), and tap Correct.
///
/// A right answer is +1; a violation is -1; the first pass of a turn is free and later ones are -1. A turn never scores below zero.
/// A round is one turn for each team, and there are enough rounds for everyone on the bigger team to give clues once. A tie plays another round.
///
/// Every button that settles a card carries the card's number, so two people tapping Correct at once score it once.
/// </summary>
public sealed class TabooGame : IDisposable
{
    public const int MinTeamSize = 2;
    public const int MaxPlayers = 30;
    public const int NameMaxLength = 20;
    public const int DefaultTurnSeconds = 60;

    private readonly object _gate = new();
    private readonly string _code;
    private readonly ITabooContent _content;
    private readonly Random _rng;
    private readonly Func<DateTime> _now;

    private sealed class Player
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public int Team { get; set; } = -1;
    }

    private TabooPhase _phase = TabooPhase.Lobby;
    private readonly List<Player> _players = [];
    private readonly List<Player>[] _order = [[], []];
    private readonly string[] _teamNames = ["Team 1", "Team 2"];
    private readonly int[] _score = [0, 0];
    private readonly int[] _nextGiver = [0, 0];
    private TabooColor _color = TabooColor.Pink;
    private int _turnSeconds = DefaultTurnSeconds;

    private int _active = -1;
    private int _first;
    private int _turn;             // turns finished
    private int _rounds;
    private Player? _giver;
    private Player? _buzzer;
    private TabooCard? _card;
    private int _cardNumber;
    private readonly List<TabooPlayed> _played = [];
    private int _msLeft;
    private DateTime _anchor;
    private bool _outOfCards;
    private int _winner = -1;
    private int _sounds;
    private TabooResult? _lastSound;

    private int _version;
    private bool _dirty;
    private Timer? _timer;

    public TabooGame(string code, ITabooContent content, Random? rng = null, Func<DateTime>? clock = null)
    {
        _code = code;
        _content = content;
        _rng = rng ?? new Random();
        _now = clock ?? (() => DateTime.UtcNow);
    }

    public string Code => _code;
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;
    public event Action? Changed;

    // ---- the lobby ----

    /// <summary>Joining is allowed at any time, so someone who turns up late can still play.</summary>
    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_players.Count >= MaxPlayers) return JoinResult.Fail($"The game is full ({MaxPlayers} players).");
        if (!TryClean(name, out var clean)) return JoinResult.Fail("Please enter a name.");
        if (_players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase))) return JoinResult.Fail("Someone already has that name.");
        var player = new Player { Name = clean };
        _players.Add(player);
        return JoinResult.Success(player.Token);
    });

    public Result PickTeam(Guid token, int team) => Run(() =>
    {
        var player = Find(token);
        if (player is null) return Result.Fail("Only players can pick a team.");
        if (team is < 0 or > 1) return Result.Fail("There are two teams.");
        if (player.Team == team) return Result.Success;
        if (_phase != TabooPhase.Lobby && player.Team >= 0) return Result.Fail("Teams are set once the game starts.");
        if (player.Team >= 0) _order[player.Team].Remove(player);
        player.Team = team;
        _order[team].Add(player);
        return Result.Success;
    });

    public Result RemovePlayer(Guid token, Guid playerId) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can do that.");
        if (_phase != TabooPhase.Lobby) return Result.Fail("Players can only be removed in the lobby.");
        var player = _players.FirstOrDefault(p => p.Id == playerId);
        if (player is null) return Result.Fail("That player isn't here.");
        if (player.Team >= 0) _order[player.Team].Remove(player);
        _players.Remove(player);
        return Result.Success;
    });

    public Result SetTeamName(Guid token, int team, string name) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can do that.");
        if (team is < 0 or > 1) return Result.Fail("There are two teams.");
        if (!TryClean(name, out var clean)) return Result.Fail("Please enter a name.");
        if (string.Equals(clean, _teamNames[1 - team], StringComparison.OrdinalIgnoreCase)) return Result.Fail("The teams need different names.");
        _teamNames[team] = clean;
        return Result.Success;
    });

    public Result PickColor(Guid token, TabooColor color) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can do that.");
        if (_phase != TabooPhase.Lobby) return Result.Fail("The color is chosen before the game starts.");
        _color = color;
        return Result.Success;
    });

    public Result SetTurnSeconds(Guid token, int seconds) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can do that.");
        if (_phase != TabooPhase.Lobby) return Result.Fail("Change that before the game starts.");
        if (seconds is < 30 or > 180) return Result.Fail("Pick between 30 and 180 seconds.");
        _turnSeconds = seconds;
        return Result.Success;
    });

    /// <summary>Makes every card of the game's color fresh again.</summary>
    public Result ResetCards(Guid token) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can do that.");
        if (_phase is TabooPhase.Playing or TabooPhase.Buzzed) return Result.Fail("Wait until the turn is over.");
        _content.ResetUsed(_color);
        _outOfCards = false;
        return Result.Success;
    });

    public Result Start(Guid token) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can start the game.");
        if (_phase != TabooPhase.Lobby) return Result.Fail("The game has already started.");
        var waiting = _players.Where(p => p.Team < 0).Select(p => p.Name).ToList();
        if (waiting.Count > 0) return Result.Fail("Still waiting for " + string.Join(", ", waiting) + " to pick a team.");
        for (var t = 0; t < 2; t++)
            if (_order[t].Count < MinTeamSize) return Result.Fail($"{_teamNames[t]} needs at least {MinTeamSize} players ({_order[t].Count} so far).");
        if (_content.Fresh(_color) == 0) return Result.Fail($"Every {_color.ToString().ToLowerInvariant()} card has been used. Reset the cards, or pick the other color.");

        ClearScores();
        _rounds = Math.Max(_order[0].Count, _order[1].Count);
        _first = _rng.Next(2);
        BeginTurn(_first);
        return Result.Success;
    });

    public Result BackToLobby(Guid token) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can do that.");
        if (_phase == TabooPhase.Lobby) return Result.Fail("You're already in the lobby.");
        ClearScores();
        _phase = TabooPhase.Lobby;
        return Result.Success;
    });

    // ---- a turn ----

    /// <summary>The clue giver is away: the next teammate gives the clues instead.</summary>
    public Result SkipGiver(Guid token) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can do that.");
        if (_phase != TabooPhase.Ready) return Result.Fail("Swap the clue giver before the clock starts.");
        _nextGiver[_active]++;
        _giver = GiverOf(_active);
        return Result.Success;
    });

    /// <summary>The other team starts the clock.</summary>
    public Result StartClock(Guid token) => Run(() =>
    {
        if (_phase != TabooPhase.Ready) return Result.Fail("There's nothing to start.");
        if (!IsJudge(Find(token))) return Result.Fail("The other team starts the clock.");
        if (!Deal()) return Result.Fail("There are no cards left. Reset the cards first.");
        _msLeft = _turnSeconds * 1000;
        _anchor = _now();
        _phase = TabooPhase.Playing;
        return Result.Success;
    });

    public Result Correct(Guid token, int card) => Run(() =>
    {
        if (_phase != TabooPhase.Playing || card != _cardNumber) return Result.Fail("That card has already been settled.");
        if (!IsJudge(Find(token))) return Result.Fail("The other team judges this turn.");
        Settle(TabooResult.Correct);
        return Result.Success;
    });

    public Result Pass(Guid token, int card) => Run(() =>
    {
        if (_phase != TabooPhase.Playing || card != _cardNumber) return Result.Fail("That card has already been settled.");
        if (!ReferenceEquals(Find(token), _giver)) return Result.Fail("Only the clue giver can pass.");
        Settle(TabooResult.Passed);
        return Result.Success;
    });

    public Result Buzz(Guid token, int card) => Run(() =>
    {
        if (_phase != TabooPhase.Playing || card != _cardNumber) return Result.Fail("Too late for that card.");
        var player = Find(token);
        if (!IsJudge(player)) return Result.Fail("Only the other team can buzz.");
        Fold();
        _buzzer = player;
        _phase = TabooPhase.Buzzed;
        Sound(TabooResult.Violation);
        return Result.Success;
    });

    /// <summary>The ruling on a buzz. A violation costs a point and brings a new card; otherwise the same card carries on.</summary>
    public Result Rule(Guid token, bool violation) => Run(() =>
    {
        if (_phase != TabooPhase.Buzzed) return Result.Fail("There's nothing to rule on.");
        if (!IsJudge(Find(token))) return Result.Fail("The other team decides.");
        _buzzer = null;
        _anchor = _now();
        _phase = TabooPhase.Playing;
        if (violation) Settle(TabooResult.Violation, quiet: true);
        return Result.Success;
    });

    /// <summary>From the recap to the next turn, or to the end of the game.</summary>
    public Result Continue(Guid token) => Run(() =>
    {
        if (Find(token) is null) return Result.Fail("Only players can do that.");
        if (_phase != TabooPhase.Recap) return Result.Fail("There's nothing to continue.");
        if (_turn % 2 == 0 && _turn / 2 >= _rounds)
        {
            if (_score[0] != _score[1])
            {
                _winner = _score[0] > _score[1] ? 0 : 1;
                _phase = TabooPhase.GameOver;
                return Result.Success;
            }
            _rounds++;   // tied: one more round
        }
        BeginTurn(_turn % 2 == 0 ? _first : 1 - _first);
        return Result.Success;
    });

    public Result Tick()
    {
        bool raise;
        lock (_gate)
        {
            CheckClock();
            raise = _dirty;
            if (raise) _version++;
            _dirty = false;
            Reschedule();
        }
        if (raise) Changed?.Invoke();
        return Result.Success;
    }

    // ---- reading ----

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var player = Find(token);
            return player is null ? new Seat(Role.Spectator) : new Seat(Role.Player, player.Id);
        }
    }

    /// <summary>The card in play: for the clue giver and the other team while the clock is on. Nobody else, and never the TV.</summary>
    public TabooCard? CardFor(Guid token)
    {
        lock (_gate)
        {
            CheckClock();
            if (_phase is not (TabooPhase.Playing or TabooPhase.Buzzed)) return null;
            var player = Find(token);
            return player is not null && (ReferenceEquals(player, _giver) || IsJudge(player)) ? _card : null;
        }
    }

    public TabooSnapshot Snapshot()
    {
        lock (_gate)
        {
            CheckClock();
            var players = _players.Select(Info).ToList();
            var teams = Enumerable.Range(0, 2).Select(t => new TabooTeamInfo(t, _teamNames[t], _score[t], _order[t].Select(Info).ToList())).ToList();
            var inTurn = _phase is TabooPhase.Ready or TabooPhase.Playing or TabooPhase.Buzzed or TabooPhase.Recap;
            var left = _phase switch
            {
                TabooPhase.Ready => _turnSeconds * 1000,
                TabooPhase.Playing => (int)Math.Max(0, _msLeft - Math.Max(0, (_now() - _anchor).TotalMilliseconds)),
                TabooPhase.Buzzed => _msLeft,
                _ => 0
            };
            return new TabooSnapshot(
                _code, _phase, _version, players, teams, _color, _content.Fresh(_color),
                ActiveTeam: inTurn ? _active : -1,
                ClueGiverId: inTurn ? _giver?.Id : null,
                BuzzerId: _buzzer?.Id,
                CardNumber: _cardNumber,
                TurnScore: TurnScore(),
                FreePassLeft: !_played.Any(p => p.Result == TabooResult.Passed),
                Played: [.. _played],
                Round: _rounds == 0 ? 0 : (_phase is TabooPhase.Recap or TabooPhase.GameOver ? (_turn + 1) / 2 : _turn / 2 + 1),
                Rounds: _rounds,
                MsLeft: left,
                TurnSeconds: _turnSeconds,
                OutOfCards: _outOfCards,
                WinnerTeam: _phase == TabooPhase.GameOver ? _winner : -1,
                Sounds: _sounds, LastSound: _lastSound);
        }
    }

    public void Dispose()
    {
        lock (_gate) { _timer?.Dispose(); _timer = null; }
    }

    // ---- internals ----

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        bool raise;
        lock (_gate)
        {
            CheckClock();
            result = action();
            raise = result.Ok || _dirty;
            if (raise) _version++;
            _dirty = false;
            Reschedule();
        }
        if (raise) Changed?.Invoke();
        return result;
    }

    private Player? Find(Guid token) => _players.FirstOrDefault(p => p.Token == token);
    private bool IsJudge(Player? p) => p is not null && _active >= 0 && p.Team == 1 - _active;
    private static TabooPlayerInfo Info(Player p) => new(p.Id, p.Name, p.Team);
    private Player GiverOf(int team) => _order[team][_nextGiver[team] % _order[team].Count];
    private int TurnScore() => Math.Max(0, _played.Sum(p => p.Points));
    private void Sound(TabooResult kind) { _sounds++; _lastSound = kind; }

    private void ClearScores()
    {
        _score[0] = _score[1] = 0;
        _nextGiver[0] = _nextGiver[1] = 0;
        _turn = _rounds = 0;
        _active = _winner = -1;
        _giver = _buzzer = null;
        _card = null;
        _played.Clear();
        _outOfCards = false;
    }

    private void BeginTurn(int team)
    {
        _active = team;
        _giver = GiverOf(team);
        _buzzer = null;
        _card = null;
        _played.Clear();
        _outOfCards = _content.Fresh(_color) == 0;
        _phase = TabooPhase.Ready;
    }

    private bool Deal()
    {
        _card = _content.Draw(_rng, _color);
        _cardNumber++;
        _outOfCards = _card is null;
        return _card is not null;
    }

    /// <summary>Records what happened to the card and deals the next one. With no cards left, the turn is over.</summary>
    private void Settle(TabooResult result, bool quiet = false)
    {
        var free = result == TabooResult.Passed && !_played.Any(p => p.Result == TabooResult.Passed);
        _played.Add(new TabooPlayed(_card!, result, free));
        if (!quiet) Sound(result);
        if (!Deal()) EndTurn();
    }

    private void Fold()
    {
        var now = _now();
        _msLeft = (int)Math.Max(0, _msLeft - Math.Max(0, (now - _anchor).TotalMilliseconds));
        _anchor = now;
    }

    private void CheckClock()
    {
        if (_phase != TabooPhase.Playing || (_now() - _anchor).TotalMilliseconds < _msLeft) return;
        _msLeft = 0;
        if (_card is not null) _played.Add(new TabooPlayed(_card, TabooResult.TimeUp));
        Sound(TabooResult.TimeUp);
        EndTurn();
        _dirty = true;
    }

    private void EndTurn()
    {
        _score[_active] += TurnScore();
        _nextGiver[_active]++;
        _turn++;
        _card = null;
        _buzzer = null;
        _phase = TabooPhase.Recap;
    }

    private void Reschedule()
    {
        _timer?.Dispose();
        _timer = null;
        if (_phase != TabooPhase.Playing) return;
        var delay = _anchor.AddMilliseconds(_msLeft) - _now();
        _timer = new Timer(_ => Tick(), null, delay > TimeSpan.Zero ? delay + TimeSpan.FromMilliseconds(30) : TimeSpan.FromMilliseconds(30), Timeout.InfiniteTimeSpan);
    }

    private static bool TryClean(string? text, out string clean)
    {
        clean = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > NameMaxLength) clean = clean[..NameMaxLength].TrimEnd();
        return clean.Length > 0;
    }
}

public sealed class TabooRoomManager(ITabooContent content)
{
    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);
    private readonly ConcurrentDictionary<string, TabooGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public TabooGame Create()
    {
        foreach (var (code, game) in _games)
            if (DateTime.UtcNow - game.CreatedAtUtc > MaxAge && _games.TryRemove(code, out var old)) old.Dispose();

        while (true)
        {
            var code = new string([.. Enumerable.Range(0, 4).Select(_ => Letters[Random.Shared.Next(Letters.Length)])]);
            var game = new TabooGame(code, content);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public TabooGame? Find(string? code) => code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
