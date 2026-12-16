namespace BuzzerGames.Core.Yahtzee;

public enum YzPhase { Lobby, Playing, GameOver }

/// <summary>Single Yahtzee is one score card. Triple Yahtzee has three columns on each card (white 1x, blue 2x, red 3x) and you choose which to write in.</summary>
public enum YzMode { Single, Triple }

/// <summary>One column of a player's card, with the column's own subtotals. <c>Raw</c> is before the multiplier; <c>Scaled</c> is after.</summary>
public sealed record YzColumn(int Multiplier, IReadOnlyList<int?> Card, int YahtzeeBonuses, int Upper, int Bonus, int Lower)
{
    public int Raw => Upper + Bonus + Lower;
    public int Scaled => Raw * Multiplier;
}

/// <summary>One player and their score card. Public: a score card is on show for everybody.</summary>
public sealed record YzPlayerInfo(Guid Id, string Name, IReadOnlyList<YzColumn> Columns, int Total, bool IsCurrent)
{
    // the first column, which is the whole card in Single Yahtzee
    public IReadOnlyList<int?> Card => Columns[0].Card;
    public int YahtzeeBonuses => Columns[0].YahtzeeBonuses;
    public int Upper => Columns[0].Upper;
    public int Bonus => Columns[0].Bonus;
    public int Lower => Columns[0].Lower;
}

public sealed record YzSnapshot(
    string Code,
    YzPhase Phase,
    int Version,
    YzMode Mode,
    int Round,
    IReadOnlyList<YzPlayerInfo> Players,
    Guid? Current,
    int RollsUsed,
    IReadOnlyList<int> Dice,
    IReadOnlyList<bool> Held,
    IReadOnlyList<bool> Rolled,
    int RollSeq,
    int TurnSeq,
    IReadOnlyList<Guid> Winners)
{
    public int Rounds => YzRules.Columns(Mode) * YzRules.Categories;
    public int ColumnCount => YzRules.Columns(Mode);
    public YzPlayerInfo? Player(Guid id) => Players.FirstOrDefault(p => p.Id == id);
    public int Humans => Players.Count;
}

/// <summary>One player's own view of their turn: what they may do now and what each open box would score.</summary>
public sealed record YzHand(
    YzPhase Phase,
    Guid PlayerId,
    string Name,
    bool MyTurn,
    bool CanRoll,
    bool CanHold,
    bool CanScore,
    bool IsJoker,
    int RollsLeft,
    IReadOnlyList<IReadOnlyList<YzCategory>> LegalByColumn,
    IReadOnlyList<IReadOnlyList<int>> PotentialByColumn)
{
    /// <summary>The boxes of the first column (the whole card in Single Yahtzee).</summary>
    public IReadOnlyList<YzCategory> Legal => LegalByColumn[0];
    public IReadOnlyList<int> Potential => PotentialByColumn[0];
}
