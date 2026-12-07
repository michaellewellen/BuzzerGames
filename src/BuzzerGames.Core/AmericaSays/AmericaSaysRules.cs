namespace BuzzerGames.Core.AmericaSays;

/// <summary>Every number America Says plays by, in one place.</summary>
public static class AmericaSaysRules
{
    public const int Teams = 2;
    public const int Players = 4;                    // per team; only used to show whose turn it is
    public const int Rounds = 3;                     // each team gets one puzzle per round
    public const int Answers = 7;
    public const int PointsPerRound = 100;           // an answer is worth 100, 200, 300
    public const int ClearBonusPerRound = 1000;      // all seven in time: 1,000, 2,000, 3,000
    public const int DefaultSeconds = 30;
    public static readonly int[] SecondsChoices = [30, 45, 60];
    public const int PenaltySeconds = 5;             // answering out of turn
    public const int BonusSeconds = 60;
    public const int BonusPuzzles = 4;               // they ask for the top 1, 2, 3 and 4 answers
    public const int BonusPrize = 15000;
    public const int MinPuzzles = Rounds * Teams + 1 + BonusPuzzles;   // the rounds, a tiebreaker and the bonus
    public const int Levels = 3;
    public const int BonusLevel = 0;                 // how the bank marks a bonus puzzle
    public const int QuestionMaxLength = 140;
    public const int AnswerMaxLength = 30;
    public const int NameMaxLength = 20;
}
