namespace BuzzerGames.Core.AmericaSays;

public enum AmsPhase
{
    Lobby,
    Ready,          // a puzzle is waiting; the emcee has it, the TV doesn't
    Peek,           // the puzzle is on the TV while the emcee reads it; the clock hasn't started
    Playing,        // the clock is on (or paused)
    Steal,          // time ran out: the other team picks off what's left
    TurnOver,       // the emcee shows what was missed, then moves on
    TieReady,
    TieBuzz,
    TieAnswer,
    BonusReady,
    BonusPeek,      // a bonus puzzle is on the TV for a look, clock stopped
    BonusPlay,
    BonusSolved,    // that puzzle is done and the clock is stopped; cheer, then bring up the next one
    BonusOver
}

/// <summary>One word of a hidden answer: its first letter and roughly how long it is.</summary>
public sealed record AmsWordHint(char Initial, int Length);

/// <summary>One slot on the board. <see cref="Text"/> is the full answer: only the emcee screen may show it while <see cref="Revealed"/> is false.</summary>
public sealed record AmsSlot(int Index, bool Revealed, int Team, string Text, IReadOnlyList<AmsWordHint> Hint);

public sealed record AmsBonusInfo(int Puzzle, int Found, int Needed, bool PassUsed, bool CanPass, bool Won, bool CanShowNext);

public sealed record AmsSnapshot(
    string Code, AmsPhase Phase, bool HasEmcee,
    IReadOnlyList<string> Teams, IReadOnlyList<int> Scores,
    int Round, int Team,            // Team is the one whose puzzle it is (or who plays the bonus)
    int Player,                     // 1 to 4: whose turn to answer
    int Seconds,                    // the length chosen for a main-game turn
    double SecondsLeft, bool ClockRunning, int Penalties,
    string Question, IReadOnlyList<AmsSlot> Slots,
    bool CanBeatBuzzer, int TieBuzzer, int Winner,
    AmsBonusInfo? Bonus, string? Message, bool CanUndo);
