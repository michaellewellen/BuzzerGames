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
    /// One color for each of the 16 decks. The first twelve are the colors of the twelve decks in the box, in the order of the stripe on the lid;
    /// the last four are extras for a crowded table.
    /// </summary>
    public static readonly string[] Colors =
    [
        "#1c1ca8", "#1f78e0", "#18c8de", "#0b7a55", "#46dd7f", "#ffd60a", "#ff8a00", "#d11a3a",
        "#ff5a1f", "#ff9ecf", "#e61fd4", "#7a3ae0", "#f2f2f2", "#8b5a2b", "#9aa0a6", "#b6e000"
    ];

    public static readonly string[] ColorNames =
    [
        "Navy", "Blue", "Cyan", "Forest", "Green", "Yellow", "Orange", "Crimson",
        "Flame", "Pink", "Magenta", "Purple", "White", "Brown", "Gray", "Lime"
    ];

    public static string Hex(int color) => Colors[((color % Colors.Length) + Colors.Length) % Colors.Length];

    public static string ColorName(int color) => ColorNames[((color % ColorNames.Length) + ColorNames.Length) % ColorNames.Length];

    /// <summary>
    /// Where a card's picture lives: <c>wwwroot/cards/KD.png</c>, <c>10H.png</c>, <c>AS.png</c>... To use a different deck, replace those 52 files
    /// (keep the names) and nothing else needs to change.
    /// </summary>
    public static string Image(NertzCard card, int face = 0) => face == 1 ? $"/cards4/{card.Code}.png" : $"/cards/{card.Code}.png";

    /// <summary>The choices the lobby offers for how the table looks. Order matters: the number is what the game stores.</summary>
    public static readonly string[] TableNames = ["Green felt", "Navy", "Charcoal", "Burgundy", "Teal"];

    public static readonly string[] BackNames = ["Lattice", "Stripes", "Dots", "Rings"];

    /// <summary>The back colors on offer. The first leaves each player's own deck color; the others put one color on every back.</summary>
    public static readonly string[] BackColorNames = ["Deck color", "Green", "Navy", "Charcoal", "Burgundy", "Teal"];

    private static readonly string[] BackColorHex = ["", "#3ddc84", "#5b7bff", "#b4b8c2", "#ff5c7a", "#2fd0e0"];

    /// <summary>The color a card back is drawn in: the table's choice, or the player's own deck color.</summary>
    public static string BackHex(NertzLook? look, int deckColor) =>
        look is { BackColor: > 0 and < NertzLook.BackColors } ? BackColorHex[look.BackColor] : Hex(deckColor);

    public static readonly string[] FaceNames = ["Classic", "Four-color"];

    /// <summary>CSS classes that carry a look onto a screen.</summary>
    public static string LookClass(NertzLook look) => $"nz-t-{look.Table} nz-b-{look.Back}";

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
