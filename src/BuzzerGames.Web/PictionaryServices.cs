using BuzzerGames.Core.Pictionary;

namespace BuzzerGames.Web;

public static class PictionaryServices
{
    /// <summary>
    /// Registers Pictionary. Its word bank lives in <c>pictionary/</c> in the same data folder the other games use, so on Railway it sits on the
    /// same Volume with no new setup. Set PICTIONARY_DATA_DIR only to put it somewhere else.
    /// </summary>
    public static IServiceCollection AddPictionary(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var env = sp.GetRequiredService<IHostEnvironment>();
            var folder = Environment.GetEnvironmentVariable("PICTIONARY_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Environment.GetEnvironmentVariable("FLOOR_DATA_DIR");
            if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(env.ContentRootPath, "floor-data");
            return new FolderPictionaryContent(folder);
        });
        services.AddSingleton<IPictionaryContent>(sp => sp.GetRequiredService<FolderPictionaryContent>());
        services.AddSingleton<PictionaryRoomManager>();
        return services;
    }
}

public static class PictUi
{
    /// <summary>The colors of the board's squares.</summary>
    public static string CategoryColor(PictCategory c) => c switch
    {
        PictCategory.PeoplePlacesAnimals => "#f4d225",
        PictCategory.Object => "#5877e8",
        PictCategory.Action => "#d98d4f",
        PictCategory.Difficult => "#3cb878",
        _ => "#ee5b62"
    };

    /// <summary>Team 1's pawn is white and Team 2's is black, so both show up on every color of square.</summary>
    public static string PawnFill(int team) => team == 0 ? "#ffffff" : "#1b1b1b";

    public static string PawnEdge(int team) => team == 0 ? "#1b1b1b" : "#ffffff";

    public static string Seconds(int ms) => ((ms + 999) / 1000).ToString();
}
