using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Wizard;

/// <summary>
/// One game of Wizard for three to six players. Up to six real players join; the rest of the seats are filled with computer players of the chosen
/// level. The rounds go from one card each up to the whole deck dealt out (60 divided by the number of players), so a table of three plays twenty
/// rounds and a table of six plays ten.
///
/// Each round the dealer changes (clockwise). The next card is turned up for trump (a Wizard lets the dealer name the trump, a Jester means no trump,
/// and the last round has no card to turn). The player to the dealer's left bids first, then clockwise, each seeing the bids before; they can bid
/// anything from zero to the number of cards. The same player leads the first trick, and each trick is led by the winner of the one before. A round
/// scores 20 plus 10 a trick for hitting the bid exactly, and minus 10 for every trick missed either way.
///
/// The computer players act on a timer, a moment after it becomes their turn, so the game feels like people are playing; the timer also ends the pause
/// that lets everyone see a trick before it is cleared. Like the other games, every action returns a <see cref="Result"/> instead of throwing, and all
/// state sits behind one lock. One event, <see cref="Changed"/>, tells the screens something changed.
/// </summary>
public sealed class WizardGame : IDisposable
{
    public const int MinTable = 3;
    public const int MaxTable = 6;
    public const int MaxHumans = 6;
    public const int NameMaxLength = 16;
    public const int TrickPauseMs = 2600;
    public const int DefaultBotDelayMs = 1100;

    private static readonly string[] BotNames = ["Merlin", "Morgana", "Circe", "Prospero", "Medea", "Taliesin"];

