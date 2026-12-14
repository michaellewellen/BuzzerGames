using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Pictionary;

/// <summary>
/// One game of Pictionary on the winding board. Two teams, any size (two or more each). The team whose turn it is stands on a square, the
/// square names the kind of word, and one teammate (taking turns, in the order they joined) draws it on their phone while the rest guess out
/// loud. When the team gets it, they roll a die and move that many squares, and draw again.
///
/// An <b>all play</b> (the red AP squares, and any other word the card marks with a diamond) has both teams drawing the same word at once.
/// If the other team gets it first they steal the turn, but they don't move until they win a drawing on a turn of their own. A team standing
/// on the finish square (an AP) wins the game by winning that all play.
///
/// Like the other games, every action returns a <see cref="Result"/> instead of throwing, all state sits behind one lock, and
/// <see cref="Changed"/> is raised after anything the screens should redraw for. The drawing itself travels separately, through
/// <see cref="Drawn"/>, so a stream of pen strokes doesn't redraw whole screens.
/// </summary>
public sealed class PictionaryGame : IDisposable
{
    public const int MinTeamSize = 2;
    public const int MaxPlayers = 30;
    public const int NameMaxLength = 20;
    public const int DefaultDrawSeconds = 60;
    public const int MinDrawSeconds = 20;
    public const int MaxDrawSeconds = 180;

    public const int MaxPointsPerCall = 400;
    public const int MaxPointsPerCanvas = 60_000;
    public const int MaxStrokes = 600;
    public const double MinPenWidth = 0.002;
    public const double MaxPenWidth = 0.12;

