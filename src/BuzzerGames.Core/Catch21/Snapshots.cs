using BuzzerGames.Core.CardSharks;

namespace BuzzerGames.Core.Catch21;

public enum C21Phase
{
    Lobby,
    Question,      // the question is up; buzzers open when the emcee has finished reading
    Answering,     // someone buzzed and is choosing A, B or C
    NobodyGotIt,   // the answer is showing; the emcee moves on
    Decide,        // right answer: freeze, or turn over the next card
    CardShown,     // the card is face up: keep it or give it away
    Kept,          // they kept it: freeze now, or stay in
    LastPlayer,    // one player left who has to beat the frozen hand
    HandOver,      // someone won the hand
    PlayoffCard,   // high card playoff: keep the top card or take the next one
    PlayoffOver,
    BonusReady,    // bonus round: turn a card, or stop and take the money
    BonusCard,     // bonus round: place the card, or spend a chip to throw it away
    GameOver
}

public sealed record C21PlayerInfo(
    Guid Id,
    string Name,
    IReadOnlyList<Card> Cards,
    int Total,
    bool IsFrozen,
    bool IsBusted,
    bool IsSittingOut,     // not in this hand
    bool MissedQuestion,
    bool IsActing,         // buzzed in, or making the choice
    int HandsWon);

public sealed record C21Snapshot(
    string Code,
    C21Phase Phase,
    string? EmceeName,
    IReadOnlyList<C21PlayerInfo> Players,
    int Hand,                                 // 1, 2 or 3 (the final)
    bool IsPlayoff,
    string? Question,
    IReadOnlyList<string> Options,
    IReadOnlyList<int> CrossedOff,
    int CorrectIndex,                         // screens other than the emcee's only draw it once AnswerShown
    bool AnswerShown,
    bool BuzzersOpen,
    Guid? ActingId,
    Card? Shown,                              // the face-up card being decided on
    bool CanFreeze,
    IReadOnlyList<Guid> GiveTargets,
    string? Message,
    Guid? HandWinnerId,
    Guid? ChampionId,                         // the match winner, who plays the bonus
    IReadOnlyList<IReadOnlyList<Card>> BonusHands,
    int Chips,
    bool CanStop,
    int Winnings,                             // what stopping now pays, or what was won
    bool BonusBusted,
    bool CanStart,
    int QuestionsInBank,
    int FreshQuestions)
{
    public C21PlayerInfo? FindPlayer(Guid? id) => id is null ? null : Players.FirstOrDefault(p => p.Id == id);
    public C21PlayerInfo? Acting => FindPlayer(ActingId);
    public bool InBonus => ChampionId is not null;
}
