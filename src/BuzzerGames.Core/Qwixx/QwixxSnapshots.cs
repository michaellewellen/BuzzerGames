namespace BuzzerGames.Core.Qwixx;

/// <summary>Lobby, waiting for the roller to throw, everyone choosing on the white dice, the roller choosing on a coloured die, and the end.</summary>
public enum QxPhase { Lobby, Roll, White, Color, GameOver }

/// <summary>One cross: a row (0 red, 1 yellow, 2 green, 3 blue) and the number printed on the square.</summary>
public readonly record struct QxMark(int Row, int Number);

/// <summary>The rules of a score sheet that don't depend on a game in progress.</summary>
public static class QwixxRules
{
    public const int Rows = 4;
    public const int Squares = 11;
    public const int NeededToLock = 5;
    public const int PenaltyPoints = 5;
    public const int MaxPenalties = 4;
    public static readonly string[] RowNames = ["Red", "Yellow", "Green", "Blue"];

    /// <summary>Red and yellow run 2 to 12; green and blue run 12 down to 2.</summary>
    public static int NumberAt(int row, int position) => row < 2 ? position + 2 : 12 - position;
    public static int PositionOf(int row, int number) => row < 2 ? number - 2 : 12 - number;

    /// <summary>1, 3, 6, 10 ... 78 for one to twelve crosses (the lock counts as a cross).</summary>
    public static int Points(int crosses) => crosses * (crosses + 1) / 2;
}

/// <summary>One player's sheet, on show for everybody. <c>Crossed[row][position]</c> runs left to right.</summary>
public sealed record QxPlayerInfo(Guid Id, string Name, bool IsBot, IReadOnlyList<IReadOnlyList<bool>> Crossed, IReadOnlyList<bool> LockMark,
    IReadOnlyList<int> RowScores, int Penalties, int Total, bool IsRoller, bool Deciding);

public sealed record QxSnapshot(
    string Code,
    QxPhase Phase,
    int Version,
    IReadOnlyList<QxPlayerInfo> Players,
    Guid? Roller,
    IReadOnlyList<int> Dice,          // white, white, red, yellow, green, blue; 0 = not rolled or taken away
    IReadOnlyList<bool> Closed,
    int RollSeq,
    int Humans,
    int Bots,
    int MaxBots,
    string? News,
    IReadOnlyList<Guid> Winners)
{
    public QxPlayerInfo? Player(Guid id) => Players.FirstOrDefault(p => p.Id == id);
    public int WhiteSum => Dice[0] + Dice[1];
}

/// <summary>What one player may do right now. <c>Legal</c> is the list of squares the phone lights up.</summary>
public sealed record QxHand(Guid PlayerId, string Name, bool IsRoller, bool CanRoll, bool Deciding, IReadOnlyList<QxMark> Legal, bool SkipCostsPenalty);
