using System.Collections.Concurrent;

namespace BuzzerGames.Core.Catch21;

/// <summary>Keeps every running Catch 21 game in memory, findable by its short room code.</summary>
public sealed class Catch21RoomManager(ICatch21QuestionSource source)
{
    // No vowels, so a room code can never spell a word you'd rather not show on the big screen.
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";
    private const int CodeLength = 4;

    private readonly ConcurrentDictionary<string, Catch21Game> _games = new(StringComparer.OrdinalIgnoreCase);

    public Catch21Game Create()
    {
        RemoveOldGames();
        while (true)
        {
            var code = string.Create(CodeLength, 0, (span, _) =>
            {
                for (var i = 0; i < span.Length; i++) span[i] = CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)];
            });
            var game = new Catch21Game(code, source);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public Catch21Game? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;

    private void RemoveOldGames()
    {
        var cutoff = DateTime.UtcNow.AddHours(-12);
        foreach (var (code, game) in _games)
            if (game.CreatedAtUtc < cutoff) _games.TryRemove(code, out _);
    }
}
