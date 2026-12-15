using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Nertz;

/// <summary>
/// One game of Nertz (also called Pounce): everybody plays solitaire at the same time, from their own deck, onto piles in the middle
/// that everybody shares. There is no emcee. The server decides every race: actions are handled one at a time, in the order they arrive,
/// so when two phones go for the same spot in the middle exactly one wins and the other is told it was too slow.
///
/// A deal gives each player a Nertz pile of 13 cards (only the top is face up), four work piles of one card each, and a stream (the
/// other 35 cards) that is turned over three at a time. Aces go to the middle and start piles that anyone can build up in the same suit,
/// ace to king. Work piles build down in alternating colors, and a run of cards moves as one. The Nertz pile is the one to empty:
/// the moment a player plays their last Nertz card, the round ends. Each card a player got into the middle scores a point; each card
/// left in their Nertz pile costs two.
///
/// Like the other games, every action returns a <see cref="Result"/> instead of throwing and all state sits behind one lock. Three events
/// keep the screens fresh without redrawing everybody for every card: <see cref="Changed"/> (the phase or the roster changed: everyone),
/// <see cref="TableChanged"/> (the middle or the counters changed: the big screen) and <see cref="HandChanged"/> (one player's own layout
/// changed: just that phone).
/// </summary>
public sealed class NertzGame : IDisposable
{
    public const int MinPlayers = 1;      // one is only practice, but it's handy for trying things out
    public const int MaxPlayers = 16;

    /// <summary>How many decks a player can choose from: the twelve in the box. Players past twelve get an extra deck automatically.</summary>
    public const int DeckChoices = 12;
    public const int NameMaxLength = 16;
    public const int NertzSize = 13;
    public const int WorkPiles = 4;
    public const int FlipCount = 3;
    public const int DefaultTarget = 100;
    public const int MinTarget = 10;
    public const int MaxTarget = 500;
    public const int CountdownMs = 4000;

    private readonly object _gate = new();
    private readonly string _code;
    private readonly Random _rng;
    private readonly Func<DateTime> _now;
    private readonly Func<int, IEnumerable<NertzCard>>? _deckFor;

    private sealed class Player
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public required int Color { get; set; }

