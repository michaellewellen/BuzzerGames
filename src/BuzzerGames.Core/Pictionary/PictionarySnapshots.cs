namespace BuzzerGames.Core.Pictionary;

public enum PictPhase
{
    Lobby,    // players join and pick a team
    Ready,    // a card is dealt; the drawer (both drawers, in an all play) tap when ready
    Drawing,  // the clock is running
    Result,   // the round ended without a move (time ran out, or the other team stole control)
    Roll,     // the team that guessed it rolls the die and moves
    GameOver  // a team won on the finish square
}

/// <summary>How a round ended.</summary>
public enum PictOutcome { TimedOut, Won, Stolen }

public sealed record PictPlayerInfo(Guid Id, string Name, int Team);

public sealed record PictTeamInfo(int Index, string Name, int Square, IReadOnlyList<PictPlayerInfo> Players, int NextDrawerIndex)
{
    public PictCategory Category => PictionaryBoard.CategoryAt(Square);
}

/// <summary>Who is drawing this round, and whether they've said they're ready.</summary>
public sealed record PictDrawerInfo(int Team, Guid PlayerId, bool Ready);

public sealed record PictSnapshot(
    string Code,
    PictPhase Phase,
    int Version,
    IReadOnlyList<PictPlayerInfo> Players,
    IReadOnlyList<PictTeamInfo> Teams,
    int ActiveTeam,
    PictCategory? Category,
    bool AllPlay,
    IReadOnlyList<PictDrawerInfo> Drawers,
    int RoundId,
    int MsLeft,
    int TotalMs,
    bool Running,
    bool Paused,
    PictOutcome? Outcome,
    int WinnerTeam,
    string? RevealedWord,
    int NextTeam,
    int? Roll,
    int RollFrom,
    int RollTo,
    int DrawSeconds,
    int MinTeamSize,
    int MaxPlayers,
    IReadOnlyList<bool>? CardDiamonds = null)
{
    public PictPlayerInfo? Player(Guid? id) => id is null ? null : Players.FirstOrDefault(p => p.Id == id);

    public bool IsDrawer(Guid playerId) => Drawers.Any(d => d.PlayerId == playerId);

    public string TeamName(int team) => team >= 0 && team < Teams.Count ? Teams[team].Name : "";
}

/// <summary>The whole card as a drawer or judge sees it: a word for each kind (in the order of <see cref="PictCategories.All"/>), which carry a diamond, and which is being drawn.</summary>
public sealed record PictCardView(IReadOnlyList<string> Words, IReadOnlyList<bool> Diamonds, PictCategory Active);

/// <summary>What a drawer or judge may see of the card: the kind and the word itself.</summary>
public sealed record PictWord(PictCategory Category, string Word, bool AllPlay);

/// <summary>One stroke of a drawing. Points are a flat list x0, y0, x1, y1, ... where each is a fraction (0 to 1) of the canvas.</summary>
public sealed record PictStroke(int Id, string Color, double Width, float[] Xy);

/// <summary>A team's whole drawing so far, for a screen that has just opened (or lost its place).</summary>
public sealed record PictCanvasSnapshot(int RoundId, IReadOnlyList<PictStroke> Strokes);

public enum PictDrawKind { Points, Undo, Clear }

/// <summary>A change to a team's drawing. For <see cref="PictDrawKind.Points"/>, <see cref="From"/> is how many floats of that stroke came before these.</summary>
public sealed record PictDraw(int Team, int RoundId, PictDrawKind Kind, int StrokeId, string? Color, double Width, int From, float[] Xy);
