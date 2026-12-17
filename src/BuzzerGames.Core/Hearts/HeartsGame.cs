using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Hearts;

/// <summary>
/// One game of Hearts for four. One to four people join; computer players take the empty seats (two people sit across from each other). Each hand
/// everyone passes three cards (left, right, across, then none, and round again), the holder of the 2 of clubs leads, and you try to take as few
/// points as you can: a heart is 1 and the Queen of Spades is 13 (the Jack of Diamonds is nothing special). Nobody may play a point card on the first
/// trick unless they hold nothing else, and hearts cannot be led until a heart has been played. Taking all 26 points is shooting the moon: the
/// shooter chooses to take 26 off their own score or to add 26 to everybody else's. The game ends when someone reaches 100; the lowest score wins and
/// ties share the win.
///
/// The computer players move on a timer, a moment after it becomes their turn. All state sits behind one lock; every action returns a
/// <see cref="Result"/>; one event, <see cref="Changed"/>, says something changed.
/// </summary>
public sealed class HeartsGame : IDisposable
{
    public const int Table = 4;
    public const int NameMaxLength = 16;
    public const int EndScore = 100;
    public const int TrickPauseMs = 2200;
    public const int DefaultBotDelayMs = 1000;

    private static readonly string[] BotNames = ["Cupid", "Valentine", "Juliet", "Casanova", "Rosie", "Romeo"];

