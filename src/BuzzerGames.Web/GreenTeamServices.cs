using BuzzerGames.Core.GreenTeam;

namespace BuzzerGames.Web;

public static class GreenTeamServices
{
    /// <summary>
    /// Registers Green Team Wins. Added cards, removed cards and the list of cards already dealt live in <c>greenteam/</c> in the same data folder the other
    /// games use, so on Railway they sit on the same Volume with no new setup. Set GREENTEAM_DATA_DIR only to put them somewhere else.
    /// </summary>
    public static IServiceCollection AddGreenTeam(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var folder = Environment.GetEnvironmentVariable("GREENTEAM_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(env.ContentRootPath, "floor-data");
            return new GtContent(Path.Combine(folder, "greenteam"));
        });
        services.AddSingleton<GreenTeamRoomManager>();
        return services;
    }
}
