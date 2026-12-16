using BuzzerGames.Core.Yahtzee;

namespace BuzzerGames.Web;

public static class YahtzeeServices
{
    /// <summary>Registers Yahtzee. It keeps nothing on disk: just the running games.</summary>
    public static IServiceCollection AddYahtzee(this IServiceCollection services)
    {
        services.AddSingleton<YahtzeeRoomManager>();
        return services;
    }
}
