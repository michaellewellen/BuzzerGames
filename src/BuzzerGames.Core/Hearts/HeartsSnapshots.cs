namespace BuzzerGames.Core.Hearts;

/// <summary>Lobby, choosing three cards to pass, playing the thirteen tricks, a shooter choosing what the moon does, the scores of a finished hand, and the end.</summary>
public enum HsPhase { Lobby, Passing, Playing, MoonChoice, HandOver, GameOver }

/// <summary>How well the computer players play. Random gives each its own level when the game starts.</summary>
public enum HsBotSetting { Easy = 0, Medium = 1, Hard = 2, Random = 3 }

public enum HsLevel { Easy = 0, Medium = 1, Hard = 2 }

/// <summary>The four hands go left, right, across, then nobody passes (a "hold 'em"), and round again.</summary>
public static class HsPass
{
    public static readonly string[] Names = ["left", "right", "across", "none"];
    public static int Direction(int handIndex) => handIndex % 4;
    public static int Offset(int direction) => direction switch { 0 => 1, 1 => 3, 2 => 2, _ => 0 };
    public static string Text(int direction) => direction switch { 0 => "Pass three to the left", 1 => "Pass three to the right", 2 => "Pass three across", _ => "Hold 'em: no passing" };
}

/// <summary>Card helpers. Cards are 0 to 51 as in Wizard (suit 0 spades, 1 hearts, 2 diamonds, 3 clubs; two up to ace), so the same pictures are used.</summary>
public static class HsCard
{
    public const int Spades = 0, Hearts = 1, Diamonds = 2, Clubs = 3;
    public static readonly int TwoOfClubs = Wizard.WizCard.Number(Clubs, 2);
    public static readonly int QueenOfSpades = Wizard.WizCard.Number(Spades, 12);
    public static int Make(int suit, int rank) => suit * 13 + rank - 2;
    public static int Suit(int card) => card / 13;
    public static int Rank(int card) => card % 13 + 2;
    public static bool IsHeart(int card) => card / 13 == Hearts;
    public static bool IsQueenOfSpades(int card) => card == QueenOfSpades;
    /// <summary>A heart is 1 point, the queen of spades 13. The jack of diamonds is an ordinary card here.</summary>
    public static int Points(int card) => IsHeart(card) ? 1 : card == QueenOfSpades ? 13 : 0;
    public static bool IsPointCard(int card) => Points(card) > 0;
}

/// <summary>One seat at the table, in seating order (each seat plays after the one before it, clockwise; the next seat is to its left).</summary>
public sealed record HsSeatInfo(Guid Id, string Name, bool IsBot, string? Level, int Score, int HandPoints, int CardsLeft, bool IsActor, bool Ready);

public sealed record HsPlay(Guid SeatId, int Card);

/// <summary>One finished hand for the score sheet. <c>Taken</c> is the points each seat took; <c>Change</c> is what went onto the scores after the moon.</summary>
public sealed record HsHandRecord(int Hand, int Direction, IReadOnlyList<int> Taken, IReadOnlyList<int> Change, IReadOnlyList<int> Totals, Guid? Shooter, bool? MoonAddedToOthers);

public sealed record HsSnapshot(
    string Code,
    HsPhase Phase,
    int Version,
    int HandNo,
    int Direction,
    HsBotSetting BotSetting,
    IReadOnlyList<HsSeatInfo> Seats,
    IReadOnlyList<HsPlay> Trick,
    Guid? TrickWinner,
    int? Led,
    bool HeartsBroken,
    Guid? Actor,
    Guid? MoonShooter,
    IReadOnlyList<HsHandRecord> History,
    IReadOnlyList<Guid> Winners)
{
    public HsSeatInfo? Seat(Guid id) => Seats.FirstOrDefault(s => s.Id == id);
    public int Humans => Seats.Count(s => !s.IsBot);
    public IReadOnlyList<Guid> Leaders
    {
        get
        {
            if (History.Count == 0 || Seats.Count == 0) return [];
            var low = Seats.Min(s => s.Score);
            return Seats.Where(s => s.Score == low).Select(s => s.Id).ToList();
        }
    }
}

/// <summary>One player's own view: their cards, which they may play, and what they are being waited on to do.</summary>
public sealed record HsHand(
    HsPhase Phase,
    Guid PlayerId,
    string Name,
    int SeatIndex,
    IReadOnlyList<int> Cards,
    IReadOnlyList<int> Legal,
    IReadOnlyList<int> Received,
    bool ToPass,
    bool ToPlay,
    bool ToChooseMoon,
    string? PassToName);
