using BuzzerGames.Core.Telestrations;

namespace BuzzerGames.Web;

public static class TeleServices
{
    /// <summary>
    /// Registers Telestrations. Its words live in <c>telestrations/</c> in the same data folder the other games use (the Volume on
    /// Railway). The sketch books themselves are only ever in memory.
    /// </summary>
    public static IServiceCollection AddTelestrations(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(env.ContentRootPath, "floor-data");
            return new FolderTeleContent(folder);
        });
        services.AddSingleton<ITeleContent>(sp => sp.GetRequiredService<FolderTeleContent>());
        services.AddSingleton<TeleRoomManager>();
        return services;
    }
}
