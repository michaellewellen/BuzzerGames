namespace BuzzerGames.Core.Telestrations;

public enum TelePhase
{
    Lobby,
    Rolling,  // cards are dealt; somebody rolls the die
    Playing,  // the sketch books are going round
    Reveal,   // one book at a time on the TV
    Done
}

public enum TeleTaskKind { Choose, Draw, Guess }

public sealed record TeleStroke(int Id, string Color, double Width, float[] Xy);

/// <summary>One page of a sketch book after the secret word: a drawing or a guess, and who made it.</summary>
public sealed record TelePage(string Author, IReadOnlyList<TeleStroke>? Drawing, string? Guess);

/// <summary>
/// What one player has to do now. <paramref name="Ticket"/> names this exact job, so a late tap can't land on the next one.
/// </summary>
public sealed record TeleTask(
    int Ticket,
    TeleTaskKind Kind,
    string Owner,                        // whose book it is
    string? Prompt,                      // Draw: the words to draw
    IReadOnlyList<TeleStroke>? Picture,  // Guess: the drawing to guess
    IReadOnlyList<string>? Choices,      // Choose: the five words on the card
    string? PassTo);

public sealed record TelePlayerInfo(Guid Id, string Name, int Waiting, int Done, bool Away);

/// <summary>The book being shown. <paramref name="Shown"/> is 0 for its cover, 1 for the secret word, then one more for each page.</summary>
public sealed record TeleReveal(int Book, int Books, Guid OwnerId, string Owner, int Shown, int Last, string? Word, TelePage? Page);

public sealed record TeleSnapshot(
    string Code,
    TelePhase Phase,
    int Version,
    IReadOnlyList<TelePlayerInfo> Players,
    int Roll,
    int PagesPerBook,
    int BooksDone,
    TeleReveal? Reveal)
{
    public TelePlayerInfo? Player(Guid id) => Players.FirstOrDefault(p => p.Id == id);
}