    private sealed class Chair
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public bool IsBot { get; init; }
        public HsLevel Level { get; init; }
        public int Score { get; set; }
    }

    private readonly object _gate = new();
    private readonly string _code;
    private readonly Random _rng;
    private readonly Func<DateTime> _now;
    private readonly bool _clockGiven;
    private readonly Func<int, IReadOnlyList<int>>? _deckFor;
    private readonly int _botDelayMs;

    private readonly List<Chair> _people = [];
    private List<Chair> _seats = [];
    private HsPhase _phase = HsPhase.Lobby;
    private HsBotSetting _botSetting = HsBotSetting.Medium;
    private int _handNo;
    private HRound _r = new();
    private readonly List<int>?[] _passed = new List<int>?[4];
    private readonly List<int>[] _received = [[], [], [], []];
    private bool _hasLast;
    private DateTime _pauseUntil;
    private int _moonSeat = -1;
    private DateTime? _botDueAt;
    private readonly List<HsHandRecord> _history = [];
    private List<Guid> _winners = [];
    private int _version;
    private bool _dirty;
    private Timer? _timer;

    /// <param name="deckFor">For tests: the order of the 52 cards for a hand (given its number from 1). The first thirteen go to the first seat, and so on.</param>
    public HeartsGame(string code, Random? rng = null, Func<DateTime>? clock = null, Func<int, IReadOnlyList<int>>? deckFor = null, int botDelayMs = DefaultBotDelayMs)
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

    // ------------------------------------------------------------------ the lobby

    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_phase != HsPhase.Lobby) return JoinResult.Fail("The game has already started.");
        if (_people.Count >= Table) return JoinResult.Fail("The table is full (4 players).");
        if (!TryCleanText(name, NameMaxLength, out var clean)) return JoinResult.Fail("Please enter a name.");
        if (_people.Any(c => string.Equals(c.Name, clean, StringComparison.OrdinalIgnoreCase))) return JoinResult.Fail("Someone already has that name.");
        var chair = new Chair { Name = clean };
        _people.Add(chair);
        _dirty = true;
        return JoinResult.Success(chair.Token);
    });

    public Result RemovePlayer(Guid token, Guid playerId) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != HsPhase.Lobby) return Result.Fail("Players can only be removed in the lobby.");
        var chair = _people.FirstOrDefault(c => c.Id == playerId);
        if (chair is null) return Result.Fail("That player isn't here.");
        _people.Remove(chair);
        _dirty = true;
        return Result.Success;
    });

    /// <summary>How well the computer players play (they fill every seat people don't).</summary>
    public Result SetBots(Guid token, HsBotSetting setting) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != HsPhase.Lobby) return Result.Fail("Change that in the lobby.");
        if (!Enum.IsDefined(setting)) return Result.Fail("That isn't a choice.");
        _botSetting = setting;
        _dirty = true;
        return Result.Success;
    });

    public Result Start(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can start the game.");
        if (_phase != HsPhase.Lobby) return Result.Fail("The game has already started.");
        SeatEveryone();
        NewGame();
        return Result.Success;
    });

    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != HsPhase.GameOver) return Result.Fail("The game isn't over yet.");
        NewGame();
        return Result.Success;
    });

    public Result BackToLobby(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != HsPhase.GameOver) return Result.Fail("Finish the game first.");
        _seats = [];
        _phase = HsPhase.Lobby;
        _history.Clear();
        _winners = [];
        _handNo = 0;
        _botDueAt = null;
        _dirty = true;
        return Result.Success;
    });

    // ------------------------------------------------------------------ a hand

    /// <summary>Choose the three cards to pass. They change hands once everybody has chosen.</summary>
    public Result PassCards(Guid token, IReadOnlyList<int> cards) => Run(() =>
    {
        if (_phase != HsPhase.Passing) return Result.Fail("There is no passing right now.");
        if (!TrySeat(token, out var seat)) return Result.Fail("Only players can do that.");
        if (_passed[seat] is not null) return Result.Fail("You have already chosen your cards.");
        if (cards.Count != 3 || cards.Distinct().Count() != 3) return Result.Fail("Choose exactly three cards.");
        if (cards.Any(c => !_r.Hands[seat].Contains(c))) return Result.Fail("You don't hold one of those cards.");
        _passed[seat] = [.. cards];
        _dirty = true;
        if (_passed.All(p => p is not null)) DoPass();
        return Result.Success;
    });

    public Result Play(Guid token, int card) => Run(() =>
    {
        if (_phase != HsPhase.Playing) return Result.Fail("The game isn't being played.");
        if (!TrySeat(token, out var seat)) return Result.Fail("Only players can do that.");
        if (_hasLast) return Result.Fail("Wait for the trick to be cleared.");
        if (_r.ToPlay != seat) return Result.Fail("It isn't your turn.");
        if (!_r.Legal(seat).Contains(card)) return Result.Fail(WhyNot(seat, card));
        DoPlay(seat, card);
        return Result.Success;
    });

    /// <summary>The player who shot the moon chooses: add 26 to everyone else (true) or take 26 off their own score (false).</summary>
    public Result ChooseMoon(Guid token, bool addToOthers) => Run(() =>
    {
        if (_phase != HsPhase.MoonChoice) return Result.Fail("Nobody is shooting the moon.");
        if (!TrySeat(token, out var seat) || seat != _moonSeat) return Result.Fail("Only the player who shot the moon chooses.");
        ApplyScores(addToOthers);
        return Result.Success;
    });

    /// <summary>Deal the next hand.</summary>
    public Result Continue(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != HsPhase.HandOver) return Result.Fail("The hand isn't over.");
        BeginHand();
        return Result.Success;
    });

    /// <summary>Applies anything that is due: a computer player's move, the end of the pause after a trick.</summary>
    public void Tick() => Run(() => Result.Success);

    // ------------------------------------------------------------------ reading

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var chair = _people.FirstOrDefault(c => c.Token == token);
            return chair is null ? new Seat(Role.Spectator) : new Seat(Role.Player, chair.Id);
        }
    }

    public HsSnapshot Snapshot()
    {
        lock (_gate)
        {
            var seated = _phase != HsPhase.Lobby && _seats.Count == Table;
            var list = seated ? _seats : _people;
            var actor = ActorId();
            var seats = new List<HsSeatInfo>();
            for (var i = 0; i < list.Count; i++)
            {
                var c = list[i];
                seats.Add(new HsSeatInfo(c.Id, c.Name, c.IsBot, c.IsBot ? c.Level.ToString() : null, c.Score,
                    seated ? _r.Taken[i] : 0, seated ? _r.Hands[i].Count : 0, actor == c.Id, seated && _phase == HsPhase.Passing && _passed[i] is not null));
            }
            var plays = new List<HsPlay>();
            Guid? trickWinner = null;
            int? led = null;
            if (seated)
            {
                var source = _hasLast ? _r.LastTrick : _r.Trick;
                foreach (var (seat, card) in source) plays.Add(new HsPlay(_seats[seat].Id, card));
                if (source.Count > 0) led = HsCard.Suit(source[0].Card);
                if (_hasLast) trickWinner = _seats[_r.LastWinner].Id;
            }
            return new HsSnapshot(_code, _phase, _version, _handNo, HsPass.Direction(Math.Max(0, _handNo - 1)), _botSetting, seats, plays, trickWinner, led,
                seated && _r.HeartsBroken, actor, _moonSeat >= 0 ? _seats[_moonSeat].Id : null, _history.ToList(), _winners.ToList());
        }
    }

    public HsHand? Hand(Guid token)
    {
        lock (_gate)
        {
            var seat = _seats.Count == Table ? _seats.FindIndex(c => c.Token == token) : -1;
            if (seat < 0)
            {
                var person = _people.FirstOrDefault(c => c.Token == token);
                return person is null ? null : new HsHand(_phase, person.Id, person.Name, -1, [], [], [], false, false, false, null);
            }
            var running = _phase is HsPhase.Passing or HsPhase.Playing or HsPhase.MoonChoice or HsPhase.HandOver or HsPhase.GameOver && _handNo > 0;
            var cards = running ? SortHand(_r.Hands[seat]) : [];
            var toPlay = _phase == HsPhase.Playing && !_hasLast && _r.ToPlay == seat;
            var direction = HsPass.Direction(_handNo - 1);
            var passTo = direction == 3 ? null : _seats[(seat + HsPass.Offset(direction)) % Table].Name;
            return new HsHand(_phase, _seats[seat].Id, _seats[seat].Name, seat, cards, toPlay ? SortHand(_r.Legal(seat)) : [], [.. _received[seat]],
                _phase == HsPhase.Passing && _passed[seat] is null, toPlay, _phase == HsPhase.MoonChoice && _moonSeat == seat, passTo);
        }
    }

    /// <summary>Anything that doesn't add up (for the tests): every card where it should be, once.</summary>
    public List<string> Audit()
    {
        lock (_gate)
        {
            var problems = new List<string>();
            if (_handNo == 0 || _phase == HsPhase.Lobby) return problems;
            var all = new List<int>();
            foreach (var h in _r.Hands) all.AddRange(h);
            for (var c = 0; c < 52; c++) if (_r.Played[c]) all.Add(c);
            if (all.Count != all.Distinct().Count()) problems.Add("a card appears twice");
            if (all.Count != 52) problems.Add($"{all.Count} cards in play");
            if (_phase == HsPhase.Playing)
                for (var i = 0; i < Table; i++)
                {
                    var inTrick = _r.Trick.Count(t => t.Seat == i);
                    if (_r.Hands[i].Count != 13 - _r.TrickNo - inTrick) problems.Add($"seat {i} holds {_r.Hands[i].Count} cards");
                }
            return problems;
        }
    }

    public void Dispose()
    {
        lock (_gate) { _timer?.Dispose(); _timer = null; }
    }

    // ------------------------------------------------------------------ inside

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

    private void SeatEveryone()
    {
        var bots = Table - _people.Count;
        var names = BotNames.Where(b => _people.All(c => !string.Equals(c.Name, b, StringComparison.OrdinalIgnoreCase))).OrderBy(_ => _rng.Next()).ToList();
        var made = new List<Chair>();
        for (var i = 0; i < bots; i++)
        {
            var level = _botSetting == HsBotSetting.Random ? (HsLevel)_rng.Next(3) : (HsLevel)(int)_botSetting;
            made.Add(new Chair { Name = names[i], IsBot = true, Level = level });
        }
        // two people sit across from each other; otherwise people first
        var p = _people;
        _seats = p.Count switch
        {
            2 => [p[0], made[0], p[1], made[1]],
            _ => [.. p, .. made]
        };
    }

    private void NewGame()
    {
        foreach (var c in _seats) c.Score = 0;
        _handNo = 0;
        _history.Clear();
        _winners = [];
        _moonSeat = -1;
        BeginHand();
        if (!_clockGiven && _seats.Any(c => c.IsBot)) _timer ??= new Timer(_ => Tick(), null, 300, 300);
    }

    private void BeginHand()
    {
        _handNo++;
        _hasLast = false;
        _moonSeat = -1;
        for (var i = 0; i < Table; i++) { _passed[i] = null; _received[i].Clear(); }
        var deck = _deckFor?.Invoke(_handNo)?.ToList() ?? Enumerable.Range(0, 52).OrderBy(_ => _rng.Next()).ToList();
        _r = new HRound();
        for (var i = 0; i < Table; i++) _r.Hands[i].AddRange(deck.Skip(i * 13).Take(13));
        if (HsPass.Direction(_handNo - 1) == 3) StartPlay();
        else { _phase = HsPhase.Passing; ScheduleBot(); }
        _dirty = true;
    }

    private void DoPass()
    {
        var offset = HsPass.Offset(HsPass.Direction(_handNo - 1));
        for (var i = 0; i < Table; i++)
            foreach (var c in _passed[i]!) _r.Hands[i].Remove(c);
        for (var i = 0; i < Table; i++)
        {
            var to = (i + offset) % Table;
            _r.Hands[to].AddRange(_passed[i]!);
            _received[to].AddRange(_passed[i]!);
        }
        StartPlay();
    }

    private void StartPlay()
    {
        _phase = HsPhase.Playing;
        _r.ToPlay = _r.Hands.ToList().FindIndex(h => h.Contains(HsCard.TwoOfClubs));
        _dirty = true;
        ScheduleBot();
    }

    private void DoPlay(int seat, int card)
    {
        var took = _r.Play(seat, card);
        _dirty = true;
        if (took >= 0)
        {
            _hasLast = true;
            _pauseUntil = _now().AddMilliseconds(TrickPauseMs);
            _botDueAt = null;
        }
        else ScheduleBot();
    }

    private void AfterTrick()
    {
        _hasLast = false;
        _dirty = true;
        if (!_r.Over) { ScheduleBot(); return; }
        var shooter = _r.Shooter();
        if (shooter >= 0) { _moonSeat = shooter; _phase = HsPhase.MoonChoice; ScheduleBot(); }
        else ApplyScores(null);
    }

    private void ApplyScores(bool? addToOthers)
    {
        var taken = _r.Taken.ToArray();
        var change = taken.ToArray();
        Guid? shooterId = null;
        if (_moonSeat >= 0)
        {
            shooterId = _seats[_moonSeat].Id;
            for (var i = 0; i < Table; i++) change[i] = addToOthers == true ? (i == _moonSeat ? 0 : 26) : (i == _moonSeat ? -26 : 0);
        }
        for (var i = 0; i < Table; i++) _seats[i].Score += change[i];
        _history.Add(new HsHandRecord(_handNo, HsPass.Direction(_handNo - 1), taken, change, _seats.Select(c => c.Score).ToArray(), shooterId, _moonSeat >= 0 ? addToOthers : null));
        _moonSeat = -1;
        _botDueAt = null;
        if (_seats.Max(c => c.Score) >= EndScore)
        {
            var low = _seats.Min(c => c.Score);
            _winners = _seats.Where(c => c.Score == low).Select(c => c.Id).ToList();
            _phase = HsPhase.GameOver;
            _timer?.Dispose();
            _timer = null;
        }
        else _phase = HsPhase.HandOver;
        _dirty = true;
    }

    private string WhyNot(int seat, int card)
    {
        if (!_r.Hands[seat].Contains(card)) return "You don't hold that card.";
        if (_r.Trick.Count == 0)
        {
            if (_r.TrickNo == 0) return "The 2 of clubs leads the first trick.";
            return "Hearts haven't been broken yet: lead something else.";
        }
        if (_r.Hands[seat].Any(c => HsCard.Suit(c) == _r.LedSuit)) return "You have to follow suit.";
        return "No points on the first trick: play another card.";
    }

    // ------------------------------------------------------------------ the computer players

    private Guid? ActorId()
    {
        if (_phase == HsPhase.Playing && !_hasLast && _seats.Count == Table) return _seats[_r.ToPlay].Id;
        if (_phase == HsPhase.MoonChoice && _moonSeat >= 0) return _seats[_moonSeat].Id;
        return null;
    }

    private void Settle()
    {
        for (var guard = 0; guard < 500; guard++)
        {
            var now = _now();
            if (_hasLast)
            {
                if (now < _pauseUntil) return;
                AfterTrick();
                continue;
            }
            if (_botDueAt is { } due && now >= due && BotAct()) continue;
            return;
        }
    }

    private void ScheduleBot()
    {
        _botDueAt = null;
        if (_seats.Count != Table) return;
        var botTurn = _phase switch
        {
            HsPhase.Passing => _seats.Select((c, i) => c.IsBot && _passed[i] is null).Any(x => x),
            HsPhase.Playing => !_hasLast && _seats[_r.ToPlay].IsBot,
            HsPhase.MoonChoice => _seats[_moonSeat].IsBot,
            _ => false
        };
        if (botTurn) _botDueAt = _now().AddMilliseconds(_botDelayMs);
    }

    private bool BotAct()
    {
        _botDueAt = null;
        switch (_phase)
        {
            case HsPhase.Passing:
                for (var i = 0; i < Table; i++)
                    if (_seats[i].IsBot && _passed[i] is null)
                        _passed[i] = [.. HeartsBots.ChoosePass(_seats[i].Level, _r.Hands[i], _rng)];
                _dirty = true;
                if (_passed.All(p => p is not null)) DoPass();
                return true;
            case HsPhase.Playing:
            {
                var seat = _r.ToPlay;
                DoPlay(seat, HeartsBots.Play(_seats[seat].Level, MaskedView(seat), seat, _rng));
                return true;
            }
            case HsPhase.MoonChoice:
                ApplyScores(HeartsBots.AddToOthers(_seats.Select(c => c.Score).ToArray(), _moonSeat));
                return true;
            default:
                return false;
        }
    }

    /// <summary>The hand as one seat can see it: its own cards, and only the sizes of the others'.</summary>
    private HRound MaskedView(int seat)
    {
        var view = _r.Clone();
        for (var i = 0; i < Table; i++)
        {
            if (i == seat) continue;
            var count = view.Hands[i].Count;
            view.Hands[i].Clear();
            for (var k = 0; k < count; k++) view.Hands[i].Add(-1);
        }
        return view;
    }

    private static readonly int[] SuitOrder = [0, 1, 3, 2];   // spades, hearts, clubs, diamonds: neighbours alternate colours

    private static List<int> SortHand(IEnumerable<int> hand) => hand
        .OrderBy(c => Array.IndexOf(SuitOrder, HsCard.Suit(c)))
        .ThenByDescending(HsCard.Rank)
        .ToList();

    private bool TrySeat(Guid token, out int seat)
    {
        seat = _seats.Count == Table ? _seats.FindIndex(c => c.Token == token) : -1;
        return seat >= 0;
    }

    private bool IsMember(Guid token) => _people.Any(c => c.Token == token);

    private static bool TryCleanText(string? text, int max, out string clean)
    {
        var chars = (text ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray();
        clean = string.Join(' ', new string(chars).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > max) clean = clean[..max].Trim();
        return clean.Length > 0;
    }
}

public sealed class HeartsRoomManager
{
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";
    private readonly ConcurrentDictionary<string, HeartsGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public HeartsGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12) && _games.TryRemove(old, out var removed)) removed.Dispose();

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new HeartsGame(code);
            if (_games.TryAdd(code, game)) return game;
            game.Dispose();
        }
    }

    public HeartsGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