    private sealed class Chair
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public bool IsBot { get; init; }
        public WizLevel Level { get; init; }
        public int Score { get; set; }
        /// <summary>How readily this bot leads a Wizard early (a temperament, about 0.5 to 1.5).</summary>
        public double Eager { get; init; } = 1.0;
    }

    private sealed record LastTrick(List<(int Seat, int Card)> Plays, int Winner);

    private readonly object _gate = new();
    private readonly string _code;
    private readonly Random _rng;
    private readonly Func<DateTime> _now;
    private readonly bool _clockGiven;
    private readonly Func<int, IReadOnlyList<int>>? _deckFor;
    private readonly int _botDelayMs;

    private WizPhase _phase = WizPhase.Lobby;
    private readonly List<Chair> _chairs = [];
    private int _tableSize = 4;
    private WizBotSetting _botSetting = WizBotSetting.Medium;
    private int _roundNo;
    private int _firstDealer;
    private int _dealer;
    private WizRound _r = new(3);
    private int _trumpCard = -1;
    private int _bidSeat;
    private readonly bool[] _seen = new bool[WizCard.Count];
    private readonly List<int> _playedThisRound = [];
    private LastTrick? _lastTrick;
    private DateTime _pauseUntil;
    private bool _endPending;
    private DateTime? _botDueAt;
    private readonly List<WizRoundRecord> _history = [];
    private List<Guid> _winners = [];
    private int _version;
    private bool _dirty;
    private Timer? _timer;

    /// <param name="deckFor">For tests: the order of the 60 cards for a round (given its number). The first cards go to the hands, seat by seat, and the next one is turned up for trump.</param>
    public WizardGame(string code, Random? rng = null, Func<DateTime>? clock = null, Func<int, IReadOnlyList<int>>? deckFor = null, int botDelayMs = DefaultBotDelayMs)
    {
        _code = code;
        _rng = rng ?? new Random();
        _clockGiven = clock is not null;
        _now = clock ?? (() => DateTime.UtcNow);
        _deckFor = deckFor;
        _botDelayMs = botDelayMs;
    }

    public string Code => _code;
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;

    /// <summary>Anything on the table changed. Everyone redraws.</summary>
    public event Action? Changed;

    private int N => _chairs.Count;
    private int Rounds => 60 / Math.Max(1, N);

    // ---------------------------------------------------------------------------------------
    // The lobby
    // ---------------------------------------------------------------------------------------

    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_phase != WizPhase.Lobby) return JoinResult.Fail("The game has already started.");
        if (_chairs.Count >= MaxHumans) return JoinResult.Fail($"The table is full ({MaxHumans} players).");
        if (!TryCleanText(name, NameMaxLength, out var clean)) return JoinResult.Fail("Please enter a name.");
        if (_chairs.Any(c => string.Equals(c.Name, clean, StringComparison.OrdinalIgnoreCase))) return JoinResult.Fail("Someone already has that name.");
        var chair = new Chair { Name = clean };
        _chairs.Add(chair);
        _dirty = true;
        return JoinResult.Success(chair.Token);
    });

    public Result RemovePlayer(Guid token, Guid playerId) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != WizPhase.Lobby) return Result.Fail("Players can only be removed in the lobby.");
        var chair = _chairs.FirstOrDefault(c => c.Id == playerId);
        if (chair is null) return Result.Fail("That player isn't here.");
        _chairs.Remove(chair);
        _dirty = true;
        return Result.Success;
    });

    /// <summary>How many seats the table has (three to six; computer players fill the ones people don't) and how well the computer players play.</summary>
    public Result SetTable(Guid token, int tableSize, WizBotSetting botSetting) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != WizPhase.Lobby) return Result.Fail("Change that in the lobby.");
        if (tableSize is < MinTable or > MaxTable) return Result.Fail($"A table has {MinTable} to {MaxTable} seats.");
        if (!Enum.IsDefined(botSetting)) return Result.Fail("That isn't a choice.");
        _tableSize = tableSize;
        _botSetting = botSetting;
        _dirty = true;
        return Result.Success;
    });

    /// <summary>Seats everyone (computer players fill the empty seats) and deals the first round.</summary>
    public Result Start(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can start the game.");
        if (_phase != WizPhase.Lobby) return Result.Fail("The game has already started.");
        if (_chairs.Count == 0) return Result.Fail("Nobody has joined yet.");
        var size = Math.Clamp(Math.Max(_tableSize, _chairs.Count), MinTable, MaxTable);
        var names = BotNames.Where(b => _chairs.All(c => !string.Equals(c.Name, b, StringComparison.OrdinalIgnoreCase))).OrderBy(_ => _rng.Next()).ToList();
        var bots = size - _chairs.Count;
        for (var i = 0; i < bots; i++)
        {
            var level = _botSetting == WizBotSetting.Random ? (WizLevel)_rng.Next(3) : (WizLevel)(int)_botSetting;
            _chairs.Add(new Chair { Name = names[i], IsBot = true, Level = level, Eager = 0.5 + _rng.NextDouble() });
        }
        // Seat everybody around the table at random.
        for (var i = _chairs.Count - 1; i > 0; i--) { var j = _rng.Next(i + 1); (_chairs[i], _chairs[j]) = (_chairs[j], _chairs[i]); }
        NewGame();
        if (!_clockGiven) _timer ??= new Timer(_ => Tick(), null, 300, 300);
        return Result.Success;
    });

    /// <summary>Another game with the same people at the same seats.</summary>
    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != WizPhase.GameOver) return Result.Fail("The game isn't over yet.");
        NewGame();
        return Result.Success;
    });

    /// <summary>Back to the lobby: the computer players leave and the table can be set up again.</summary>
    public Result BackToLobby(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase is not (WizPhase.GameOver or WizPhase.RoundOver)) return Result.Fail("Finish the game first.");
        _chairs.RemoveAll(c => c.IsBot);
        foreach (var c in _chairs) c.Score = 0;
        _phase = WizPhase.Lobby;
        _roundNo = 0;
        _history.Clear();
        _winners = [];
        _lastTrick = null;
        _botDueAt = null;
        _dirty = true;
        return Result.Success;
    });

    /// <summary>On to the next round, once everyone has seen how the last one went.</summary>
    public Result Continue(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != WizPhase.RoundOver) return Result.Fail("There's no round to move on from.");
        BeginRound();
        return Result.Success;
    });

    // ---------------------------------------------------------------------------------------
    // Playing
    // ---------------------------------------------------------------------------------------

    public Result ChooseTrump(Guid token, int suit) => Run(() =>
    {
        if (_phase != WizPhase.ChoosingTrump) return Result.Fail("Nobody is choosing trump now.");
        if (!TrySeat(token, out var seat)) return Result.Fail("Only players can do that.");
        if (seat != _dealer) return Result.Fail("The dealer chooses the trump.");
        if (suit is < 0 or > 3) return Result.Fail("That isn't a suit.");
        DoChooseTrump(suit);
        return Result.Success;
    });

    public Result Bid(Guid token, int tricks) => Run(() =>
    {
        if (_phase != WizPhase.Bidding) return Result.Fail("It isn't time to bid.");
        if (!TrySeat(token, out var seat)) return Result.Fail("Only players can do that.");
        if (seat != _bidSeat) return Result.Fail("It isn't your turn to bid.");
        if (tricks < 0 || tricks > _roundNo) return Result.Fail($"Bid from 0 to {_roundNo}.");
        DoBid(seat, tricks);
        return Result.Success;
    });

    public Result Play(Guid token, int card) => Run(() =>
    {
        if (_phase != WizPhase.Playing) return Result.Fail("It isn't time to play a card.");
        if (!TrySeat(token, out var seat)) return Result.Fail("Only players can do that.");
        if (_lastTrick is not null) return Result.Fail("Wait while the trick is cleared.");
        if (seat != _r.ToPlay) return Result.Fail("It isn't your turn.");
        if (!_r.Hands[seat].Contains(card)) return Result.Fail("You don't have that card.");
        if (!_r.Legal(seat).Contains(card)) return Result.Fail("You have to follow suit.");
        DoPlay(seat, card);
        return Result.Success;
    });

    /// <summary>Applies anything that should already have happened: a computer player's move, the end of the pause after a trick.</summary>
    public void Tick() => Run(() => Result.Success);

    // ---------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var chair = _chairs.FirstOrDefault(c => !c.IsBot && c.Token == token);
            return chair is null ? new Seat(Role.Spectator) : new Seat(Role.Player, chair.Id);
        }
    }

    public WizSnapshot Snapshot()
    {
        lock (_gate)
        {
            var inRound = _phase is WizPhase.ChoosingTrump or WizPhase.Bidding or WizPhase.Playing or WizPhase.RoundOver or WizPhase.GameOver && _roundNo > 0;
            Guid? actor = ActorId();
            var seats = new List<WizSeatInfo>();
            for (var i = 0; i < _chairs.Count; i++)
            {
                var c = _chairs[i];
                int? bid = inRound && i < _r.N && _r.Bids[i] >= 0 ? _r.Bids[i] : null;
                var mask = 0;
                if (inRound && i < _r.N) for (var s = 0; s < 4; s++) if (_r.Void[i, s]) mask |= 1 << s;
                seats.Add(new WizSeatInfo(c.Id, c.Name, c.IsBot, c.IsBot ? c.Level.ToString() : null, c.Score, bid,
                    inRound && i < _r.N ? _r.Won[i] : 0, inRound && i < _r.N ? _r.Hands[i].Count : 0, mask,
                    inRound && i == _dealer, actor == c.Id));
            }

            var plays = new List<WizPlay>();
            int? led = null;
            Guid? trickWinner = null;
            if (inRound)
            {
                var source = _lastTrick?.Plays ?? _r.Trick;
                foreach (var (seat, card) in source) plays.Add(new WizPlay(_chairs[seat].Id, card));
                var l = WizRound.LedOf(source);
                led = l >= 0 ? l : null;
                if (_lastTrick is not null) trickWinner = _chairs[_lastTrick.Winner].Id;
            }
            int? trumpCard = inRound && _trumpCard >= 0 ? _trumpCard : null;
            int? trumpSuit = inRound && _phase != WizPhase.ChoosingTrump && _r.Trump >= 0 ? _r.Trump : null;
            return new WizSnapshot(_code, _phase, _version, _roundNo, Rounds, Math.Max(_tableSize, _chairs.Count), _botSetting, seats,
                trumpCard, trumpSuit, led, plays, trickWinner, actor, _history.ToList(), _winners.ToList());
        }
    }

    /// <summary>One player's own cards, or null for a stranger.</summary>
    public WizHand? Hand(Guid token)
    {
        lock (_gate)
        {
            var seat = _chairs.FindIndex(c => !c.IsBot && c.Token == token);
            if (seat < 0) return null;
            var running = _phase is WizPhase.ChoosingTrump or WizPhase.Bidding or WizPhase.Playing or WizPhase.RoundOver or WizPhase.GameOver && _roundNo > 0;
            var cards = running ? SortHand(_r.Hands[seat]) : [];
            var toPlay = _phase == WizPhase.Playing && _lastTrick is null && _r.ToPlay == seat;
            var legal = toPlay ? _r.Legal(seat) : [];
            return new WizHand(_phase, _chairs[seat].Id, _chairs[seat].Name, seat, cards, legal,
                _phase == WizPhase.Bidding && _bidSeat == seat, toPlay, _phase == WizPhase.ChoosingTrump && _dealer == seat, running ? _roundNo : 0);
        }
    }

    /// <summary>Anything that doesn't add up (for the tests): every card where it should be, once.</summary>
    public List<string> Audit()
    {
        lock (_gate)
        {
            var problems = new List<string>();
            if (_roundNo == 0 || _phase == WizPhase.Lobby) return problems;
            var all = new List<int>();
            foreach (var h in _r.Hands) all.AddRange(h);
            all.AddRange(_playedThisRound);
            if (_trumpCard >= 0) all.Add(_trumpCard);
            if (all.Count != all.Distinct().Count()) problems.Add("a card appears twice");
            if (all.Any(c => c is < 0 or >= WizCard.Count)) problems.Add("a card that isn't in the deck");
            var dealt = N * _roundNo;
            if (all.Count != dealt + (_trumpCard >= 0 ? 1 : 0)) problems.Add($"{all.Count} cards in play for a deal of {dealt}");
            if (_phase is WizPhase.Playing)
            {
                var done = _roundNo - _r.TricksLeft;
                for (var i = 0; i < N; i++)
                {
                    var inTrick = _r.Trick.Any(t => t.Seat == i) ? 1 : 0;
                    if (_r.Hands[i].Count != _roundNo - done - inTrick) problems.Add($"{_chairs[i].Name} holds {_r.Hands[i].Count} cards");
                }
                if (_r.Won.Sum() != done) problems.Add("tricks won don't add up");
            }
            return problems;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    // ---------------------------------------------------------------------------------------
    // Inside
    // ---------------------------------------------------------------------------------------

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        bool dirty;
        lock (_gate)
        {
            Settle();
            result = action();
            Settle();
            dirty = _dirty;
            if (dirty) _version++;
            _dirty = false;
        }
        if (dirty) Changed?.Invoke();
        return result;
    }

    /// <summary>Does what is due: ends the pause after a trick, and lets a computer player move when its moment has come.</summary>
    private void Settle()
    {
        for (var guard = 0; guard < 500; guard++)
        {
            var now = _now();
            if (_lastTrick is not null)
            {
                if (now < _pauseUntil) return;
                _lastTrick = null;
                _dirty = true;
                if (_endPending) { _endPending = false; EndRound(); }
                else ScheduleBot();
                continue;
            }
            if (_botDueAt is { } due && now >= due && BotAct()) continue;
            return;
        }
    }

    private void NewGame()
    {
        foreach (var c in _chairs) c.Score = 0;
        _roundNo = 0;
        _history.Clear();
        _winners = [];
        _firstDealer = _rng.Next(N);
        BeginRound();
    }

    private void BeginRound()
    {
        _roundNo++;
        var n = N;
        _dealer = (_firstDealer + _roundNo - 1) % n;
        _lastTrick = null;
        _endPending = false;
        _playedThisRound.Clear();
        Array.Clear(_seen);

        var deck = _deckFor?.Invoke(_roundNo)?.ToList() ?? Enumerable.Range(0, WizCard.Count).OrderBy(_ => _rng.Next()).ToList();
        _r = new WizRound(n) { Leader = (_dealer + 1) % n, TricksLeft = _roundNo };
        for (var i = 0; i < n; i++)
        {
            _r.Hands[i].AddRange(deck.Skip(i * _roundNo).Take(_roundNo));
        }
        var next = n * _roundNo;
        _trumpCard = next < WizCard.Count ? deck[next] : -1;
        _r.Trump = -1;
        _phase = WizPhase.Bidding;
        if (_trumpCard >= 0)
        {
            _seen[_trumpCard] = true;
            if (WizCard.IsWizard(_trumpCard)) _phase = WizPhase.ChoosingTrump;      // the dealer names the trump
            else if (WizCard.IsNumber(_trumpCard)) _r.Trump = WizCard.Suit(_trumpCard);
        }
        _bidSeat = (_dealer + 1) % n;
        _dirty = true;
        ScheduleBot();
    }

    private void DoChooseTrump(int suit)
    {
        _r.Trump = suit;
        _phase = WizPhase.Bidding;
        _dirty = true;
        ScheduleBot();
    }

    private void DoBid(int seat, int tricks)
    {
        _r.Bids[seat] = tricks;
        _bidSeat = (_bidSeat + 1) % N;
        if (_r.Bids.All(b => b >= 0)) _phase = WizPhase.Playing;
        _dirty = true;
        ScheduleBot();
    }

    private void DoPlay(int seat, int card)
    {
        _r.Play(seat, card);
        _seen[card] = true;
        _playedThisRound.Add(card);
        _dirty = true;
        if (_r.Trick.Count < N) { ScheduleBot(); return; }
        var plays = new List<(int Seat, int Card)>(_r.Trick);
        var winner = _r.FinishTrick();
        _lastTrick = new LastTrick(plays, winner);
        _pauseUntil = _now().AddMilliseconds(TrickPauseMs);
        _endPending = _r.TricksLeft == 0;
        _botDueAt = null;
    }

    private void EndRound()
    {
        var lines = new List<WizRoundLine>();
        for (var i = 0; i < N; i++)
        {
            var points = WizRound.Score(_r.Bids[i], _r.Won[i]);
            _chairs[i].Score += points;
            lines.Add(new WizRoundLine(_chairs[i].Id, _r.Bids[i], _r.Won[i], points, _chairs[i].Score));
        }
        _history.Add(new WizRoundRecord(_roundNo, _roundNo, _chairs[_dealer].Id, _r.Trump, lines));
        _botDueAt = null;
        if (_roundNo >= Rounds)
        {
            var top = _chairs.Max(c => c.Score);
            _winners = _chairs.Where(c => c.Score == top).Select(c => c.Id).ToList();
            _phase = WizPhase.GameOver;
        }
        else _phase = WizPhase.RoundOver;
        _dirty = true;
    }

    /// <summary>Whose move it is (a player or a computer player), or -1.</summary>
    private int ActorSeat()
    {
        if (_lastTrick is not null) return -1;
        return _phase switch
        {
            WizPhase.ChoosingTrump => _dealer,
            WizPhase.Bidding => _bidSeat,
            WizPhase.Playing => _r.ToPlay,
            _ => -1
        };
    }

    private Guid? ActorId() => ActorSeat() is var s and >= 0 && s < _chairs.Count ? _chairs[s].Id : null;

    private void ScheduleBot()
    {
        var seat = ActorSeat();
        if (seat < 0 || !_chairs[seat].IsBot) { _botDueAt = null; return; }
        var jitter = _botDelayMs == 0 ? 0 : _rng.Next(-250, 350);
        _botDueAt = _now().AddMilliseconds(Math.Max(0, _botDelayMs + jitter));
    }

    private bool BotAct()
    {
        _botDueAt = null;
        var seat = ActorSeat();
        if (seat < 0 || !_chairs[seat].IsBot) return false;
        var chair = _chairs[seat];
        switch (_phase)
        {
            case WizPhase.ChoosingTrump:
                DoChooseTrump(WizBots.ChooseTrump(_r.Hands[seat]));
                break;
            case WizPhase.Bidding:
                DoBid(seat, WizBots.Bid(chair.Level, MaskedView(seat), seat, _seen, _rng));
                break;
            case WizPhase.Playing:
                DoPlay(seat, WizBots.Play(chair.Level, MaskedView(seat), seat, _seen, _rng, chair.Eager));
                break;
            default:
                return false;
        }
        return true;
    }

    /// <summary>The round as one seat can see it: its own hand, and only the sizes of the others'.</summary>
    private WizRound MaskedView(int seat)
    {
        var view = _r.Clone();
        for (var i = 0; i < N; i++)
        {
            if (i == seat) continue;
            var count = view.Hands[i].Count;
            view.Hands[i].Clear();
            for (var k = 0; k < count; k++) view.Hands[i].Add(-1);
        }
        return view;
    }

    private static readonly int[] SuitOrder = [0, 1, 3, 2];   // spades, hearts, clubs, diamonds: neighbours alternate colors

    private static List<int> SortHand(IEnumerable<int> hand) => hand
        .OrderBy(c => WizCard.IsWizard(c) ? 0 : WizCard.IsNumber(c) ? 1 : 2)
        .ThenBy(c => WizCard.IsNumber(c) ? Array.IndexOf(SuitOrder, WizCard.Suit(c)) : 0)
        .ThenByDescending(WizCard.Rank)
        .ThenBy(c => c)
        .ToList();

    private bool TrySeat(Guid token, out int seat)
    {
        seat = _chairs.FindIndex(c => !c.IsBot && c.Token == token);
        return seat >= 0;
    }

    private bool IsMember(Guid token) => _chairs.Any(c => !c.IsBot && c.Token == token);

    private static bool TryCleanText(string? text, int max, out string clean)
    {
        var chars = (text ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray();
        clean = string.Join(' ', new string(chars).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > max) clean = clean[..max].Trim();
        return clean.Length > 0;
    }
}

public sealed class WizardRoomManager
{
    // No vowels, so a room code can never spell a word you'd rather not show on the big screen.
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";

    private readonly ConcurrentDictionary<string, WizardGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public WizardGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12) && _games.TryRemove(old, out var removed)) removed.Dispose();

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new WizardGame(code);
            if (_games.TryAdd(code, game)) return game;
            game.Dispose();
        }
    }

    public WizardGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
