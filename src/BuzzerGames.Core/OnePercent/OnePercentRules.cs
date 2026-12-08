namespace BuzzerGames.Core.OnePercent;

/// <summary>Every number The 1% Club plays by, in one place.</summary>
public static class OnePercentRules
{
    /// <summary>The ladder: how many people in a hundred should get each question.</summary>
    public static readonly int[] Ladder = [90, 80, 70, 60, 50, 45, 40, 35, 30, 25, 20, 15, 10, 5, 1];

    public static int FinalStep => Ladder.Length - 1;        // the 1% question
    public const int PassFromStep = 4;                       // the 50% question; never on the 1%
    public const int Seconds = 30;
    public const int Stake = 1000;                           // everyone starts with it; losing or passing puts it in the pot
    public const int BuyoutPerPlayer = 200;                  // the buyout pool is this times the starting players, shared by the finalists
    public const int NameMaxLength = 20;
    public const int QuestionMaxLength = 400;
    public const int AnswerMaxLength = 60;
    public const int WhyMaxLength = 300;
    public const int MaxChoices = 6;
    public const int MaxPictureBytes = 6 * 1024 * 1024;
    public const int MaxPackBytes = 60 * 1024 * 1024;
    public const int MaxPackListBytes = 2 * 1024 * 1024;
    public const int MaxPackQuestions = 1000;
}
