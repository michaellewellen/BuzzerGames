using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.GreenTeam;

/// <summary>
/// One game of Green Team, for three or more players on their phones (and a TV that shows the question and the reveal). Everybody starts on the
/// Orange Team. Fifteen cards (five of each kind, mixed): everyone answers with what they think MOST players will answer. When the answers are
/// shown, the most common answer is the majority:
///   - an Orange player in the majority joins the Green Team and scores 1;
///   - a Green player in the majority stays Green and scores 2;
///   - anyone not in the majority is on the Orange Team, scoring nothing;
///   - if two or more answers tie for most common, the Green Team wins the round: every Green player stays Green and scores 2, and Orange players stay Orange.
/// A perfect game is 1 + 14 x 2 = 29.
/// </summary>
public sealed class GreenTeamGame
{
    public const int MinPlayers = 3;
    public const int MaxPlayers = 30;
    public const int NameMaxLength = 16;
    public const int WordMaxLength = 24;
    public const int PerKind = 5;
    public const int CardCount = PerKind * 3;

    private sealed class Seat_
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public GtTeam Team { get; set; } = GtTeam.Orange;
        public int Score { get; set; }
        public int? Choice { get; set; }
        public string? Word { get; set; }
        public string? Key { get; set; }
        public void ClearAnswer() { Choice = null; Word = null; Key = null; }
    }

    private readonly object _gate = new();
    private readonly string _code;
    private readonly Random _rng;
    private readonly IReadOnlyList<GtQuestion> _bank;
    private readonly HashSet<string> _used = [];
    private readonly List<Seat_> _players = [];
    private List<GtQuestion> _deck = [];
    private GtPhase _phase = GtPhase.Lobby;
    private int _card;
    private GtReveal? _reveal;
    private List<Guid> _winners = [];
    private int _version;
    private bool _dirty;

    public GreenTeamGame(string code, Random? rng = null, IReadOnlyList<GtQuestion>? bank = null)
    {
        _code = code;
        _rng = rng ?? new Random();
        _bank = bank ?? GtBank.All;
    }

    public string Code => _code;
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;

    /// <summary>Anything changed. Everyone redraws.</summary>
    public event Action? Changed;

    // ----------------------------------------------------------------------------------- the lobby

    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_phase != GtPhase.Lobby) return JoinResult.Fail("The game has already started.");
        if (_players.Count >= MaxPlayers) return JoinResult.Fail($"The table is full ({MaxPlayers} players).");
        if (!TryCleanText(name, NameMaxLength, out var clean)) return JoinResult.Fail("Please enter a name.");
        if (_players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase))) return JoinResult.Fail("Someone already has that name.");
        var seat = new Seat_ { Name = clean };
        _players.Add(seat);
        _dirty = true;
        return JoinResult.Success(seat.Token);
    });

    public Result RemovePlayer(Guid token, Guid playerId) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != GtPhase.Lobby) return Result.Fail("Players can only be removed in the lobby.");
        var p = _players.FirstOrDefault(x => x.Id == playerId);
        if (p is null) return Result.Fail("That player isn't here.");
        _players.Remove(p);
        _dirty = true;
        return Result.Success;
    });

    public Result Start(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can start the game.");
        if (_phase != GtPhase.Lobby) return Result.Fail("The game has already started.");
        if (_players.Count < MinPlayers) return Result.Fail($"You need at least {MinPlayers} players (the more the merrier).");
        NewGame();
        return Result.Success;
    });

    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != GtPhase.GameOver) return Result.Fail("The game isn't over yet.");
        NewGame();
        return Result.Success;
    });

    public Result BackToLobby(Guid token) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase != GtPhase.GameOver) return Result.Fail("Finish the game first.");
        ResetPlayers();
        _phase = GtPhase.Lobby;
        _winners = [];
        _reveal = null;
        _dirty = true;
        return Result.Success;
    });

    // ----------------------------------------------------------------------------------- a card

    /// <summary>Answer a multiple-choice or this-or-that card by the number of the option (0 is the first).</summary>
    public Result AnswerChoice(Guid token, int option) => Run(() =>
    {
        var me = Answerer(token, out var fail);
        if (me is null) return fail;
        var card = _deck[_card];
        if (card.Kind == GtKind.FillIn) return Result.Fail("This card needs a word, not a choice.");
        if (option < 0 || option >= card.Options.Count) return Result.Fail("That isn't one of the choices.");
        me.ClearAnswer();
        me.Choice = option;
        me.Key = $"#{option}";
        _dirty = true;
        return Result.Success;
    });

    /// <summary>Answer a fill-in-the-blank card. One word only: no spaces. It is matched ignoring capitals and punctuation.</summary>
    public Result AnswerWord(Guid token, string? text) => Run(() =>
    {
        var me = Answerer(token, out var fail);
        if (me is null) return fail;
        if (_deck[_card].Kind != GtKind.FillIn) return Result.Fail("This card needs a choice, not a word.");
        var raw = (text ?? "").Trim();
        if (raw.Length == 0) return Result.Fail("Type a word first.");
        if (raw.Any(char.IsWhiteSpace)) return Result.Fail("One word only, with no spaces.");
        var key = GtText.Normalize(raw);
        if (key.Length == 0) return Result.Fail("Use letters or numbers.");
        if (key.Length > WordMaxLength) return Result.Fail($"Keep it to {WordMaxLength} letters.");
        me.ClearAnswer();
        me.Word = raw.Length > WordMaxLength ? raw[..WordMaxLength] : raw;
        me.Key = key;
        _dirty = true;
        return Result.Success;
    });

    /// <summary>
    /// Show the answers. Anyone who has answered may press it once everyone has. If someone's phone has died, <paramref name="early"/> shows
    /// the answers without them: they count as not being in the majority.
    /// </summary>
    public Result Reveal(Guid token, int cardNumber, bool early = false) => Run(() =>
    {
        var me = _players.FirstOrDefault(p => p.Token == token);
        if (me is null) return Result.Fail("Only players can do that.");
        if (_phase == GtPhase.Revealed && cardNumber == _card + 1) return Result.Success;      // someone else pressed it a moment ago
        if (_phase != GtPhase.Answering || cardNumber != _card + 1) return Result.Fail("That card isn't being answered.");
        if (me.Key is null) return Result.Fail("Answer the question first.");
        if (!early && _players.Any(p => p.Key is null)) return Result.Fail("Still waiting for everyone's answer.");
        _reveal = Score();
        _phase = GtPhase.Revealed;
        _dirty = true;
        return Result.Success;
    });

    /// <summary>On to the next card (or the end of the game after the fifteenth). Pressing it twice is harmless.</summary>
    public Result Next(Guid token, int cardNumber) => Run(() =>
    {
        if (!IsMember(token)) return Result.Fail("Only players can do that.");
        if (_phase == GtPhase.GameOver && cardNumber == CardCount) return Result.Success;
        if (_phase == GtPhase.Answering && cardNumber < _card + 1) return Result.Success;       // someone else pressed it a moment ago
        if (_phase != GtPhase.Revealed || cardNumber != _card + 1) return Result.Fail("The answers haven't been shown yet.");
        _reveal = null;
        if (_card + 1 >= _deck.Count)
        {
            _phase = GtPhase.GameOver;
            var top = _players.Max(p => p.Score);
            _winners = _players.Where(p => p.Score == top).Select(p => p.Id).ToList();
        }
        else
        {
            _card++;
            foreach (var p in _players) p.ClearAnswer();
            _phase = GtPhase.Answering;
        }
        _dirty = true;
        return Result.Success;
    });

    // ----------------------------------------------------------------------------------- reading

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var p = _players.FirstOrDefault(x => x.Token == token);
            return p is null ? new Seat(Role.Spectator) : new Seat(Role.Player, p.Id);
        }
    }

    public GtSnapshot Snapshot()
    {
        lock (_gate)
        {
            var inGame = _phase is GtPhase.Answering or GtPhase.Revealed;
            var players = _players.Select(p => new GtPlayerInfo(p.Id, p.Name, p.Team, p.Score, p.Key is not null)).ToList();
            return new GtSnapshot(_code, _phase, _version, inGame ? _card + 1 : (_phase == GtPhase.GameOver ? CardCount : 0), CardCount,
                inGame ? _deck[_card] : null, players, _phase == GtPhase.Revealed ? _reveal : null, _winners.ToList());
        }
    }

    public GtHand? Hand(Guid token)
    {
        lock (_gate)
        {
            var me = _players.FirstOrDefault(p => p.Token == token);
            if (me is null) return null;
            var answering = _phase == GtPhase.Answering;
            var all = _players.All(p => p.Key is not null);
            var outcome = _phase == GtPhase.Revealed ? _reveal?.Outcomes.FirstOrDefault(o => o.Id == me.Id) : null;
            return new GtHand(_phase, me.Id, me.Name, me.Team, me.Score, me.Key is not null, me.Choice, me.Word,
                answering && me.Key is not null && all, answering && me.Key is not null && !all && _players.Count(p => p.Key is not null) >= 2, outcome);
        }
    }

    // ----------------------------------------------------------------------------------- inside

    private Seat_? Answerer(Guid token, out Result fail)
    {
        fail = default;
        var me = _players.FirstOrDefault(p => p.Token == token);
        if (me is null) { fail = Result.Fail("Only players can do that."); return null; }
        if (_phase != GtPhase.Answering) { fail = Result.Fail("There's no question to answer right now."); return null; }
        return me;
    }

    private GtReveal Score()
    {
        var card = _deck[_card];
        var groups = _players.Where(p => p.Key is not null).GroupBy(p => p.Key!).ToList();
        var top = groups.Count == 0 ? 0 : groups.Max(g => g.Count());
        var winningKeys = groups.Where(g => g.Count() == top).Select(g => g.Key).ToHashSet();
        var tie = winningKeys.Count >= 2;

        string Display(IGrouping<string, Seat_> g) => card.Kind == GtKind.FillIn ? Capitalise(g.First().Word!) : card.Options[g.First().Choice!.Value];

        var tally = new List<GtTally>();
        foreach (var g in groups.OrderByDescending(g => g.Count()).ThenBy(g => Display(g), StringComparer.OrdinalIgnoreCase))
            tally.Add(new GtTally(Display(g), g.Count(), winningKeys.Contains(g.Key), g.Select(p => p.Name).ToList()));
        if (card.Kind != GtKind.FillIn)
            for (var i = 0; i < card.Options.Count; i++)
                if (!groups.Any(g => g.Key == $"#{i}")) tally.Add(new GtTally(card.Options[i], 0, false, []));

        var outcomes = new List<GtOutcome>();
        foreach (var p in _players)
        {
            var before = p.Team;
            var withMajority = p.Key is not null && winningKeys.Contains(p.Key);
            int points;
            GtTeam after;
            if (tie)
            {
                // a tie is a win for the Green Team: its members stay and score, and nobody else moves
                after = before;
                points = before == GtTeam.Green ? 2 : 0;
            }
            else if (withMajority)
            {
                after = GtTeam.Green;
                points = before == GtTeam.Green ? 2 : 1;
            }
            else
            {
                after = GtTeam.Orange;
                points = 0;
            }
            p.Team = after;
            p.Score += points;
            var shown = p.Key is null ? null : (card.Kind == GtKind.FillIn ? Capitalise(p.Word!) : card.Options[p.Choice!.Value]);
            outcomes.Add(new GtOutcome(p.Id, p.Name, shown, withMajority, before, after, points));
        }
        return new GtReveal(tally, tie, outcomes);
    }

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();

    private void NewGame()
    {
        ResetPlayers();
        _deck = Deal();
        _card = 0;
        _phase = GtPhase.Answering;
        _winners = [];
        _reveal = null;
        _dirty = true;
    }

    private void ResetPlayers()
    {
        foreach (var p in _players) { p.Team = GtTeam.Orange; p.Score = 0; p.ClearAnswer(); }
    }

    /// <summary>Five cards of each kind, preferring ones this room hasn't played yet, shuffled together.</summary>
    private List<GtQuestion> Deal()
    {
        var deal = new List<GtQuestion>();
        foreach (var kind in Enum.GetValues<GtKind>())
        {
            var ofKind = _bank.Where(q => q.Kind == kind).ToList();
            var fresh = ofKind.Where(q => !_used.Contains(q.Id)).OrderBy(_ => _rng.Next()).ToList();
            if (fresh.Count < PerKind)
            {
                // the room has played most of the cards: start the kind over, keeping the unseen ones first
                foreach (var q in ofKind) _used.Remove(q.Id);
                var rest = ofKind.Where(q => !fresh.Contains(q)).OrderBy(_ => _rng.Next());
                fresh.AddRange(rest);
            }
            deal.AddRange(fresh.Take(PerKind));
        }
        foreach (var q in deal) _used.Add(q.Id);
        return deal.OrderBy(_ => _rng.Next()).ToList();
    }

    private bool IsMember(Guid token) => _players.Any(p => p.Token == token);

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        bool dirty;
        lock (_gate)
        {
            result = action();
            dirty = _dirty;
            if (dirty) _version++;
            _dirty = false;
        }
        if (dirty) Changed?.Invoke();
        return result;
    }

    private static bool TryCleanText(string? text, int max, out string clean)
    {
        var chars = (text ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray();
        clean = string.Join(' ', new string(chars).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > max) clean = clean[..max].Trim();
        return clean.Length > 0;
    }
}

public static class GtText
{
    /// <summary>What "the same answer" means for a fill-in card: capitals and punctuation don't count.</summary>
    public static string Normalize(string raw) => new(raw.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}

public sealed class GreenTeamRoomManager
{
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";
    private readonly ConcurrentDictionary<string, GreenTeamGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public GreenTeamGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12)) _games.TryRemove(old, out _);

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new GreenTeamGame(code);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public GreenTeamGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
