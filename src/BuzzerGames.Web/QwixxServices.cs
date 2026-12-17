using BuzzerGames.Core.Qwixx;

namespace BuzzerGames.Web;

public static class QwixxServices
{
    /// <summary>Registers Qwixx. It keeps nothing on disk: just the running games.</summary>
    public static IServiceCollection AddQwixx(this IServiceCollection services)
    {
        services.AddSingleton<QwixxRoomManager>();
        return services;
    }
}
