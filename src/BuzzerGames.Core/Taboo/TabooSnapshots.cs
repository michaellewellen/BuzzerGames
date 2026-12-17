namespace BuzzerGames.Core.Taboo;

public enum TabooPhase
{
    Lobby,     // players join, pick a team, and choose the pink or blue cards
    Ready,     // a clue giver is up; the other team starts the clock
    Playing,   // the clock is running
    Buzzed,    // the clock is stopped while the other team rules on a buzz
    Recap,     // the turn is over and its cards are on show
    GameOver
}

public enum TabooResult { Correct, Violation, Passed, TimeUp }

/// <summary>A card from the turn that has been settled, and how.</summary>
public sealed record TabooPlayed(TabooCard Card, TabooResult Result, bool Free = false)
{
    public int Points => Result switch
    {
        TabooResult.Correct => 1,
        TabooResult.Violation => -1,
        TabooResult.Passed => Free ? 0 : -1,
        _ => 0
    };
}

public sealed record TabooPlayerInfo(Guid Id, string Name, int Team);

public sealed record TabooTeamInfo(int Index, string Name, int Score, IReadOnlyList<TabooPlayerInfo> Players);

/// <summary>What every screen may know. The card in play is deliberately not here: see <see cref="TabooGame.CardFor"/>.</summary>
public sealed record TabooSnapshot(
    string Code,
    TabooPhase Phase,
    int Version,
    IReadOnlyList<TabooPlayerInfo> Players,
    IReadOnlyList<TabooTeamInfo> Teams,
    TabooColor Color,
    int FreshCards,
    int ActiveTeam,
    Guid? ClueGiverId,
    Guid? BuzzerId,
    int CardNumber,
    int TurnScore,
    bool FreePassLeft,
    IReadOnlyList<TabooPlayed> Played,
    int Round,
    int Rounds,
    int MsLeft,
    int TurnSeconds,
    bool OutOfCards,
    int WinnerTeam,
    int Sounds,
    TabooResult? LastSound)
{
    public TabooPlayerInfo? Player(Guid? id) => id is null ? null : Players.FirstOrDefault(p => p.Id == id);
    public string TeamName(int team) => team >= 0 && team < Teams.Count ? Teams[team].Name : "";
}
