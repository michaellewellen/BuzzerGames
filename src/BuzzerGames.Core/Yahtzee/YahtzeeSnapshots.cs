namespace BuzzerGames.Core.Yahtzee;

public enum YzPhase { Lobby, Playing, GameOver }

/// <summary>One player and their score card. Public: a score card is on show for everybody.</summary>
public sealed record YzPlayerInfo(
    Guid Id, string Name, IReadOnlyList<int?> Card, int YahtzeeBonuses,
    int Upper, int Bonus, int Lower, int Total, bool IsCurrent);

public sealed record YzSnapshot(
    string Code,
    YzPhase Phase,
    int Version,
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
    public const int Rounds = 13;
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
    IReadOnlyList<YzCategory> Legal,
    IReadOnlyList<int> Potential);
