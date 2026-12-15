namespace BuzzerGames.Core.Nertz;

public enum NertzSuit { Spades, Hearts, Diamonds, Clubs }

/// <summary>
/// One card. Everybody plays from their own 52-card deck, so a card remembers whose deck it came from: <see cref="Owner"/> is that
/// player's color number. (That's how the middle can show who played what, and who gets the point.)
/// </summary>
public readonly record struct NertzCard(int Owner, NertzSuit Suit, int Rank)
{
    /// <summary>Unique across the whole table.</summary>
    public int Id => Owner * 52 + (int)Suit * 13 + (Rank - 1);

    public bool IsRed => Suit is NertzSuit.Hearts or NertzSuit.Diamonds;

    public string RankText => Rank switch { 1 => "A", 11 => "J", 12 => "Q", 13 => "K", _ => Rank.ToString() };

    public string SuitLetter => Suit switch { NertzSuit.Spades => "S", NertzSuit.Hearts => "H", NertzSuit.Diamonds => "D", _ => "C" };

    /// <summary>"KD", "10H", "AS": also the name of the card's picture file, so a different deck is a folder of files with these names.</summary>
    public string Code => RankText + SuitLetter;

    public override string ToString() => $"{Code}#{Owner}";
}

public enum NertzPhase
{
    Lobby,      // players join
    Countdown,  // the cards are dealt, everyone looks at their layout, and nobody may move until GO
    Playing,    // everybody plays at once
    RoundOver,  // somebody went out (or the table is stuck); the scores are on the screen
    GameOver    // somebody reached the target score
}

public enum NertzZone { Nertz, Waste, Work }

/// <summary>
/// Where a card is being taken from. <see cref="CardId"/> is the card the phone believes is there, so that a tap that arrives after the
/// layout has changed (a double tap, say) is refused instead of moving the wrong card.
/// </summary>
public readonly record struct NertzSource(NertzZone Zone, int Pile, int Index, int CardId)
{
    public static NertzSource NertzTop(NertzCard card) => new(NertzZone.Nertz, 0, 0, card.Id);
    public static NertzSource WasteTop(NertzCard card) => new(NertzZone.Waste, 0, 0, card.Id);
    public static NertzSource Work(int pile, int index, NertzCard card) => new(NertzZone.Work, pile, index, card.Id);
}

public sealed record NertzPlayerInfo(Guid Id, string Name, int Color, int NertzLeft, int Played, int Score, bool Stuck, bool Ready = false);

/// <summary>One pile in the middle: built from an ace up to the king, by anyone, in one suit.</summary>
public sealed record NertzPileInfo(int Id, NertzSuit Suit, int Top, int TopOwner, int Count, bool Complete);

/// <summary>How the table looks, chosen in the lobby for everybody: the background, and the card fronts. Each is an index into the lists in the web layer.</summary>
public sealed record NertzLook(int Table = 0, int Face = 0)
{
    public const int Tables = 5;
    public const int Faces = 2;
}

public sealed record NertzRoundLine(Guid PlayerId, int Played, int NertzLeft, int Points, int Total);

/// <summary>One finished round, kept for the score sheet: who called Nertz (null if the table was stuck), every player's line, and who scored the most that round (more than one if level).</summary>
public sealed record NertzRoundRecord(int Round, Guid? Caller, IReadOnlyList<NertzRoundLine> Lines, IReadOnlyList<Guid> Winners);

public sealed record NertzSnapshot(
    string Code,
    NertzPhase Phase,
    int Version,
    int Round,
    int TargetScore,
    IReadOnlyList<NertzPlayerInfo> Players,
    IReadOnlyList<NertzPileInfo> Piles,
    int GoInMs,
    Guid? Caller,
    IReadOnlyList<NertzRoundLine> Result,
    IReadOnlyList<Guid> Winners,
    bool TieAtTheTop,
    int StuckVotes,
    int StuckNeeded,
    NertzLook? Look = null,
    IReadOnlyList<NertzRoundRecord>? Rounds = null)
{
    /// <summary>Every finished round so far, oldest first (empty before the first round ends).</summary>
    public IReadOnlyList<NertzRoundRecord> History => Rounds ?? [];

    /// <summary>The player or players on top of the running total (nobody before the first round ends).</summary>
    public IReadOnlyList<Guid> Leaders
    {
        get
        {
            if (History.Count == 0 || Players.Count == 0) return [];
            var top = Players.Max(p => p.Score);
            return Players.Where(p => p.Score == top).Select(p => p.Id).ToList();
        }
    }

    /// <summary>The table's look (the plain one if none was picked).</summary>
    public NertzLook Style => Look ?? new NertzLook();

    public NertzPlayerInfo? Player(Guid? id) => id is null ? null : Players.FirstOrDefault(p => p.Id == id);
}

/// <summary>What one player's phone shows: their own layout, and only the top card of the pile they're trying to empty.</summary>
public sealed record NertzHand(
    NertzPhase Phase,
    int Round,
    int Color,
    string Name,
    NertzCard? NertzTop,
    int NertzCount,
    IReadOnlyList<IReadOnlyList<NertzCard>> Work,
    NertzCard? WasteTop,
    int WasteCount,
    int StockCount,
    int Played,
    int Score,
    bool Stuck,
    int GoInMs);
