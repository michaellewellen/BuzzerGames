using System.Globalization;
using BuzzerGames.Core.Wizard;

namespace BuzzerGames.Web;

public static class WizardServices
{
    /// <summary>Registers Wizard. It keeps nothing on disk: just the running games.</summary>
    public static IServiceCollection AddWizard(this IServiceCollection services)
    {
        services.AddSingleton<WizardRoomManager>();
        return services;
    }
}

public static class WizardUi
{
    /// <summary>
    /// Where a card's picture lives: <c>wwwroot/cards/KD.png</c>, <c>10H.png</c>, <c>AS.png</c>, and for the specials <c>WZ1.png</c> to <c>WZ4.png</c>
    /// (the Wizards) and <c>JT1.png</c> to <c>JT4.png</c> (the Jesters). To use different art, replace those files (keep the names) and nothing else changes.
    /// </summary>
    public static string Image(int card) => $"/cards/{WizCard.Code(card)}.png";

    /// <summary>The back of a card, <c>wwwroot/cards/WZBACK.png</c>.</summary>
    public const string Back = "/cards/WZBACK.png";

    public static string Glyph(int suit) => suit switch { 0 => "♠", 1 => "♥", 2 => "♦", 3 => "♣", _ => "" };

    public static bool Red(int suit) => suit is 1 or 2;

    public static string SuitName(int suit) => suit switch { 0 => "Spades", 1 => "Hearts", 2 => "Diamonds", 3 => "Clubs", _ => "No trump" };

    public static readonly string[] BotNames = ["Easy", "Medium", "Hard", "Random"];

    public static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Where something sits on the table, in percent from the top-left. Position 0 is the bottom (the player looking at the screen) and the
    /// positions then run clockwise: to their left, across the top, and down the right.
    /// </summary>
    public static (double Left, double Top) Place(int position, int seats, double radius)
    {
        var angle = 2 * Math.PI * position / seats;
        return (50 - radius * Math.Sin(angle), 50 + radius * Math.Cos(angle));
    }

    /// <summary>The corners of the table's polygon (a pentagon for five seats, a hexagon for six) in a 0 to 100 box; null where the table is a plain rounded shape.</summary>
    public static string? Polygon(int seats)
    {
        if (seats < 5) return null;
        var radius = 47.0;
        var pts = new List<string>();
        for (var k = 0; k < seats; k++)
        {
            var angle = 2 * Math.PI * (k + 0.5) / seats;
            pts.Add($"{F(50 - radius * Math.Sin(angle))},{F(50 + radius * Math.Cos(angle))}");
        }
        return string.Join(" ", pts);
    }

    public static string Signed(int n) => n > 0 ? $"+{n}" : n.ToString();
}
