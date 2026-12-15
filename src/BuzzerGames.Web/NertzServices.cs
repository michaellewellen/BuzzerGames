using BuzzerGames.Core.Nertz;

namespace BuzzerGames.Web;

public static class NertzServices
{
    /// <summary>Registers Nertz. It needs no question bank or data folder: the only thing it keeps is the running games.</summary>
    public static IServiceCollection AddNertz(this IServiceCollection services)
    {
        services.AddSingleton<NertzRoomManager>();
        return services;
    }
}

public static class NertzUi
{
    /// <summary>
    /// One color for each deck: the twelve decks in the box (the printed backs in wwwroot/backs, numbered from 0), then four extras for a table of more
    /// than twelve. This is the color of a deck's frame on the face of its cards, and of its chip beside a name.
    /// </summary>
    public static readonly string[] Colors =
    [
        "#e8504b", "#5b8de0", "#f0b030", "#9a4fc0", "#6cbf3a", "#9a9a9a", "#b0a840", "#f28a30",
        "#ea6a9a", "#2fb59a", "#8d78e0", "#a68a64", "#f4f4f4", "#3a3d44", "#10a9c2", "#c21fa8"
    ];

    public static readonly string[] ColorNames =
    [
        "Red", "Blue", "Gold", "Purple", "Green", "Gray", "Olive", "Orange",
        "Pink", "Mint", "Lavender", "Tan", "White", "Charcoal", "Cyan", "Magenta"
    ];

    public static string Hex(int color) => Colors[((color % Colors.Length) + Colors.Length) % Colors.Length];

    public static string ColorName(int color) => ColorNames[((color % ColorNames.Length) + ColorNames.Length) % ColorNames.Length];

    /// <summary>"Deck 5 · Green".</summary>
    public static string DeckName(int deck) => $"Deck {((deck % Colors.Length) + Colors.Length) % Colors.Length + 1} · {ColorName(deck)}";

    /// <summary>The picture of a deck's back (the same for every card in it): <c>wwwroot/backs/0.png</c> to <c>15.png</c>.</summary>
    public static string BackImage(int deck) => $"/backs/{((deck % Colors.Length) + Colors.Length) % Colors.Length}.png";

    /// <summary>
    /// Where a card's picture lives: <c>wwwroot/cards/KD.png</c>, <c>10H.png</c>, <c>AS.png</c>... To use a different deck, replace those 52 files
    /// (keep the names) and nothing else needs to change.
    /// </summary>
    public static string Image(NertzCard card, int face = 0) => face == 1 ? $"/cards4/{card.Code}.png" : $"/cards/{card.Code}.png";

    /// <summary>The choices the lobby offers for how the table looks. Order matters: the number is what the game stores.</summary>
    public static readonly string[] TableNames = ["Green felt", "Navy", "Charcoal", "Burgundy", "Teal"];

    public static readonly string[] FaceNames = ["Classic", "Four-color"];

    /// <summary>CSS classes that carry a look onto a screen.</summary>
    public static string LookClass(NertzLook look) => $"nz-t-{look.Table}";

    public static string SuitGlyph(NertzSuit suit) => suit switch
    {
        NertzSuit.Spades => "♠",
        NertzSuit.Hearts => "♥",
        NertzSuit.Diamonds => "♦",
        _ => "♣"
    };

    public static bool IsRed(NertzSuit suit) => suit is NertzSuit.Hearts or NertzSuit.Diamonds;

    public static string RankText(int rank) => rank switch { 1 => "A", 11 => "J", 12 => "Q", 13 => "K", _ => rank.ToString() };

    /// <summary>"+12", "-26", or "0".</summary>
    public static string Signed(int n) => n > 0 ? $"+{n}" : n.ToString();

    public static int Seconds(int ms) => (ms + 999) / 1000;
}
