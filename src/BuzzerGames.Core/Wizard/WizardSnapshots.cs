namespace BuzzerGames.Core.Wizard;

public enum WizPhase { Lobby, ChoosingTrump, Bidding, Playing, RoundOver, GameOver }

/// <summary>How well the computer players play. Random gives each bot its own level when the game starts.</summary>
public enum WizBotSetting { Easy = 0, Medium = 1, Hard = 2, Random = 3 }

/// <summary>One seat at the table, in clockwise order. Public: everything here is known to everybody at a real table too.</summary>
public sealed record WizSeatInfo(
    Guid Id, string Name, bool IsBot, string? Level, int Score, int? Bid, int Won, int CardsLeft,
    int VoidMask, bool IsDealer, bool IsActor);

public sealed record WizPlay(Guid SeatId, int Card);

public sealed record WizRoundLine(Guid SeatId, int Bid, int Took, int Points, int Total);

/// <summary>One finished round for the score sheet: its number, the cards each player held, who dealt, the trump suit (-1 for none), and every player's line.</summary>
public sealed record WizRoundRecord(int Round, int Cards, Guid Dealer, int Trump, IReadOnlyList<WizRoundLine> Lines);

public sealed record WizSnapshot(
    string Code,
    WizPhase Phase,
    int Version,
    int Round,
    int Rounds,
    int TableSize,
    WizBotSetting BotSetting,
    IReadOnlyList<WizSeatInfo> Seats,
    int? TrumpCard,
    int? TrumpSuit,
    int? Led,
    IReadOnlyList<WizPlay> Trick,
    Guid? TrickWinner,
    Guid? Actor,
    IReadOnlyList<WizRoundRecord> History,
    IReadOnlyList<Guid> Winners)
{
    public WizSeatInfo? Seat(Guid id) => Seats.FirstOrDefault(s => s.Id == id);

    public int Humans => Seats.Count(s => !s.IsBot);

    /// <summary>How many cards each player holds this round.</summary>
    public int Cards => Round;

    /// <summary>The seat or seats with the highest total score so far (nobody before a round has been scored).</summary>
    public IReadOnlyList<Guid> Leaders
    {
        get
        {
            if (History.Count == 0 || Seats.Count == 0) return [];
            var top = Seats.Max(s => s.Score);
            return Seats.Where(s => s.Score == top).Select(s => s.Id).ToList();
        }
    }
}

/// <summary>One player's own view: the cards in their hand, which of them they may play, and what they are being waited for to do.</summary>
public sealed record WizHand(
    WizPhase Phase,
    Guid PlayerId,
    string Name,
    int SeatIndex,
    IReadOnlyList<int> Cards,
    IReadOnlyList<int> Legal,
    bool ToBid,
    bool ToPlay,
    bool ToChooseTrump,
    int MaxBid);
