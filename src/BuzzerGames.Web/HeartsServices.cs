using BuzzerGames.Core.Hearts;

namespace BuzzerGames.Web;

public static class HeartsServices
{
    /// <summary>Registers Hearts. It keeps nothing on disk: just the running games.</summary>
    public static IServiceCollection AddHearts(this IServiceCollection services)
    {
        services.AddSingleton<HeartsRoomManager>();
        return services;
    }
}

public static class HeartsUi
{
    public static readonly string[] BotNames = ["Easy", "Medium", "Hard", "Random"];

    public static string LevelBlurb(HsBotSetting level) => level switch
    {
        HsBotSetting.Easy => "Easy: knows the rules, but plays carelessly. A good place to learn.",
        HsBotSetting.Medium => "Medium: ducks tricks with points in them, dumps the Queen of Spades and high hearts, and steps in if someone is shooting the moon.",
        HsBotSetting.Hard => "Hard: works out what the others could hold and plays out guesses before every card. It thinks a moment.",
        _ => "Random: each computer player gets its own level, so you won't know who to watch."
    };

    public static string Short(int direction) => direction switch { 0 => "← pass left", 1 => "pass right →", 2 => "↕ pass across", _ => "hold 'em" };
}