    private static readonly Regex ColorPattern = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);

    private readonly object _gate = new();
    private readonly string _code;
    private readonly IPictionaryContent _content;
    private readonly Random _rng;
    private readonly Func<DateTime> _now;

    private sealed class Player
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public int Team { get; set; } = -1;
    }

    private sealed class StrokeData(int id, string color, double width)
    {
        public int Id { get; } = id;
        public string Color { get; } = color;
        public double Width { get; } = width;
        public List<float> Xy { get; } = [];
    }

    private sealed class Canvas
    {
        public List<StrokeData> Strokes { get; } = [];
        public int Points { get; set; }

        public void Clear()
        {
            Strokes.Clear();
            Points = 0;
        }
    }

    private sealed record Card(string[] Words, bool[] Diamond);

    private PictPhase _phase = PictPhase.Lobby;
    private Guid? _emceeToken;
    private readonly List<Player> _players = [];
    private readonly List<Player>[] _order = [[], []];          // each team's players in drawing order
    private readonly string[] _teamNames = ["Team 1", "Team 2"];
    private readonly int[] _square = [1, 1];
    private readonly int[] _nextDrawer = [0, 0];                // index in the team's order of whoever draws next
    private int _drawMs = DefaultDrawSeconds * 1000;

    // The round.
    private int _active = -1;
    private int _roundId;
    private Card? _card;
    private PictCategory _category;
    private bool _allPlay;
    private string _word = "";
    private readonly Player?[] _drawer = [null, null];
    private readonly bool[] _ready = [false, false];
    private readonly Canvas[] _canvas = [new(), new()];
    private int _msLeft;
    private DateTime _anchor;
    private bool _paused;
    private PictOutcome? _outcome;
    private int _winnerTeam = -1;
    private int _nextTeam = -1;
    private int? _roll;
    private int _rollFrom, _rollTo;

    private int _version;
    private bool _dirty;
    private Timer? _timer;

    public PictionaryGame(string code, IPictionaryContent content, Random? rng = null, Func<DateTime>? clock = null)
    {
        _code = code;
        _content = content;
        _rng = rng ?? new Random();
        _now = clock ?? (() => DateTime.UtcNow);
    }

    public string Code => _code;
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;

    public event Action? Changed;

    /// <summary>A change to a team's drawing. Raised for every few pen points, so handlers must be quick.</summary>
    public event Action<PictDraw>? Drawn;

    // ---------------------------------------------------------------------------------------
    // Joining and the lobby
    // ---------------------------------------------------------------------------------------

    public JoinResult JoinEmcee() => Run(() =>
    {
        if (_emceeToken is not null) return JoinResult.Fail("This game already has an emcee.");
        _emceeToken = Guid.NewGuid();
        return JoinResult.Success(_emceeToken.Value);
    });

    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_phase != PictPhase.Lobby) return JoinResult.Fail("The game has already started. Ask the emcee to go back to the lobby.");
        if (_players.Count >= MaxPlayers) return JoinResult.Fail($"The game is full ({MaxPlayers} players).");
        if (!TryCleanText(name, NameMaxLength, out var clean)) return JoinResult.Fail("Please enter a name.");
        if (_players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase))) return JoinResult.Fail("Someone already has that name.");
        var player = new Player { Name = clean };
        _players.Add(player);
        return JoinResult.Success(player.Token);
    });

    public Result RemovePlayer(Guid emceeToken, Guid playerId) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase != PictPhase.Lobby) return Result.Fail("Players can only be removed in the lobby.");
        var player = _players.FirstOrDefault(p => p.Id == playerId);
        if (player is null) return Result.Fail("That player isn't here.");
        Unseat(player);
        _players.Remove(player);
        return Result.Success;
    });

    /// <summary>A player joins a team. Joining a team puts them last in its drawing order.</summary>
    public Result PickTeam(Guid token, int team) => Run(() =>
    {
        var player = _players.FirstOrDefault(p => p.Token == token);
        if (player is null) return Result.Fail("Only players can pick a team.");
        return Seat(player, team);
    });

    public Result MovePlayer(Guid emceeToken, Guid playerId, int team) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        var player = _players.FirstOrDefault(p => p.Id == playerId);
        return player is null ? Result.Fail("That player isn't here.") : Seat(player, team);
    });

    private Result Seat(Player player, int team)
    {
        if (_phase != PictPhase.Lobby) return Result.Fail("Teams are set once the game starts.");
        if (team is < 0 or > 1) return Result.Fail("There are two teams.");
        if (player.Team == team) return Result.Success;
        Unseat(player);
        player.Team = team;
        _order[team].Add(player);
        return Result.Success;
    }

    private void Unseat(Player player)
    {
        if (player.Team >= 0) _order[player.Team].Remove(player);
        player.Team = -1;
    }

    public Result SetTeamName(Guid emceeToken, int team, string name) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (team is < 0 or > 1) return Result.Fail("There are two teams.");
        if (!TryCleanText(name, NameMaxLength, out var clean)) return Result.Fail("Please enter a name.");
        if (string.Equals(clean, _teamNames[1 - team], StringComparison.OrdinalIgnoreCase)) return Result.Fail("The teams need different names.");
        _teamNames[team] = clean;
        return Result.Success;
    });

    public Result SetDrawSeconds(Guid emceeToken, int seconds) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase == PictPhase.Drawing) return Result.Fail("Change that between drawings.");
        if (seconds < MinDrawSeconds || seconds > MaxDrawSeconds) return Result.Fail($"Pick between {MinDrawSeconds} and {MaxDrawSeconds} seconds.");
        _drawMs = seconds * 1000;
        return Result.Success;
    });

    /// <summary>Starts the game: both teams on START, and a random team goes first.</summary>
    public Result Start(Guid emceeToken) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can start the game.");
        if (_phase != PictPhase.Lobby) return Result.Fail("The game has already started.");
        var waiting = _players.Where(p => p.Team < 0).Select(p => p.Name).ToList();
        if (waiting.Count > 0) return Result.Fail("Still waiting for " + string.Join(", ", waiting) + " to pick a team.");
        for (var t = 0; t < 2; t++)
            if (_order[t].Count < MinTeamSize) return Result.Fail($"{_teamNames[t]} needs at least {MinTeamSize} players ({_order[t].Count} so far).");

        _square[0] = _square[1] = 1;
        _nextDrawer[0] = _nextDrawer[1] = 0;
        BeginTurn(_rng.Next(2));
        return Result.Success;
    });

    /// <summary>Throws the game away and returns to the lobby. The teams stay as they are.</summary>
    public Result BackToLobby(Guid emceeToken) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase == PictPhase.Lobby) return Result.Fail("You're already in the lobby.");
        _timer?.Dispose();
        _timer = null;
        _square[0] = _square[1] = 1;
        _nextDrawer[0] = _nextDrawer[1] = 0;
        _active = _nextTeam = _winnerTeam = -1;
        _card = null;
        _word = "";
        _drawer[0] = _drawer[1] = null;
        _outcome = null;
        _roll = null;
        _paused = false;
        foreach (var c in _canvas) c.Clear();
        _roundId++;
        _phase = PictPhase.Lobby;
        return Result.Success;
    });

    // ---------------------------------------------------------------------------------------
    // A round
    // ---------------------------------------------------------------------------------------

    /// <summary>A drawer says they're ready. When every drawer is, the word appears and the clock starts.</summary>
    public Result Ready(Guid token) => Run(() =>
    {
        if (_phase != PictPhase.Ready) return Result.Fail("There's nothing to get ready for.");
        var player = _players.FirstOrDefault(p => p.Token == token);
        if (player is null || !IsDrawer(player)) return Result.Fail("You're not drawing this round.");
        _ready[player.Team] = true;
        if (Enumerable.Range(0, 2).All(t => _drawer[t] is null || _ready[t])) StartDrawing();
        return Result.Success;
    });

    /// <summary>The emcee starts the clock without waiting for everyone to tap.</summary>
    public Result StartRound(Guid emceeToken) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase != PictPhase.Ready) return Result.Fail("There's nothing to start.");
        StartDrawing();
        return Result.Success;
    });

    /// <summary>The person whose turn it is to draw is away: the next teammate in the order draws instead.</summary>
    public Result SwapDrawer(Guid emceeToken, int team) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase != PictPhase.Ready) return Result.Fail("Swap the drawer before the clock starts.");
        if (team is < 0 or > 1 || _drawer[team] is null) return Result.Fail("That team isn't drawing this round.");
        _nextDrawer[team]++;
        _drawer[team] = DrawerOf(team);
        _ready[team] = false;
        return Result.Success;
    });

    /// <summary>Deals a different card, before the clock starts (for a word that can't be drawn).</summary>
    public Result NewCard(Guid emceeToken) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase != PictPhase.Ready) return Result.Fail("Deal a new card before the clock starts.");
        SetUpRound(_active);
        return Result.Success;
    });

    /// <summary>A drawer's team has guessed it. In an all play whichever drawer taps first wins the round.</summary>
    public Result GotIt(Guid token) => Run(() =>
    {
        if (_phase != PictPhase.Drawing) return Result.Fail("Nothing is being drawn right now.");
        var player = _players.FirstOrDefault(p => p.Token == token);
        if (player is null || !IsDrawer(player)) return Result.Fail("Only a drawer can say their team got it.");
        Fold();
        Resolve(player.Team);
        return Result.Success;
    });

    /// <summary>The emcee decides who got it: a team, or null for nobody.</summary>
    public Result Award(Guid emceeToken, int? team) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase != PictPhase.Drawing) return Result.Fail("Nothing is being drawn right now.");
        if (team is not null && (team < 0 || team > 1 || _drawer[team.Value] is null)) return Result.Fail("That team isn't drawing this round.");
        Fold();
        Resolve(team ?? -1);
        return Result.Success;
    });

    public Result Pause(Guid emceeToken) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase != PictPhase.Drawing) return Result.Fail("There's no drawing to pause.");
        if (_paused) return Result.Fail("Already paused.");
        Fold();
        _paused = true;
        return Result.Success;
    });

    public Result Resume(Guid emceeToken) => Run(() =>
    {
        if (!IsEmcee(emceeToken)) return Result.Fail("Only the emcee can do that.");
        if (_phase != PictPhase.Drawing || !_paused) return Result.Fail("The clock isn't paused.");
        _paused = false;
        _anchor = _now();
        return Result.Success;
    });

    /// <summary>The team that guessed it rolls (anyone on it, or the emcee). The server picks the number; the swipe only asks for it.</summary>
    public Result RollDie(Guid token) => Run(() =>
    {
        if (_phase != PictPhase.Roll) return Result.Fail("Nobody is rolling right now.");
        if (_roll is not null) return Result.Fail("The die has already been rolled.");
        var team = _winnerTeam;
        var player = _players.FirstOrDefault(p => p.Token == token);
        if (!IsEmcee(token) && (player is null || player.Team != team)) return Result.Fail("It isn't your team's roll.");

        _roll = _rng.Next(1, 7);
        _rollFrom = _square[team];
        _rollTo = Math.Min(_rollFrom + _roll.Value, PictionaryBoard.Squares);
        _square[team] = _rollTo;
        return Result.Success;
    });

    /// <summary>Moves on to the next drawing: after a result, or once the die has been rolled. The emcee or anyone on the team that is up can tap it.</summary>
    public Result Continue(Guid token) => Run(() =>
    {
        if (_phase == PictPhase.Roll && _roll is null) return Result.Fail("The die hasn't been rolled yet.");
        if (_phase is not (PictPhase.Result or PictPhase.Roll)) return Result.Fail("There's nothing to continue.");
        var player = _players.FirstOrDefault(p => p.Token == token);
        if (!IsEmcee(token) && (player is null || player.Team != _nextTeam)) return Result.Fail("Only the emcee or the team that's up can do that.");
        BeginTurn(_nextTeam);
        return Result.Success;
    });

    /// <summary>Lets the clock catch up with real time. A timer calls this when time should run out; tests call it by hand.</summary>
    public Result Tick()
    {
        bool raise;
        lock (_gate)
        {
            Settle();
            raise = _dirty;
            if (raise) _version++;
            _dirty = false;
            Reschedule();
        }
        if (raise) Changed?.Invoke();
        return Result.Success;
    }

    // ---------------------------------------------------------------------------------------
    // The drawing
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// A drawer adds pen points. <paramref name="xy"/> is x0, y0, x1, y1, ... as fractions of the canvas. <paramref name="start"/> begins a new stroke
    /// with the given id; otherwise the points continue that stroke.
    /// </summary>
    public Result Draw(Guid token, int strokeId, string color, double width, float[] xy, bool start)
    {
        PictDraw? delta = null;
        Result result;
        bool raise;
        lock (_gate)
        {
            Settle();
            result = ApplyDraw(token, strokeId, color, width, xy, start, out delta);
            raise = _dirty;
            if (raise) _version++;
            _dirty = false;
            Reschedule();
        }
        if (raise) Changed?.Invoke();
        if (delta is not null) Drawn?.Invoke(delta);
        return result;
    }

    private Result ApplyDraw(Guid token, int strokeId, string color, double width, float[] xy, bool start, out PictDraw? delta)
    {
        delta = null;
        var drawer = CurrentDrawer(token, out var error);
        if (drawer is null) return Result.Fail(error!);
        if (xy is null || xy.Length < 2 || xy.Length % 2 != 0 || xy.Length > MaxPointsPerCall * 2) return Result.Fail("That stroke wasn't understood.");
        if (color is null || !ColorPattern.IsMatch(color)) return Result.Fail("That color isn't allowed.");

        var canvas = _canvas[drawer.Team];
        if (canvas.Points + xy.Length / 2 > MaxPointsPerCanvas) return Result.Fail("That's a lot of drawing! Clear it and start over.");

        var clean = new float[xy.Length];
        for (var i = 0; i < xy.Length; i++) clean[i] = float.IsFinite(xy[i]) ? Math.Clamp(xy[i], 0f, 1f) : 0f;
        var pen = Math.Clamp(double.IsFinite(width) ? width : 0.01, MinPenWidth, MaxPenWidth);

        StrokeData stroke;
        if (start)
        {
            if (canvas.Strokes.Count >= MaxStrokes) return Result.Fail("That's a lot of strokes! Clear it and start over.");
            if (canvas.Strokes.Any(s => s.Id == strokeId)) return Result.Fail("That stroke already exists.");
            stroke = new StrokeData(strokeId, color.ToLowerInvariant(), pen);
            canvas.Strokes.Add(stroke);
        }
        else
        {
            stroke = canvas.Strokes.LastOrDefault(s => s.Id == strokeId)!;
            if (stroke is null) return Result.Fail("That stroke isn't on the canvas.");
        }

        var from = stroke.Xy.Count;
        stroke.Xy.AddRange(clean);
        canvas.Points += clean.Length / 2;
        delta = new PictDraw(drawer.Team, _roundId, PictDrawKind.Points, stroke.Id, stroke.Color, stroke.Width, from, clean);
        return Result.Success;
    }

    /// <summary>Takes back the drawer's last stroke.</summary>
    public Result UndoStroke(Guid token)
    {
        PictDraw? delta = null;
        Result result;
        lock (_gate)
        {
            Settle();
            var drawer = CurrentDrawer(token, out var error);
            if (drawer is null) result = Result.Fail(error!);
            else
            {
                var canvas = _canvas[drawer.Team];
                if (canvas.Strokes.Count == 0) result = Result.Fail("There's nothing to undo.");
                else
                {
                    var last = canvas.Strokes[^1];
                    canvas.Strokes.RemoveAt(canvas.Strokes.Count - 1);
                    canvas.Points -= last.Xy.Count / 2;
                    delta = new PictDraw(drawer.Team, _roundId, PictDrawKind.Undo, last.Id, null, 0, 0, []);
                    result = Result.Success;
                }
            }
        }
        if (delta is not null) Drawn?.Invoke(delta);
        return result;
    }

    /// <summary>Wipes the drawer's canvas.</summary>
    public Result ClearCanvas(Guid token)
    {
        PictDraw? delta = null;
        Result result;
        lock (_gate)
        {
            Settle();
            var drawer = CurrentDrawer(token, out var error);
            if (drawer is null) result = Result.Fail(error!);
            else
            {
                _canvas[drawer.Team].Clear();
                delta = new PictDraw(drawer.Team, _roundId, PictDrawKind.Clear, 0, null, 0, 0, []);
                result = Result.Success;
            }
        }
        if (delta is not null) Drawn?.Invoke(delta);
        return result;
    }

    /// <summary>A team's drawing so far, for a screen that is joining in part way through.</summary>
    public PictCanvasSnapshot GetCanvas(int team)
    {
        lock (_gate)
        {
            if (team is < 0 or > 1) return new PictCanvasSnapshot(_roundId, []);
            return new PictCanvasSnapshot(_roundId,
                _canvas[team].Strokes.Select(s => new PictStroke(s.Id, s.Color, s.Width, [.. s.Xy])).ToList());
        }
    }

    private Player? CurrentDrawer(Guid token, out string? error)
    {
        error = null;
        if (_phase != PictPhase.Drawing) { error = "Nothing is being drawn right now."; return null; }
        if (_paused) { error = "The clock is paused."; return null; }
        var player = _players.FirstOrDefault(p => p.Token == token);
        if (player is null || !IsDrawer(player)) { error = "You're not drawing this round."; return null; }
        return player;
    }

    // ---------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            if (_emceeToken == token) return new Seat(Role.Emcee);
            var player = _players.FirstOrDefault(p => p.Token == token);
            return player is null ? new Seat(Role.Spectator) : new Seat(Role.Player, player.Id);
        }
    }

    /// <summary>The word, for the drawing team's drawer (once the clock is running) or the emcee. Nobody else may see it until the round is over.</summary>
    public PictWord? WordFor(Guid token)
    {
        lock (_gate)
        {
            if (_card is null || _phase is PictPhase.Lobby or PictPhase.GameOver) return null;
            if (IsEmcee(token)) return new PictWord(_category, _word, _allPlay);
            var player = _players.FirstOrDefault(p => p.Token == token);
            if (player is null || !IsDrawer(player) || _phase == PictPhase.Ready) return null;
            return new PictWord(_category, _word, _allPlay);
        }
    }

    public PictSnapshot Snapshot()
    {
        lock (_gate)
        {
            Settle();
            var now = _now();
            var inRound = _phase is PictPhase.Ready or PictPhase.Drawing or PictPhase.Result or PictPhase.Roll;

            var players = _players.Select(p => new PictPlayerInfo(p.Id, p.Name, p.Team)).ToList();
            var teams = Enumerable.Range(0, 2).Select(t => new PictTeamInfo(
                t, _teamNames[t], _square[t],
                _order[t].Select(p => new PictPlayerInfo(p.Id, p.Name, p.Team)).ToList(),
                _order[t].Count == 0 ? 0 : _nextDrawer[t] % _order[t].Count)).ToList();

            var drawers = new List<PictDrawerInfo>();
            if (_phase is PictPhase.Ready or PictPhase.Drawing)
                for (var t = 0; t < 2; t++)
                    if (_drawer[t] is { } d) drawers.Add(new PictDrawerInfo(t, d.Id, _ready[t] || _phase == PictPhase.Drawing));

            return new PictSnapshot(
                _code, _phase, _version,
                EmceeJoined: _emceeToken is not null, EmceeName: null,
                Players: players, Teams: teams,
                ActiveTeam: inRound ? _active : -1,
                Category: inRound ? _category : null,
                AllPlay: inRound && _allPlay,
                Drawers: drawers,
                RoundId: _roundId,
                MsLeft: LeftMs(now), TotalMs: _drawMs,
                Running: _phase == PictPhase.Drawing && !_paused,
                Paused: _phase == PictPhase.Drawing && _paused,
                Outcome: _phase is PictPhase.Result or PictPhase.Roll or PictPhase.GameOver ? _outcome : null,
                WinnerTeam: _phase is PictPhase.Result or PictPhase.Roll or PictPhase.GameOver ? _winnerTeam : -1,
                RevealedWord: _phase is PictPhase.Result or PictPhase.Roll or PictPhase.GameOver ? _word : null,
                NextTeam: _phase is PictPhase.Result or PictPhase.Roll ? _nextTeam : -1,
                Roll: _phase == PictPhase.Roll ? _roll : null,
                RollFrom: _rollFrom, RollTo: _rollTo,
                DrawSeconds: _drawMs / 1000,
                MinTeamSize: MinTeamSize, MaxPlayers: MaxPlayers);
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
    // Internals
    // ---------------------------------------------------------------------------------------

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        bool raise;
        lock (_gate)
        {
            Settle();
            result = action();
            Settle();
            raise = result.Ok || _dirty;
            if (raise) _version++;
            _dirty = false;
            Reschedule();
        }
        if (raise) Changed?.Invoke();
        return result;
    }

    private bool IsEmcee(Guid token) => _emceeToken is not null && _emceeToken == token;

    private bool IsDrawer(Player player) => player.Team is >= 0 and <= 1 && ReferenceEquals(_drawer[player.Team], player);

    private Player DrawerOf(int team) => _order[team][_nextDrawer[team] % _order[team].Count];

    /// <summary>A new turn for <paramref name="team"/>: deal a card, and see which kind of word its square calls for.</summary>
    private void BeginTurn(int team)
    {
        _active = team;
        _roundId++;
        _outcome = null;
        _winnerTeam = -1;
        _nextTeam = -1;
        _roll = null;
        _paused = false;
        foreach (var c in _canvas) c.Clear();
        SetUpRound(team);
        _phase = PictPhase.Ready;
    }

    private void SetUpRound(int team)
    {
        // A card is one word of each kind. Nothing is used up by being dealt; only the word that gets drawn is.
        var words = new string[5];
        foreach (var c in PictCategories.All) words[(int)c] = _content.Pick(_rng, c);
        var diamond = new bool[5];
        var marked = Enumerable.Range(0, 4).OrderBy(_ => _rng.Next()).Take(_rng.Next(1, 3));   // one or two of the four ordinary kinds
        foreach (var i in marked) diamond[i] = true;
        _card = new Card(words, diamond);

        _category = PictionaryBoard.CategoryAt(_square[team]);
        _allPlay = _category == PictCategory.AllPlay || diamond[(int)_category];
        _word = words[(int)_category];

        _drawer[0] = _drawer[1] = null;
        _drawer[team] = DrawerOf(team);
        if (_allPlay) _drawer[1 - team] = DrawerOf(1 - team);
        _ready[0] = _ready[1] = false;
    }

    private void StartDrawing()
    {
        _content.MarkUsed(_category, _word);
        for (var t = 0; t < 2; t++)
            if (_drawer[t] is not null) _nextDrawer[t]++;   // so the next time this team draws, it's someone else
        _msLeft = _drawMs;
        _anchor = _now();
        _paused = false;
        _phase = PictPhase.Drawing;
    }

    /// <summary>Moves the running clock's elapsed time into <see cref="_msLeft"/>.</summary>
    private void Fold()
    {
        if (_phase != PictPhase.Drawing || _paused) return;
        var now = _now();
        _msLeft = (int)Math.Max(0, _msLeft - Math.Max(0, (now - _anchor).TotalMilliseconds));
        _anchor = now;
    }

    private int LeftMs(DateTime now)
    {
        if (_phase == PictPhase.Drawing)
            return _paused ? _msLeft : (int)Math.Max(0, _msLeft - Math.Max(0, (now - _anchor).TotalMilliseconds));
        return _phase == PictPhase.Ready ? _drawMs : 0;
    }

    /// <summary>The round is over. <paramref name="winner"/> is the team that got it, or -1 if nobody did.</summary>
    private void Resolve(int winner)
    {
        _winnerTeam = winner;
        if (winner < 0)
        {
            _outcome = PictOutcome.TimedOut;
            _nextTeam = 1 - _active;
            _phase = PictPhase.Result;
        }
        else if (_square[winner] == PictionaryBoard.Squares)
        {
            // Winning a drawing while standing on the finish square wins the game.
            _outcome = winner == _active ? PictOutcome.Won : PictOutcome.Stolen;
            _phase = PictPhase.GameOver;
        }
        else if (winner == _active)
        {
            _outcome = PictOutcome.Won;
            _nextTeam = _active;
            _roll = null;
            _phase = PictPhase.Roll;
        }
        else
        {
            _outcome = PictOutcome.Stolen;
            _nextTeam = winner;   // they take the turn, but don't move
            _phase = PictPhase.Result;
        }
        _dirty = true;
    }

    /// <summary>Applies anything that should already have happened: the clock running out.</summary>
    private void Settle()
    {
        if (_phase != PictPhase.Drawing || _paused) return;
        var now = _now();
        if ((now - _anchor).TotalMilliseconds < _msLeft) return;
        _msLeft = 0;
        Resolve(-1);
    }

    private void Reschedule()
    {
        _timer?.Dispose();
        _timer = null;
        if (_phase != PictPhase.Drawing || _paused) return;
        var delay = _anchor.AddMilliseconds(_msLeft) - _now() + TimeSpan.FromMilliseconds(50);
        if (delay < TimeSpan.FromMilliseconds(50)) delay = TimeSpan.FromMilliseconds(50);
        _timer = new Timer(_ => Tick(), null, delay, Timeout.InfiniteTimeSpan);
    }

    private static bool TryCleanText(string? text, int max, out string clean)
    {
        var chars = (text ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray();
        clean = string.Join(' ', new string(chars).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > max) clean = clean[..max].Trim();
        return clean.Length > 0;
    }
}

public sealed class PictionaryRoomManager(IPictionaryContent content)
{
    // No vowels, so a room code can never spell a word you'd rather not show on the big screen.
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";

    private readonly ConcurrentDictionary<string, PictionaryGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public PictionaryGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12)) _games.TryRemove(old, out _);

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new PictionaryGame(code, content);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public PictionaryGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
