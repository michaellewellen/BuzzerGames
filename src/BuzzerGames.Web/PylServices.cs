using BuzzerGames.Core.PressYourLuck;

namespace BuzzerGames.Web;

public static class PylServices
{
    /// <summary>
    /// Registers Press Your Luck. Its questions, and the list of which ones have been asked, live in <c>pyl/bank.json</c> inside the same data folder
    /// The Floor and Match Game use, so on Railway they sit on the same Volume. Set PYL_DATA_DIR only to put them elsewhere.
    /// </summary>
    public static IServiceCollection AddPressYourLuck(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var folder = Environment.GetEnvironmentVariable("PYL_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(env.ContentRootPath, "floor-data");
            return new FolderPylContent(folder);
        });
        services.AddSingleton<IPylQuestionSource>(sp => sp.GetRequiredService<FolderPylContent>());
        services.AddSingleton<PylRoomManager>();
        return services;
    }
}
