using BuzzerGames.Core.OnePercent;

namespace BuzzerGames.Web;

public static class OnePercentServices
{
    /// <summary>
    /// Registers The 1% Club. Its questions and pictures live in <c>onepercent/</c> in the same data folder the other games use, so on
    /// Railway they sit on the same Volume with no new setup. Set ONEPERCENT_DATA_DIR only to put them somewhere else.
    /// </summary>
    public static IServiceCollection AddOnePercent(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var folder = Environment.GetEnvironmentVariable("ONEPERCENT_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(env.ContentRootPath, "floor-data");
            return new FolderOnePercentContent(folder);
        });
        services.AddSingleton<IOnePercentContent>(sp => sp.GetRequiredService<FolderOnePercentContent>());
        services.AddSingleton<OnePercentRoomManager>();
        return services;
    }

    public static void MapOnePercent(this WebApplication app)
    {
        // Pictures are found by an opaque key, so a picture's address can't give its answer away.
        app.MapGet("/one-percent/i/{key}", (string key, FolderOnePercentContent store, HttpContext http) =>
        {
            if (!store.TryGetPicture(key, out var path, out var type)) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.File(path, type);
        });
    }
}
