using BuzzerGames.Core.AmericaSays;

namespace BuzzerGames.Web;

public static class AmericaSaysServices
{
    /// <summary>
    /// Registers America Says. Its puzzles live in <c>americasays/puzzles.json</c> in the same data folder the other games use, so on Railway
    /// they sit on the same Volume with no new setup. Set AMERICASAYS_DATA_DIR only to put them somewhere else.
    /// </summary>
    public static IServiceCollection AddAmericaSays(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var folder = Environment.GetEnvironmentVariable("AMERICASAYS_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(env.ContentRootPath, "floor-data");
            return new FolderAmericaSaysContent(folder);
        });
        services.AddSingleton<IAmericaSaysContent>(sp => sp.GetRequiredService<FolderAmericaSaysContent>());
        services.AddSingleton<AmericaSaysRoomManager>();
        return services;
    }
}
