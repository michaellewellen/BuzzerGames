namespace BuzzerGames.Core.OnePercent;

public enum OpPhase
{
    Lobby,
    Ready,          // the TV shows which question is coming
    Reading,        // the question is up for the emcee to read out; the clock hasn't started
    Answering,      // the 30 seconds are running
    Review,         // the emcee checks the answers and can overrule
    Reveal,         // the answer, and who's out
    FinalChoice,    // finalists pick: the buyout, or the 1% question
    Over
}

/// <summary>In: still playing for the money. Out: knocked out (or joined late) and playing for pride. Bought: took the buyout.</summary>
public enum OpStanding { In, Out, Bought }

public enum OpChoice { Undecided, Play, Buyout }

public sealed record OpPlayerInfo(
    Guid Id, int Number, string Name, OpStanding Standing, bool Locked, bool Passing, bool PassUsed, OpChoice Choice,
    int RightCount, int Winnings, bool? LastRight, bool JustOut, bool DroppedLast);

/// <summary>Everything the screens may see. The answer is only here once it has been revealed.</summary>
public sealed record OpSnapshot(
    string Code, OpPhase Phase, bool HasEmcee, IReadOnlyList<OpPlayerInfo> Players,
    int Step, int Percent,
    string? Question, string? Picture, IReadOnlyList<string> Choices, IReadOnlyList<string?> ChoicePictures,
    double SecondsLeft, bool ClockRunning,
    int Pot, int BuyoutOffer,
    string? Answer, string? Why,
    bool PassAllowed, bool Wipeout, bool CanSkipToFinal)
{
    public bool IsFinal => Step == OnePercentRules.FinalStep;
    public int InCount => Players.Count(p => p.Standing == OpStanding.In);
}

/// <summary>For the emcee only.</summary>
public sealed record OpKey(
    string Question, string Answer, IReadOnlyList<string> Accept, string Why, string? Picture, bool SeenBefore,
    IReadOnlyList<string> Choices, IReadOnlyList<string?> ChoicePictures);

/// <summary>For the emcee only: what one player answered and how it is marked.</summary>
public sealed record OpReviewRow(Guid Id, string Name, string Typed, bool Right, OpStanding Standing, bool Passing, string Group);
