using BuzzerGames.Core.Zinger;

namespace BuzzerGames.Web;

public static class ZingerServices
{
    /// <summary>Registers Zinger. Its setups live in <c>zinger/</c> in the shared data folder, so on Railway there is nothing new to set up.</summary>
    public static IServiceCollection AddZinger(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(sp.GetRequiredService<IHostEnvironment>().ContentRootPath, "floor-data");
            return new ZgContent(Path.Combine(folder, "zinger"));
        });
        services.AddSingleton<ZingerRoomManager>();
        return services;
    }
}
