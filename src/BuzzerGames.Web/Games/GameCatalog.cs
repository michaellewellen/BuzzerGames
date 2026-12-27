namespace BuzzerGames.Web.Games;

/// <summary>The pages games are sorted onto.</summary>
public static class GameCategory
{
    public const string GameShows = "Game Shows";
    public const string BoardGames = "Board Games";
    public const string CardGames = "Card Games";
    public const string MikeBox = "Mike Box";
}

/// <summary>One tile on a "pick a game" page.</summary>
/// <param name="Logo">File under wwwroot/images/games shown on the tile.</param>
/// <param name="Fit">"cover" fills the tile (full-frame pictures); "contain" floats a logo on <paramref name="Backdrop"/>.</param>
public sealed record GameInfo(string Name, string Url, string Blurb, bool IsPlayable, string? Logo = null, string Fit = "cover", string Backdrop = "#000", string Category = GameCategory.GameShows);

/// <summary>
/// Every game the site knows about. Adding the next game show is two steps:
/// build its pages under /yourgame, then flip IsPlayable to true on its line here.
/// </summary>
public static class GameCatalog
{
    public static readonly IReadOnlyList<GameInfo> All =
    [
        new("Jeopardy", "/jeopardy", "Three players, one emcee, and a board full of clues.", IsPlayable: true, Logo: "jeopardy.jpg"),
        new("Press Your Luck", "/press-your-luck", "Earn spins, then press your luck on the Big Board. No Whammies!", IsPlayable: true, Logo: "press-your-luck.jpg", Fit: "contain", Backdrop: "#111"),
        new("Password Plus", "/password-plus", "One-word clues, two teams, five secret words, one big word.", IsPlayable: true, Logo: "password-plus.jpg", Fit: "contain", Backdrop: "#111"),
        new("Match Game", "/match-game", "Fill in the blank like a celebrity panel. Match them, then go for the Super Match.", IsPlayable: true, Logo: "match-game.jpg"),
        new("Card Sharks", "/card-sharks", "Higher or lower: a survey duel for control, then race across your row of cards.", IsPlayable: true, Logo: "card-sharks.png", Fit: "contain", Backdrop: "radial-gradient(circle at 50% 40%, #2a6f4b, #0d2a1c)"),
        new("The Floor", "/the-floor", "Win the floor one picture duel at a time: name it before your clock runs out and take their territory.", IsPlayable: true, Logo: "the-floor.jpg"),
        new("Wheel of Fortune", "/wheel-of-fortune", "Spin, solve, and buy a vowel. Three players spin from their phones; the emcee runs the board.", IsPlayable: true, Logo: "wheel-of-fortune.png", Fit: "contain", Backdrop: "radial-gradient(circle at 50% 40%, #2b3fd0, #070b3c)"),
        new("Family Feud", "/family-feud", "Two families, one survey board: name the top answers, dodge the strikes, and race to 300 before Fast Money.", IsPlayable: true, Logo: "family-feud.jpg"),
        new("$100,000 Pyramid", "/pyramid", "Two teams, six topics, seven words in thirty seconds. Win the game and take the bonus pyramid.", IsPlayable: true, Logo: "pyramid.jpg"),
        new("America Says", "/america-says", "Seven answers, first letters only. Beat the clock, steal what they miss, then play for $15,000.", IsPlayable: true, Logo: "america-says.png", Fit: "contain", Backdrop: "radial-gradient(circle at 50% 55%, #b455f5, #2b1a8c 75%)"),
        new("The 1% Club", "/one-percent", "Everyone plays. Fifteen brain teasers, from ones 90% get to one that only 1% do.", IsPlayable: true, Logo: "one-percent.jpg"),
        new("Catch 21", "/catch-21", "Answer to win cards, then freeze, keep or give them away. Closest to 21 wins, then play three hands for $25,000.", IsPlayable: true, Logo: "catch-21.png", Fit: "contain", Backdrop: "radial-gradient(circle at 50% 50%, #7b2ff7, #170a52 75%)"),
        new("Pictionary", "/pictionary", "Two teams race round the board. Draw on your phone, your team guesses, and the other team judges. Roll to move.", IsPlayable: true, Logo: "pictionary.jpg", Fit: "contain", Backdrop: "#f2c418", Category: GameCategory.BoardGames),
        new("Qwixx", "/qwixx", "Roll six dice, cross off your rows from left to right, and lock a colour. Up to eight, with computer players if you like.", IsPlayable: true, Logo: "qwixx.png", Fit: "contain", Backdrop: "#ee7b1c", Category: GameCategory.BoardGames),
        new("Taboo", "/taboo", "Get your team to say the word, without saying any of the five words under it.", IsPlayable: true, Logo: "taboo.png", Fit: "contain", Backdrop: "#2b1250", Category: GameCategory.BoardGames),
        new("Telestrations", "/telestrations", "The telephone game, sketched: draw it, pass it, guess it, and laugh at what comes out the other end.", IsPlayable: true, Logo: "telestrations.png", Fit: "contain", Backdrop: "#f4d03f", Category: GameCategory.BoardGames),
        new("Hearts", "/hearts", "Pass three cards, dodge the hearts and the Queen of Spades, or shoot the moon. Four seats; computer players fill the empty ones.", IsPlayable: true, Logo: "hearts.png", Fit: "contain", Backdrop: "#0d4a31", Category: GameCategory.CardGames),
        new("Nertz", "/nertz", "Everybody plays solitaire at once onto shared piles in the middle. Race to empty your Nertz pile. No emcee.", IsPlayable: true, Logo: "nertz.png", Category: GameCategory.CardGames),
        new("Wizard", "/wizard", "Bid how many tricks you will take, then take exactly that many. Three to six seats; computer players fill the empty ones. Play it on your phones.", IsPlayable: true, Logo: "wizard.png", Category: GameCategory.CardGames),
        new("Yahtzee", "/yahtzee", "Shake the cup on your phone, stop to throw, and the dice tumble onto the TV. Five dice, thirteen boxes, three throws a turn.", IsPlayable: true, Logo: "yahtzee.png", Category: GameCategory.BoardGames),
        new("Green Team Wins", "/greenteam", "Be in the majority to join the Green Team, and the Green Team always wins. Answer what MOST people will answer: multiple choice, this-or-that and one-word fill-ins. Three or more players.", IsPlayable: true, Logo: "greenteam-wins.png", Category: GameCategory.BoardGames),
        new("Zinger", "/zinger", "Two players, one setup, and everyone else votes for the funnier answer. Four or more players, with computer players if you like.", IsPlayable: true, Category: GameCategory.MikeBox),
    ];

    public static IEnumerable<GameInfo> In(string category) => All.Where(g => g.Category == category);
}