        public bool Dealt { get; set; }
        public List<NertzCard> Nertz { get; set; } = [];      // the top is the last card
        public List<NertzCard>[] Work { get; set; } = [[], [], [], []];   // bottom to top
        public List<NertzCard> Stock { get; set; } = [];      // face down; the next card to turn is the last
        public List<NertzCard> Waste { get; set; } = [];      // face up; the top is the last
        public int Played { get; set; }
        public int Score { get; set; }
        public bool Stuck { get; set; }
        public bool Ready { get; set; }       // in the lobby: has settled on a deck
    }

    private sealed class Pile(int id, NertzSuit suit)
    {
        public int Id { get; } = id;
        public NertzSuit Suit { get; } = suit;
        public List<NertzCard> Cards { get; } = [];
        public NertzCard Top => Cards[^1];
        public bool Complete => Cards.Count > 0 && Top.Rank == 13;
    }

    private NertzPhase _phase = NertzPhase.Lobby;
    private readonly List<Player> _players = [];
    private readonly List<Pile> _piles = [];
    private int _nextPileId = 1;
    private int _round;
    private int _target = DefaultTarget;
    private NertzLook _look = new();
    private readonly List<NertzRoundRecord> _history = [];
    private DateTime _goAt;
    private Guid? _caller;
    private List<NertzRoundLine> _lines = [];
    private List<Guid> _winners = [];
    private bool _tie;
    private int _version;
    private Timer? _timer;

    // What to tell the screens after the lock is released.
    private bool _phaseDirty;
    private bool _tableDirty;
    private readonly HashSet<Guid> _dirtyHands = [];

    /// <param name="deckFor">For tests: the order of the 52 cards a player's deck is dealt in (nertz pile first, then the four work piles, then the stream). Left out, decks are shuffled.</param>
    public NertzGame(string code, Random? rng = null, Func<DateTime>? clock = null, Func<int, IEnumerable<NertzCard>>? deckFor = null)
    {
        _code = code;
        _rng = rng ?? new Random();
        _now = clock ?? (() => DateTime.UtcNow);
        _deckFor = deckFor;
    }

    public string Code => _code;
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;

    /// <summary>The phase or the roster changed. Everyone redraws.</summary>
    public event Action? Changed;

    /// <summary>The middle, or something the big screen counts, changed. It can be raised many times a second, so handlers must be quick.</summary>
    public event Action? TableChanged;

    /// <summary>One player's own layout changed (the argument is their player id).</summary>
    public event Action<Guid>? HandChanged;

    // ---------------------------------------------------------------------------------------
    // Joining and the lobby
    // ---------------------------------------------------------------------------------------

    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_phase is not (NertzPhase.Lobby or NertzPhase.RoundOver))
            return JoinResult.Fail("A round is being played. You can join between rounds.");
        if (_players.Count >= MaxPlayers) return JoinResult.Fail($"The table is full ({MaxPlayers} players).");
        if (!TryCleanText(name, NameMaxLength, out var clean)) return JoinResult.Fail("Please enter a name.");
        if (_players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase))) return JoinResult.Fail("Someone already has that name.");
        var color = Enumerable.Range(0, MaxPlayers).First(c => _players.All(p => p.Color != c));
        var player = new Player { Name = clean, Color = color };
        _players.Add(player);
        _phaseDirty = _tableDirty = true;
        return JoinResult.Success(player.Token);
    });

    public Result RemovePlayer(Guid token, Guid playerId) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != NertzPhase.Lobby) return Result.Fail("Players can only be removed in the lobby.");
        var player = _players.FirstOrDefault(p => p.Id == playerId);
        if (player is null) return Result.Fail("That player isn't here.");
        _players.Remove(player);
        _phaseDirty = _tableDirty = true;
        return Result.Success;
    });

    /// <summary>The score that wins the game, checked at the end of each round.</summary>
    public Result SetTargetScore(Guid token, int target) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != NertzPhase.Lobby) return Result.Fail("Change that in the lobby.");
        if (target < MinTarget || target > MaxTarget) return Result.Fail($"Pick between {MinTarget} and {MaxTarget}.");
        _target = target;
        _phaseDirty = true;
        return Result.Success;
    });

    /// <summary>How the table looks (background and card fronts), for everyone. Chosen in the lobby, before the first deal.</summary>
    public Result SetLook(Guid token, int table, int face) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != NertzPhase.Lobby) return Result.Fail("Change that in the lobby.");
        if (table < 0 || table >= NertzLook.Tables || face < 0 || face >= NertzLook.Faces)
            return Result.Fail("That choice isn't on the list.");
        _look = new NertzLook(table, face);
        _phaseDirty = true;
        return Result.Success;
    });

    /// <summary>
    /// A player picks which of the twelve decks is theirs (0 to 11). Nobody else may hold the same deck. Chosen in the lobby, before the first deal.
    /// A table of more than twelve gets the extra decks (12 and up) handed out automatically as people join.
    /// </summary>
    public Result ChooseDeck(Guid token, int deck) => Run(() =>
    {
        var me = _players.FirstOrDefault(p => p.Token == token);
        if (me is null) return Result.Fail("Only players can do that.");
        if (_phase != NertzPhase.Lobby) return Result.Fail("Pick your deck in the lobby.");
        if (deck < 0 || deck >= DeckChoices) return Result.Fail("That deck isn't on the list.");
        if (me.Color != deck && _players.Any(p => p.Color == deck)) return Result.Fail("Somebody already has that deck.");
        me.Color = deck;
        me.Ready = true;   // picking one is settling on it
        _phaseDirty = _tableDirty = true;
        return Result.Success;
    });

    /// <summary>
    /// A player says they're happy with the deck they have (or takes that back to change it). The cards can't be dealt until every player has settled
    /// on a deck, so nobody is dealt in with a deck they didn't choose.
    /// </summary>
    public Result SetDeckReady(Guid token, bool ready) => Run(() =>
    {
        var me = _players.FirstOrDefault(p => p.Token == token);
        if (me is null) return Result.Fail("Only players can do that.");
        if (_phase != NertzPhase.Lobby) return Result.Fail("Pick your deck in the lobby.");
        me.Ready = ready;
        _phaseDirty = _tableDirty = true;
        return Result.Success;
    });

    /// <summary>Deals the first round. Anyone can start the game.</summary>
    public Result Start(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can start the game.");
        if (_phase != NertzPhase.Lobby) return Result.Fail("The game has already started.");
        if (_players.Count < MinPlayers) return Result.Fail("Nobody has joined yet.");
        var waiting = _players.Where(p => !p.Ready).Select(p => p.Name).ToList();
        if (waiting.Count > 0) return Result.Fail("Waiting for " + string.Join(", ", waiting) + " to pick a deck.");
        foreach (var p in _players) p.Score = 0;
        _round = 0;
        _history.Clear();
        Deal();
        return Result.Success;
    });

    /// <summary>Deals the next round, once the scores have been looked at. Anyone can do it.</summary>
    public Result NextRound(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != NertzPhase.RoundOver) return Result.Fail("There's no round to deal yet.");
        Deal();
        return Result.Success;
    });

    /// <summary>A finished game starts again with the same players and fresh scores.</summary>
    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != NertzPhase.GameOver) return Result.Fail("The game isn't over.");
        foreach (var p in _players) p.Score = 0;
        _round = 0;
        _history.Clear();
        Deal();
        return Result.Success;
    });

    /// <summary>Throws the game away and returns to the lobby (to add people or change the target). Scores are cleared.</summary>
    public Result BackToLobby(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase == NertzPhase.Lobby) return Result.Fail("You're already in the lobby.");
        _timer?.Dispose();
        _timer = null;
        _piles.Clear();
        foreach (var p in _players) Reset(p);
        _round = 0;
        _history.Clear();
        _caller = null;
        _lines = [];
        _winners = [];
        _tie = false;
        _phase = NertzPhase.Lobby;
        MarkEverythingDirty();
        return Result.Success;
    });

    // ---------------------------------------------------------------------------------------
    // Playing
    // ---------------------------------------------------------------------------------------

    /// <summary>Turns the stream over, three cards at a time. When the stream runs out, the pile of turned cards is flipped back over (in the same order) and turned again.</summary>
    public Result Flip(Guid token) => Run(() =>
    {
        if (!TryPlayer(token, out var p, out var fail)) return fail;
        if (p.Stock.Count == 0)
        {
            // The stream is used up: this tap only turns the turned pile back over, so you see the stream full and the turned pile empty.
            // The next tap turns over the first three again.
            if (p.Waste.Count == 0) return Result.Fail("There's nothing left to turn over.");
            p.Stock = Enumerable.Reverse(p.Waste).ToList();
            p.Waste = [];
            Acted(p);
            return Result.Success;
        }
        for (var i = 0; i < FlipCount && p.Stock.Count > 0; i++)
        {
            p.Waste.Add(p.Stock[^1]);
            p.Stock.RemoveAt(p.Stock.Count - 1);
        }
        Acted(p);
        return Result.Success;
    });

    /// <summary>
    /// Sends a card to the middle: onto the pile it fits, or a new pile if it's an ace. Only the top card of a pile can go. If more than one pile
    /// fits, the oldest takes it. Whoever's request reaches the server first gets the spot; a later one finds it taken and fails.
    /// </summary>
    public Result PlayToCenter(Guid token, NertzSource from) => Run(() =>
    {
        if (!TryPlayer(token, out var p, out var fail)) return fail;
        if (!TrySource(p, from, out var list, out var index, out var error)) return Result.Fail(error);
        if (index != list.Count - 1) return Result.Fail("Only the top card of a pile can go to the middle.");

        var card = list[index];
        Pile? pile;
        if (card.Rank == 1)
        {
            pile = new Pile(_nextPileId++, card.Suit);
            _piles.Add(pile);
        }
        else
        {
            pile = _piles.FirstOrDefault(x => !x.Complete && x.Suit == card.Suit && x.Top.Rank == card.Rank - 1);
            if (pile is null) return Result.Fail("The middle can't take that right now.");
        }

        list.RemoveAt(index);
        pile.Cards.Add(card);
        p.Played++;
        foreach (var other in _players)   // somebody moved, so nobody is stuck any more
            if (other.Stuck)
            {
                other.Stuck = false;
                _phaseDirty = true;
                _dirtyHands.Add(other.Id);
            }
        Acted(p);
        _tableDirty = true;
        if (p.Nertz.Count == 0) EndRound(p);
        return Result.Success;
    });

    /// <summary>
    /// Moves a card, or a run of cards, onto one of your four work piles. A work pile takes a card one rank lower and the opposite color,
    /// and an empty one takes anything. Cards from your Nertz pile or the stream must be the top card; from another work pile you can pick up a run.
    /// </summary>
    public Result Move(Guid token, NertzSource from, int toWork) => Run(() =>
    {
        if (!TryPlayer(token, out var p, out var fail)) return fail;
        if (toWork is < 0 or >= WorkPiles) return Result.Fail("There's no such pile.");
        if (!TrySource(p, from, out var list, out var index, out var error)) return Result.Fail(error);
        if (from.Zone == NertzZone.Work && from.Pile == toWork) return Result.Fail("That card is already there.");
        if (from.Zone != NertzZone.Work && index != list.Count - 1) return Result.Fail("Only the top card can move.");

        var target = p.Work[toWork];
        var first = list[index];
        if (target.Count > 0)
        {
            var top = target[^1];
            if (top.IsRed == first.IsRed || top.Rank != first.Rank + 1)
                return Result.Fail("That doesn't fit: a work pile builds down, red on black.");
        }

        var run = list.GetRange(index, list.Count - index);
        list.RemoveRange(index, run.Count);
        target.AddRange(run);
        Acted(p);
        if (from.Zone == NertzZone.Nertz)
        {
            _tableDirty = true;   // the big screen counts everyone's Nertz piles
            if (p.Nertz.Count == 0) EndRound(p);
        }
        return Result.Success;
    });

    /// <summary>
    /// Says the table is stuck (or takes it back). When two thirds of the players say so, nobody can do anything and the round is scored as it
    /// stands. Any card played to the middle takes everybody's vote back.
    /// </summary>
    public Result SetStuck(Guid token, bool stuck) => Run(() =>
    {
        if (!TryPlayer(token, out var p, out var fail)) return fail;
        if (p.Stuck == stuck) return Result.Success;
        p.Stuck = stuck;
        _phaseDirty = true;   // everybody's phone shows how many are stuck
        _dirtyHands.Add(p.Id);
        if (stuck && StuckVotes() >= StuckNeeded()) EndRound(null);
        return Result.Success;
    });

    /// <summary>Applies anything that should already have happened: the countdown finishing. Called by a timer, and before every action.</summary>
    public void Tick() => Run(() => Result.Success);

    // ---------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var player = _players.FirstOrDefault(p => p.Token == token);
            return player is null ? new Seat(Role.Spectator) : new Seat(Role.Player, player.Id);
        }
    }

    public NertzSnapshot Snapshot()
    {
        lock (_gate)
        {
            var players = _players.Select(p => new NertzPlayerInfo(p.Id, p.Name, p.Color, p.Nertz.Count, p.Played, p.Score, p.Stuck, p.Ready)).ToList();
            var piles = _piles.Select(x => new NertzPileInfo(x.Id, x.Suit, x.Top.Rank, x.Top.Owner, x.Cards.Count, x.Complete)).ToList();
            return new NertzSnapshot(_code, _phase, _version, _round, _target, players, piles, GoInMs(), _caller, _lines, _winners, _tie, StuckVotes(), StuckNeeded(), _look, _history.ToList());
        }
    }

    /// <summary>One player's own layout, or null for a stranger.</summary>
    public NertzHand? Hand(Guid token)
    {
        lock (_gate)
        {
            var p = _players.FirstOrDefault(x => x.Token == token);
            if (p is null) return null;
            return new NertzHand(
                _phase, _round, p.Color, p.Name,
                p.Nertz.Count > 0 ? p.Nertz[^1] : null, p.Nertz.Count,
                p.Work.Select(w => (IReadOnlyList<NertzCard>)w.ToList()).ToList(),
                p.Waste.Count > 0 ? p.Waste[^1] : null, p.Waste.Count, p.Stock.Count,
                p.Played, p.Score, p.Stuck, GoInMs());
        }
    }

    /// <summary>
    /// Checks the whole table for anything that shouldn't be possible: a lost or doubled card, a broken pile, a wrong score count.
    /// An empty list means all is well. Used by the checks.
    /// </summary>
    public IReadOnlyList<string> Audit()
    {
        lock (_gate)
        {
            var problems = new List<string>();
            if (_phase == NertzPhase.Lobby) return problems;

            foreach (var pile in _piles)
            {
                for (var i = 0; i < pile.Cards.Count; i++)
                {
                    if (pile.Cards[i].Rank != i + 1 || pile.Cards[i].Suit != pile.Suit)
                        problems.Add($"center pile {pile.Id} is not an ace-up run of {pile.Suit}");
                }
            }

            foreach (var p in _players.Where(x => x.Dealt))
            {
                var mine = p.Nertz.Concat(p.Stock).Concat(p.Waste).Concat(p.Work.SelectMany(w => w))
                    .Concat(_piles.SelectMany(x => x.Cards).Where(c => c.Owner == p.Color)).ToList();
                if (mine.Count != 52) problems.Add($"{p.Name} has {mine.Count} cards in play, not 52");
                if (mine.Select(c => c.Id).Distinct().Count() != mine.Count) problems.Add($"{p.Name} has a doubled card");
                if (mine.Any(c => c.Owner != p.Color)) problems.Add($"{p.Name} holds somebody else's card");
                var inMiddle = _piles.SelectMany(x => x.Cards).Count(c => c.Owner == p.Color);
                if (p.Played != inMiddle) problems.Add($"{p.Name} is credited with {p.Played} cards but has {inMiddle} in the middle");
                foreach (var w in p.Work)
                    for (var i = 1; i < w.Count; i++)
                        if (w[i - 1].IsRed == w[i].IsRed || w[i - 1].Rank != w[i].Rank + 1)
                            problems.Add($"{p.Name} has a broken work pile");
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

    /// <summary>Runs one action under the lock, then tells the screens (outside the lock) what changed.</summary>
    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        bool phase, table;
        Guid[] hands;
        lock (_gate)
        {
            Settle();
            result = action();
            phase = _phaseDirty;
            table = _tableDirty;
            hands = [.. _dirtyHands];
            if (phase || table || hands.Length > 0) _version++;
            _phaseDirty = _tableDirty = false;
            _dirtyHands.Clear();
        }
        if (phase) Changed?.Invoke();
        else
        {
            if (table) TableChanged?.Invoke();
            foreach (var id in hands) HandChanged?.Invoke(id);
        }
        return result;
    }

    /// <summary>The countdown ends by itself when its time is up.</summary>
    private void Settle()
    {
        if (_phase == NertzPhase.Countdown && _now() >= _goAt)
        {
            _phase = NertzPhase.Playing;
            MarkEverythingDirty();
        }
    }

    private int GoInMs() => _phase == NertzPhase.Countdown ? (int)Math.Max(0, (_goAt - _now()).TotalMilliseconds) : 0;

    private bool TryPlayer(Guid token, out Player player, out Result fail)
    {
        player = _players.FirstOrDefault(p => p.Token == token)!;
        fail = default;
        if (player is null) { fail = Result.Fail("Only players can do that."); return false; }
        if (_phase == NertzPhase.Countdown) { fail = Result.Fail("Wait for GO!"); return false; }
        if (_phase != NertzPhase.Playing || !player.Dealt) { fail = Result.Fail("There's no round being played."); return false; }
        return true;
    }

    /// <summary>Finds the card a phone says it is moving, and checks it is really there.</summary>
    private static bool TrySource(Player p, NertzSource from, out List<NertzCard> list, out int index, out string error)
    {
        list = [];
        index = -1;
        error = "";
        switch (from.Zone)
        {
            case NertzZone.Nertz: list = p.Nertz; index = p.Nertz.Count - 1; break;
            case NertzZone.Waste: list = p.Waste; index = p.Waste.Count - 1; break;
            case NertzZone.Work:
                if (from.Pile is < 0 or >= WorkPiles) { error = "There's no such pile."; return false; }
                list = p.Work[from.Pile];
                index = from.Index;
                break;
            default: error = "There's no such pile."; return false;
        }
        if (index < 0 || index >= list.Count) { error = "There's no card there."; return false; }
        if (list[index].Id != from.CardId) { error = "That card has already moved."; return false; }
        return true;
    }

    /// <summary>Bookkeeping for any successful move: the player's own layout redraws, and they aren't stuck.</summary>
    private void Acted(Player p)
    {
        if (p.Stuck)
        {
            p.Stuck = false;
            _phaseDirty = true;
        }
        _dirtyHands.Add(p.Id);
    }

    private int StuckVotes() => _players.Count(p => p.Dealt && p.Stuck);

    private int StuckNeeded()
    {
        var n = _players.Count(p => p.Dealt);
        return Math.Max(1, (int)Math.Ceiling(n * 2.0 / 3.0));
    }

    private void Deal()
    {
        _piles.Clear();
        _nextPileId = 1;
        _round++;
        foreach (var p in _players)
        {
            var deck = (_deckFor?.Invoke(p.Color) ?? Shuffled(p.Color)).ToList();
            if (deck.Count != 52 || deck.Select(c => c.Id).Distinct().Count() != 52 || deck.Any(c => c.Owner != p.Color))
                throw new InvalidOperationException("A deck must be the 52 different cards of the player's own color.");
            Reset(p);
            p.Dealt = true;
            p.Nertz = deck.GetRange(0, NertzSize);
            for (var i = 0; i < WorkPiles; i++) p.Work[i] = [deck[NertzSize + i]];
            p.Stock = deck.GetRange(NertzSize + WorkPiles, 52 - NertzSize - WorkPiles);
        }
        _caller = null;
        _lines = [];
        _winners = [];
        _tie = false;
        _goAt = _now().AddMilliseconds(CountdownMs);
        _phase = NertzPhase.Countdown;
        _timer?.Dispose();
        _timer = new Timer(_ => Tick(), null, CountdownMs + 40, Timeout.Infinite);
        MarkEverythingDirty();
    }

    private static void Reset(Player p)
    {
        p.Dealt = false;
        p.Nertz = [];
        p.Work = [[], [], [], []];
        p.Stock = [];
        p.Waste = [];
        p.Played = 0;
        p.Stuck = false;
    }

    private IEnumerable<NertzCard> Shuffled(int color)
    {
        var deck = new List<NertzCard>(52);
        foreach (var suit in Enum.GetValues<NertzSuit>())
            for (var rank = 1; rank <= 13; rank++)
                deck.Add(new NertzCard(color, suit, rank));
        for (var i = deck.Count - 1; i > 0; i--)
        {
            var j = _rng.Next(i + 1);
            (deck[i], deck[j]) = (deck[j], deck[i]);
        }
        return deck;
    }

    /// <summary>The round is over: scores are counted. <paramref name="caller"/> is the player who went out, or null if the table was stuck.</summary>
    private void EndRound(Player? caller)
    {
        _timer?.Dispose();
        _timer = null;
        _caller = caller?.Id;

        var lines = new List<NertzRoundLine>();
        foreach (var p in _players.Where(x => x.Dealt))
        {
            var points = p.Played - 2 * p.Nertz.Count;
            p.Score += points;
            lines.Add(new NertzRoundLine(p.Id, p.Played, p.Nertz.Count, points, p.Score));
        }
        _lines = lines.OrderByDescending(l => l.Points).ThenBy(l => l.NertzLeft).ToList();
        var best = lines.Count == 0 ? 0 : lines.Max(l => l.Points);
        _history.Add(new NertzRoundRecord(_round, _caller, _lines, lines.Where(l => l.Points == best).Select(l => l.PlayerId).ToList()));

        var top = _players.Max(p => p.Score);
        var leaders = _players.Where(p => p.Score == top).ToList();
        _tie = false;
        if (top >= _target && leaders.Count == 1)
        {
            _winners = [leaders[0].Id];
            _phase = NertzPhase.GameOver;
        }
        else
        {
            _tie = top >= _target;   // level at the top: one more round settles it
            _phase = NertzPhase.RoundOver;
        }
        foreach (var p in _players) p.Stuck = false;
        MarkEverythingDirty();
    }

    private void MarkEverythingDirty()
    {
        _phaseDirty = true;
        _tableDirty = true;
        foreach (var p in _players) _dirtyHands.Add(p.Id);
    }

    private bool IsMember(Guid token) => _players.Any(p => p.Token == token);

    private static bool TryCleanText(string? text, int max, out string clean)
    {
        var chars = (text ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray();
        clean = string.Join(' ', new string(chars).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > max) clean = clean[..max].Trim();
        return clean.Length > 0;
    }
}

public sealed class NertzRoomManager
{
    // No vowels, so a room code can never spell a word you'd rather not show on the big screen.
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";

    private readonly ConcurrentDictionary<string, NertzGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public NertzGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12) && _games.TryRemove(old, out var removed)) removed.Dispose();

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new NertzGame(code);
            if (_games.TryAdd(code, game)) return game;
            game.Dispose();
        }
    }

    public NertzGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
