using BuzzerGames.Core.CardSharks;

namespace BuzzerGames.Web;

public static class CardSharksServices
{
    /// <summary>Registers Card Sharks. The survey bank lives in <c>cardsharks/bank.json</c> in the data folder (CARDSHARKS_DATA_DIR, else FLOOR_DATA_DIR) so questions written on the questions page survive a deploy.</summary>
    public static IServiceCollection AddCardSharks(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var folder = Environment.GetEnvironmentVariable("CARDSHARKS_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(env.ContentRootPath, "floor-data");
            return new FolderCardSharksContent(folder);
        });
        services.AddSingleton<ICardSharksContent>(sp => sp.GetRequiredService<FolderCardSharksContent>());
        services.AddSingleton<CardSharksRoomManager>();
        return services;
    }
}
