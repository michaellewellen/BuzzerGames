namespace BuzzerGames.Core.GreenTeam;

public enum GtPhase { Lobby, Answering, Revealed, GameOver }
public enum GtTeam { Orange, Green }

/// <summary>The three kinds of card: pick one of several, pick one of two, or fill in the blank with a single word.</summary>
public enum GtKind { MultipleChoice, ThisOrThat, FillIn }

/// <summary>One question card. Options are empty for fill-in-the-blank.</summary>
public sealed record GtQuestion(string Id, GtKind Kind, string Prompt, IReadOnlyList<string> Options);

/// <summary>One answer on the reveal: how many people gave it, who, and whether it won (a tie makes several winners).</summary>
public sealed record GtTally(string Answer, int Count, bool Winning, IReadOnlyList<string> Names);

/// <summary>What the reveal did to one player.</summary>
public sealed record GtOutcome(Guid Id, string Name, string? Answer, bool WithMajority, GtTeam Before, GtTeam After, int Points);

/// <summary>The reveal of one card. <c>Tie</c>: two or more answers tied, so the Green Team won the round.</summary>
public sealed record GtReveal(IReadOnlyList<GtTally> Tally, bool Tie, IReadOnlyList<GtOutcome> Outcomes);

public sealed record GtPlayerInfo(Guid Id, string Name, GtTeam Team, int Score, bool Answered);

/// <summary>What everyone on every screen may see. Answers stay out of it until the reveal.</summary>
public sealed record GtSnapshot(
    string Code, GtPhase Phase, int Version, int CardNumber, int CardCount, GtQuestion? Card,
    IReadOnlyList<GtPlayerInfo> Players, GtReveal? Reveal, IReadOnlyList<Guid> Winners)
{
    public int AnsweredCount => Players.Count(p => p.Answered);
    public bool EveryoneAnswered => Players.Count > 0 && Players.All(p => p.Answered);
    public GtPlayerInfo? Player(Guid id) => Players.FirstOrDefault(p => p.Id == id);
}

/// <summary>One player's private view: their own answer, and what they may do right now.</summary>
public sealed record GtHand(
    GtPhase Phase, Guid PlayerId, string Name, GtTeam Team, int Score, bool Answered, int? MyChoice, string? MyWord,
    bool CanReveal, bool CanRevealEarly, GtOutcome? Outcome);
