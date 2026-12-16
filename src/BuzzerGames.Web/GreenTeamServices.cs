using BuzzerGames.Core.GreenTeam;

namespace BuzzerGames.Web;

public static class GreenTeamServices
{
    /// <summary>Registers Green Team. It keeps nothing on disk: just the running games.</summary>
    public static IServiceCollection AddGreenTeam(this IServiceCollection services)
    {
        services.AddSingleton<GreenTeamRoomManager>();
        return services;
    }
}
