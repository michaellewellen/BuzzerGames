using BuzzerGames.Core.Taboo;

namespace BuzzerGames.Web;

public static class TabooServices
{
    /// <summary>
    /// Registers Taboo. Its cards live in <c>taboo/</c> in the same data folder the other games use, so on Railway they sit on the
    /// same Volume with no new setup. Set TABOO_DATA_DIR only to put them somewhere else.
    /// </summary>
    public static IServiceCollection AddTaboo(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var folder = Environment.GetEnvironmentVariable("TABOO_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(env.ContentRootPath, "floor-data");
            return new FolderTabooContent(folder);
        });
        services.AddSingleton<ITabooContent>(sp => sp.GetRequiredService<FolderTabooContent>());
        services.AddSingleton<TabooRoomManager>();
        return services;
    }
}
