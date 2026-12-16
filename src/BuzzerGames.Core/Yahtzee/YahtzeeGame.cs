using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Yahtzee;

/// <summary>
/// One game of Yahtzee for one to six players, each on their own phone (and an optional TV that shows the dice and the score cards).
/// A turn is up to three rolls: the first rolls all five dice, and later rolls roll only the ones not held. Then the player writes the dice in an
/// open box. Thirteen rounds fill the card. The server rolls the dice, so what a screen animates is only ever a picture of a number the server chose.
/// </summary>
public sealed class YahtzeeGame
{
    public const int MaxPlayers = 6;
    public const int NameMaxLength = 16;

    private sealed class Seat_
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public int?[][] Cards { get; } = [new int?[YzRules.Categories], new int?[YzRules.Categories], new int?[YzRules.Categories]];
        public int[] YahtzeeBonuses { get; } = new int[3];
        public void Clear() { foreach (var c in Cards) Array.Clear(c); Array.Clear(YahtzeeBonuses); }
    }

    private readonly object _gate = new();
    private readonly string _code;
    private readonly Random _rng;
    private readonly List<Seat_> _players = [];
    private YzPhase _phase = YzPhase.Lobby;
    private YzMode _mode;
    private int _turn;
    private int _round;
    private int _rollsUsed;
    private readonly int[] _dice = new int[5];
    private readonly bool[] _held = new bool[5];
    private readonly bool[] _rolled = new bool[5];
    private int _rollSeq;
    private int _turnSeq;
    private List<Guid> _winners = [];
    private int _version;
    private bool _dirty;

    private readonly Func<int> _die;

    /// <param name="die">For tests: the next die roll (1 to 6) instead of a random one.</param>
    public YahtzeeGame(string code, Random? rng = null, Func<int>? die = null, YzMode mode = YzMode.Single)
    {
        _mode = mode;
        _code = code;
        _rng = rng ?? new Random();
        _die = die ?? (() => _rng.Next(1, 7));
    }

    public string Code => _code;
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;

    /// <summary>Anything changed. Everyone redraws.</summary>
    public event Action? Changed;

    // ----------------------------------------------------------------------------------- the lobby

    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_phase != YzPhase.Lobby) return JoinResult.Fail("The game has already started.");
        if (_players.Count >= MaxPlayers) return JoinResult.Fail($"The table is full ({MaxPlayers} players).");
        if (!TryCleanText(name, NameMaxLength, out var clean)) return JoinResult.Fail("Please enter a name.");
        if (_players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase))) return JoinResult.Fail("Someone already has that name.");
        var seat = new Seat_ { Name = clean };
        _players.Add(seat);
        _dirty = true;
        return JoinResult.Success(seat.Token);
    });

    public Result RemovePlayer(Guid token, Guid playerId) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != YzPhase.Lobby) return Result.Fail("Players can only be removed in the lobby.");
        var p = _players.FirstOrDefault(x => x.Id == playerId);
        if (p is null) return Result.Fail("That player isn't here.");
        _players.Remove(p);
        _dirty = true;
        return Result.Success;
    });

    /// <summary>Choose Single or Triple Yahtzee while still in the lobby.</summary>
    public Result SetMode(Guid token, YzMode mode) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != YzPhase.Lobby) return Result.Fail("The game has already started.");
        if (!Enum.IsDefined(mode)) return Result.Fail("That isn't a kind of Yahtzee.");
        if (_mode != mode) { _mode = mode; _dirty = true; }
        return Result.Success;
    });

    public YzMode Mode { get { lock (_gate) return _mode; } }

    public Result Start(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can start the game.");
        if (_phase != YzPhase.Lobby) return Result.Fail("The game has already started.");
        if (_players.Count == 0) return Result.Fail("Nobody has joined yet.");
        NewGame();
        return Result.Success;
    });

    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != YzPhase.GameOver) return Result.Fail("The game isn't over yet.");
        NewGame();
        return Result.Success;
    });

    public Result BackToLobby(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != YzPhase.GameOver) return Result.Fail("Finish the game first.");
        foreach (var p in _players) p.Clear();
        _phase = YzPhase.Lobby;
        _winners = [];
        _dirty = true;
        return Result.Success;
    });

    // ----------------------------------------------------------------------------------- a turn

    /// <summary>Throw the dice: the first roll of a turn rolls all five, later rolls roll the ones not held. At most three rolls a turn.</summary>
    public Result Roll(Guid token) => Run(() =>
    {
        if (_phase != YzPhase.Playing) return Result.Fail("The game isn't being played.");
        if (!IsCurrent(token)) return Result.Fail("It isn't your turn.");
        if (_rollsUsed >= 3) return Result.Fail("You've rolled three times: choose a box for your score.");
        for (var i = 0; i < 5; i++)
        {
            _rolled[i] = _rollsUsed == 0 || !_held[i];
            if (_rolled[i]) _dice[i] = _die();
        }
        _rollsUsed++;
        _rollSeq++;
        _dirty = true;
        return Result.Success;
    });

    /// <summary>Keep (or release) one die between rolls.</summary>
    public Result SetHold(Guid token, int die, bool held) => Run(() =>
    {
        if (_phase != YzPhase.Playing) return Result.Fail("The game isn't being played.");
        if (!IsCurrent(token)) return Result.Fail("It isn't your turn.");
        if (_rollsUsed == 0) return Result.Fail("Roll first.");
        if (_rollsUsed >= 3) return Result.Fail("No rolls left.");
        if (die is < 0 or > 4) return Result.Fail("There is no such die.");
        if (_held[die] == held) return Result.Success;
        _held[die] = held;
        _dirty = true;
        return Result.Success;
    });

    /// <summary>Write the dice in a box and end the turn. In Triple Yahtzee <paramref name="column"/> picks white (0), blue (1) or red (2).</summary>
    public Result ScoreIn(Guid token, YzCategory category, int column = 0) => Run(() =>
    {
        if (_phase != YzPhase.Playing) return Result.Fail("The game isn't being played.");
        if (!IsCurrent(token)) return Result.Fail("It isn't your turn.");
        if (_rollsUsed == 0) return Result.Fail("Roll the dice first.");
        if (!Enum.IsDefined(category)) return Result.Fail("That isn't a box.");
        if (column < 0 || column >= YzRules.Columns(_mode)) return Result.Fail("There is no such column.");
        var me = _players[_turn];
        var card = me.Cards[column];
        if (card[(int)category] is not null) return Result.Fail("That box is already filled.");
        if (!YzRules.Legal(card.ToArray(), _dice).Contains(category)) return Result.Fail("The Joker rule says that box has to be filled first.");

        var joker = YzRules.IsJoker(card.ToArray(), _dice);
        if (YzRules.IsYahtzee(_dice) && card[(int)YzCategory.Yahtzee] == YzRules.YahtzeeScore) me.YahtzeeBonuses[column]++;
        card[(int)category] = YzRules.Score(category, _dice, joker);
        AdvanceTurn();
        return Result.Success;
    });

    // ----------------------------------------------------------------------------------- reading

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var p = _players.FirstOrDefault(x => x.Token == token);
            return p is null ? new Seat(Role.Spectator) : new Seat(Role.Player, p.Id);
        }
    }

    public YzSnapshot Snapshot()
    {
        lock (_gate)
        {
            var playing = _phase != YzPhase.Lobby;
            var players = _players.Select((p, i) => Info(p, playing && _phase == YzPhase.Playing && i == _turn)).ToList();
            return new YzSnapshot(_code, _phase, _version, _mode, _round, players,
                _phase == YzPhase.Playing ? _players[_turn].Id : null,
                _rollsUsed, _dice.ToArray(), _held.ToArray(), _rolled.ToArray(), _rollSeq, _turnSeq, _winners.ToList());
        }
    }

    public YzHand? Hand(Guid token)
    {
        lock (_gate)
        {
            var idx = _players.FindIndex(p => p.Token == token);
            if (idx < 0) return null;
            var me = _players[idx];
            var myTurn = _phase == YzPhase.Playing && idx == _turn;
            var rolled = myTurn && _rollsUsed > 0;
            var cols = YzRules.Columns(_mode);
            var cards = me.Cards.Take(cols).Select(c => c.ToArray()).ToList();
            var legal = cards.Select(c => rolled ? YzRules.Legal(c, _dice) : (IReadOnlyList<YzCategory>)[]).ToList();
            var potential = cards.Select(c => (IReadOnlyList<int>)Enumerable.Range(0, YzRules.Categories)
                .Select(i => rolled && c[i] is null ? YzRules.Potential(c, _dice, (YzCategory)i) : 0).ToList()).ToList();
            var joker = rolled && cards.Any(c => YzRules.IsJoker(c, _dice));
            return new YzHand(_phase, me.Id, me.Name, myTurn, myTurn && _rollsUsed < 3, rolled && _rollsUsed < 3, rolled, joker,
                myTurn ? 3 - _rollsUsed : 0, legal, potential);
        }
    }

    // ----------------------------------------------------------------------------------- inside

    private YzPlayerInfo Info(Seat_ p, bool current)
    {
        var columns = Enumerable.Range(0, YzRules.Columns(_mode)).Select(c =>
        {
            var card = p.Cards[c].Select(x => x).ToArray();
            var upper = YzRules.UpperSubtotal(card);
            var bonus = YzRules.BonusFor(card);
            var lower = YzRules.LowerSubtotal(card) + p.YahtzeeBonuses[c] * YzRules.YahtzeeBonus;
            return new YzColumn(YzRules.Multipliers[c], card, p.YahtzeeBonuses[c], upper, bonus, lower);
        }).ToList();
        return new YzPlayerInfo(p.Id, p.Name, columns, columns.Sum(c => c.Scaled), current);
    }

    private void NewGame()
    {
        foreach (var p in _players) p.Clear();
        _phase = YzPhase.Playing;
        _round = 1;
        _turn = 0;
        _winners = [];
        ResetDice();
        _dirty = true;
    }

    private void ResetDice()
    {
        Array.Clear(_dice); Array.Clear(_held); Array.Clear(_rolled);
        _rollsUsed = 0;
        _turnSeq++;
    }

    private void AdvanceTurn()
    {
        _turn++;
        if (_turn >= _players.Count)
        {
            _turn = 0;
            _round++;
        }
        if (_round > YzRules.Columns(_mode) * YzRules.Categories)
        {
            _phase = YzPhase.GameOver;
            var top = _players.Max(p => Info(p, false).Total);
            _winners = _players.Where(p => Info(p, false).Total == top).Select(p => p.Id).ToList();
            ResetDice();
        }
        else ResetDice();
        _dirty = true;
    }

    private bool IsCurrent(Guid token) => _players.Count > _turn && _players[_turn].Token == token;
    private bool IsMember(Guid token) => _players.Any(p => p.Token == token);

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        bool dirty;
        lock (_gate)
        {
            result = action();
            dirty = _dirty;
            if (dirty) _version++;
            _dirty = false;
        }
        if (dirty) Changed?.Invoke();
        return result;
    }

    private static bool TryCleanText(string? text, int max, out string clean)
    {
        var chars = (text ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray();
        clean = string.Join(' ', new string(chars).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > max) clean = clean[..max].Trim();
        return clean.Length > 0;
    }
}

public sealed class YahtzeeRoomManager
{
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";
    private readonly ConcurrentDictionary<string, YahtzeeGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public YahtzeeGame Create(YzMode mode = YzMode.Single)
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12)) _games.TryRemove(old, out _);

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new YahtzeeGame(code, mode: mode);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public YahtzeeGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
