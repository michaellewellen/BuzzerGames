using BuzzerGames.Core.Catch21;

namespace BuzzerGames.Web;

public static class Catch21Services
{
    /// <summary>Catch 21's question changes live in <c>catch21/bank.json</c> in the same data folder (Volume) the other games use.</summary>
    public static IServiceCollection AddCatch21(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var folder = Environment.GetEnvironmentVariable("CATCH21_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(sp.GetRequiredService<IHostEnvironment>().ContentRootPath, "floor-data");
            return new Catch21Content(folder);
        });
        services.AddSingleton<ICatch21QuestionSource>(sp => sp.GetRequiredService<Catch21Content>());
        services.AddSingleton<Catch21RoomManager>();
        return services;
    }
}
