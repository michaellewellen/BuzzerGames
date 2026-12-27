namespace BuzzerGames.Core.Zinger;

public enum ZgPhase { Lobby, Writing, Voting, Result, Scores, GameOver }

/// <summary>One setup, with the two answers the computer players use.</summary>
public sealed record ZgPrompt(string Id, string Prompt, string BotA, string BotB);

public sealed record ZgPlayerInfo(Guid Id, string Name, bool IsBot, int Score, int RoundPoints, bool Done);

/// <summary>One answer in the matchup on screen. Author, voters and points stay empty until the result.</summary>
public sealed record ZgEntry(int Number, string Text, string? Author, IReadOnlyList<string> Voters, int Points, bool Zinger);

public sealed record ZgSnapshot(
    string Code, ZgPhase Phase, int Version, int Round, int Rounds, int Bots, int Matchup, int MatchupCount,
    string? Prompt, IReadOnlyList<ZgEntry> Entries, IReadOnlyList<ZgPlayerInfo> Players, int Waiting, IReadOnlyList<Guid> Winners)
{
    public ZgPlayerInfo? Player(Guid id) => Players.FirstOrDefault(p => p.Id == id);
}

/// <summary>One player's private view.</summary>
public sealed record ZgHand(Guid PlayerId, string Name, int Score, string? Prompt, string? MyAnswer, bool IsAuthor, int? MyVote);
