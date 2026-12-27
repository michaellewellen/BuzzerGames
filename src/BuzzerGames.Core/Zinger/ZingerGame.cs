using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Zinger;

/// <summary>
/// One game of Zinger. Each round everyone is paired off and each pair gets the same setup. Both write an answer, then everyone else
/// votes for the funnier one. With an odd number of players one setup has three writers. 100 points a vote, 250 extra for taking
/// every vote (when two or more voted), and the last round counts double. No clock, no emcee, no limit on players.
/// Up to two computer players answer with the two answers stored on the setup, and vote at random on setups that aren't theirs.
/// </summary>
public sealed class ZingerGame
{
    public const int MinPlayers = 4;     // computer players count toward this
    public const int MinPeople = 2;
    public const int MaxBots = 2;
    public const int NameMaxLength = 16;
    public const int AnswerMaxLength = 80;
    public const int DefaultRounds = 3;
    public const int MaxRounds = 5;
    public const int VotePoints = 100;
    public const int SweepBonus = 250;
    public static readonly string[] BotNames = ["Zip", "Zap"];

    private sealed class Seat_
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public int Bot { get; init; }                 // 0 = a person, 1 or 2 = a computer player
        public int Score { get; set; }
        public int RoundPoints { get; set; }
    }

    private sealed class Answer_
    {
        public required Seat_ Author { get; init; }
        public string? Text { get; set; }
        public List<Seat_> Voters { get; } = [];
        public int Points { get; set; }
        public bool Zinger { get; set; }
    }

    private sealed class Match_
    {
        public required ZgPrompt Prompt { get; init; }
        public List<Answer_> Answers { get; } = [];
    }

    private readonly object _gate = new();
    private readonly string _code;
    private readonly Random _rng;
    private readonly ZgContent _content;
    private readonly List<Seat_> _players = [];
    private List<Match_> _matches = [];
    private ZgPhase _phase = ZgPhase.Lobby;
    private int _round, _rounds = DefaultRounds, _match, _bots, _version;
    private List<Guid> _winners = [];
    private bool _dirty;

    public ZingerGame(string code, Random? rng = null, ZgContent? content = null)
    {
        _code = code;
        _rng = rng ?? new Random();
        _content = content ?? new ZgContent();
    }

    public string Code => _code;
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;
    public event Action? Changed;

    // ----------------------------------------------------------------------------------- the lobby

    public JoinResult JoinPlayer(string? name) => Run(() =>
    {
        if (_phase != ZgPhase.Lobby) return JoinResult.Fail("The game has already started.");
        var clean = Clean(name, NameMaxLength);
        if (clean.Length == 0) return JoinResult.Fail("Please enter a name.");
        if (BotNames.Contains(clean, StringComparer.OrdinalIgnoreCase) || _players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase)))
            return JoinResult.Fail("Someone already has that name.");
        var seat = new Seat_ { Name = clean };
        _players.Add(seat);
        _dirty = true;
        return JoinResult.Success(seat.Token);
    });

    public Result RemovePlayer(Guid token, Guid playerId) => InLobby(token, () =>
    {
        _players.RemoveAll(p => p.Id == playerId);
        return Result.Success;
    });

    public Result SetBots(Guid token, int bots) => InLobby(token, () =>
    {
        _bots = Math.Clamp(bots, 0, MaxBots);
        return Result.Success;
    });

    public Result SetRounds(Guid token, int rounds) => InLobby(token, () =>
    {
        _rounds = Math.Clamp(rounds, 1, MaxRounds);
        return Result.Success;
    });

    public Result Start(Guid token) => Run(() =>
    {
        if (!IsPerson(token)) return Result.Fail("Only players can start the game.");
        if (_phase != ZgPhase.Lobby) return Result.Fail("The game has already started.");
        var people = _players.Count;
        if (people < MinPeople) return Result.Fail($"You need at least {MinPeople} people.");
        if (people + _bots < MinPlayers) return Result.Fail($"You need at least {MinPlayers} players. Invite someone or add a computer player.");
        for (var i = 0; i < _bots; i++) _players.Add(new Seat_ { Name = BotNames[i], Bot = i + 1 });
        NewGame();
        return Result.Success;
    });

    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsPerson(token) || _phase != ZgPhase.GameOver) return Result.Fail("The game isn't over yet.");
        NewGame();
        return Result.Success;
    });

    public Result BackToLobby(Guid token) => Run(() =>
    {
        if (!IsPerson(token) || _phase != ZgPhase.GameOver) return Result.Fail("Finish the game first.");
        _players.RemoveAll(p => p.Bot > 0);
        foreach (var p in _players) { p.Score = 0; p.RoundPoints = 0; }
        _matches = [];
        _winners = [];
        _phase = ZgPhase.Lobby;
        _dirty = true;
        return Result.Success;
    });

    // ----------------------------------------------------------------------------------- writing

    public Result Submit(Guid token, string? text) => Run(() =>
    {
        if (_phase != ZgPhase.Writing) return Result.Fail("There's nothing to write right now.");
        var mine = MyAnswer(token);
        if (mine is null) return Result.Fail("Only players can do that.");
        var clean = Clean(text, AnswerMaxLength);
        if (clean.Length == 0) return Result.Fail("Type something first.");
        mine.Text = clean;
        _dirty = true;
        if (_matches.All(m => m.Answers.All(a => a.Text is not null))) OpenVoting(0);
        return Result.Success;
    });

    /// <summary>Someone's phone died: vote without the missing answers.</summary>
    public Result SkipWriters(Guid token) => Run(() =>
    {
        if (_phase != ZgPhase.Writing) return Result.Success;
        if (MyAnswer(token)?.Text is null) return Result.Fail("Write yours first.");
        OpenVoting(0);
        _dirty = true;
        return Result.Success;
    });

    // ----------------------------------------------------------------------------------- voting

    public Result Vote(Guid token, int matchup, int number) => Run(() =>
    {
        if (_phase != ZgPhase.Voting || matchup != _match + 1) return Result.Fail("That vote has closed.");
        var me = _players.FirstOrDefault(p => p.Token == token && p.Bot == 0);
        if (me is null) return Result.Fail("Only players can vote.");
        var m = _matches[_match];
        if (m.Answers.Any(a => a.Author == me)) return Result.Fail("You can't vote on your own setup.");
        var shown = Shown(m);
        if (number < 0 || number >= shown.Count) return Result.Fail("That isn't one of the answers.");
        foreach (var a in m.Answers) a.Voters.Remove(me);
        shown[number].Voters.Add(me);
        _dirty = true;
        if (Waiting() == 0) Tally();
        return Result.Success;
    });

    /// <summary>Count the votes without waiting for the rest.</summary>
    public Result SkipVoters(Guid token, int matchup) => Run(() =>
    {
        if (_phase != ZgPhase.Voting || matchup != _match + 1) return Result.Success;
        if (!IsPerson(token)) return Result.Fail("Only players can do that.");
        Tally();
        _dirty = true;
        return Result.Success;
    });

    /// <summary>From a result to the next matchup or the round scores, and from the scores to the next round. Double presses are harmless.</summary>
    public Result Next(Guid token, int round, int matchup) => Run(() =>
    {
        if (!IsPerson(token)) return Result.Fail("Only players can do that.");
        if (round != _round || matchup != _match + 1) return Result.Success;
        if (_phase == ZgPhase.Result)
        {
            if (_match + 1 < _matches.Count) OpenVoting(_match + 1);
            else if (_round < _rounds) _phase = ZgPhase.Scores;
            else Finish();
        }
        else if (_phase == ZgPhase.Scores)
        {
            _round++;
            NewRound();
        }
        else return Result.Success;
        _dirty = true;
        return Result.Success;
    });

    // ----------------------------------------------------------------------------------- reading

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            var p = _players.FirstOrDefault(x => x.Token == token && x.Bot == 0);
            return p is null ? new Seat(Role.Spectator) : new Seat(Role.Player, p.Id);
        }
    }

    public ZgSnapshot Snapshot()
    {
        lock (_gate)
        {
            var onMatch = _phase is ZgPhase.Voting or ZgPhase.Result;
            var result = _phase == ZgPhase.Result;
            var players = _players.Select(p => new ZgPlayerInfo(p.Id, p.Name, p.Bot > 0, p.Score, p.RoundPoints, Done(p))).ToList();
            if (_phase == ZgPhase.Lobby)
                players.AddRange(Enumerable.Range(0, _bots).Select(i => new ZgPlayerInfo(Guid.Empty, BotNames[i], true, 0, 0, false)));
            var entries = !onMatch ? [] : Shown(_matches[_match]).Select((a, i) => new ZgEntry(i, a.Text!,
                result ? a.Author.Name : null, result ? a.Voters.Select(v => v.Name).ToList() : [], result ? a.Points : 0, result && a.Zinger)).ToList();
            return new ZgSnapshot(_code, _phase, _version, _round, _rounds, _bots, _match + 1, _matches.Count,
                onMatch ? _matches[_match].Prompt.Prompt : null, entries, players, Waiting(), _winners.ToList());
        }
    }

    public ZgHand? Hand(Guid token)
    {
        lock (_gate)
        {
            var me = _players.FirstOrDefault(p => p.Token == token && p.Bot == 0);
            if (me is null) return null;
            string? prompt = null, answer = null;
            var author = false;
            int? vote = null;
            if (_phase == ZgPhase.Writing)
            {
                var m = _matches.First(x => x.Answers.Any(a => a.Author == me));
                prompt = m.Prompt.Prompt;
                answer = m.Answers.First(a => a.Author == me).Text;
                author = true;
            }
            else if (_phase is ZgPhase.Voting or ZgPhase.Result)
            {
                var m = _matches[_match];
                author = m.Answers.Any(a => a.Author == me);
                var i = Shown(m).FindIndex(a => a.Voters.Contains(me));
                if (i >= 0) vote = i;
            }
            return new ZgHand(me.Id, me.Name, me.Score, prompt, answer, author, vote);
        }
    }

    // ----------------------------------------------------------------------------------- inside

    private Answer_? MyAnswer(Guid token) =>
        _phase == ZgPhase.Writing ? _matches.SelectMany(m => m.Answers).FirstOrDefault(a => a.Author.Token == token && a.Author.Bot == 0) : null;

    private static List<Answer_> Shown(Match_ m) => m.Answers.Where(a => a.Text is not null).ToList();

    private bool Done(Seat_ p) => _phase switch
    {
        ZgPhase.Writing => _matches.SelectMany(m => m.Answers).Any(a => a.Author == p && a.Text is not null),
        ZgPhase.Voting => _matches[_match].Answers.Any(a => a.Voters.Contains(p)),
        _ => false,
    };

    /// <summary>How many people we're still waiting on.</summary>
    private int Waiting() => _phase switch
    {
        ZgPhase.Writing => _matches.SelectMany(m => m.Answers).Count(a => a.Text is null),
        ZgPhase.Voting => _players.Count(p => p.Bot == 0 && !_matches[_match].Answers.Any(a => a.Author == p || a.Voters.Contains(p))),
        _ => 0,
    };

    private void NewGame()
    {
        foreach (var p in _players) p.Score = 0;
        _winners = [];
        _round = 1;
        NewRound();
        _dirty = true;
    }

    private void NewRound()
    {
        foreach (var p in _players) p.RoundPoints = 0;
        var order = _players.OrderBy(_ => _rng.Next()).ToList();
        var count = order.Count / 2;
        var prompts = _content.Deal(_rng, count);
        _matches = prompts.Select(p => new Match_ { Prompt = p }).ToList();
        // deal players round the setups: everyone writes once, and an odd player makes a group of three
        for (var i = 0; i < order.Count; i++) _matches[i % _matches.Count].Answers.Add(new Answer_ { Author = order[i] });
        foreach (var m in _matches)
            foreach (var a in m.Answers.Where(a => a.Author.Bot > 0))
                a.Text = a.Author.Bot == 1 ? m.Prompt.BotA : m.Prompt.BotB;
        _match = 0;
        _phase = ZgPhase.Writing;
    }

    private void OpenVoting(int index)
    {
        _match = index;
        var m = _matches[index];
        // shuffle so the order gives nothing away
        var shuffled = m.Answers.OrderBy(_ => _rng.Next()).ToList();
        m.Answers.Clear();
        m.Answers.AddRange(shuffled);
        _phase = ZgPhase.Voting;
        var shown = Shown(m);
        if (shown.Count >= 2)
            foreach (var bot in _players.Where(p => p.Bot > 0 && m.Answers.All(a => a.Author != p)))
                shown[_rng.Next(shown.Count)].Voters.Add(bot);
        // one answer or none, or nobody able to vote: straight to the result
        if (Shown(m).Count < 2 || Waiting() == 0) Tally();
    }

    private void Tally()
    {
        var m = _matches[_match];
        var times = _round == _rounds && _rounds > 1 ? 2 : 1;
        var total = m.Answers.Sum(a => a.Voters.Count);
        foreach (var a in m.Answers)
        {
            a.Zinger = total >= 2 && a.Voters.Count == total;
            a.Points = (a.Voters.Count * VotePoints + (a.Zinger ? SweepBonus : 0)) * times;
            a.Author.Score += a.Points;
            a.Author.RoundPoints += a.Points;
        }
        _phase = ZgPhase.Result;
    }

    private void Finish()
    {
        var top = _players.Max(p => p.Score);
        _winners = _players.Where(p => p.Score == top).Select(p => p.Id).ToList();
        _phase = ZgPhase.GameOver;
    }

    private bool IsPerson(Guid token) => _players.Any(p => p.Token == token && p.Bot == 0);

    private Result InLobby(Guid token, Func<Result> action) => Run(() =>
    {
        if (!IsPerson(token)) return Result.Fail("Only players can do that.");
        if (_phase != ZgPhase.Lobby) return Result.Fail("That can only be changed in the lobby.");
        _dirty = true;
        return action();
    });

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

    private static string Clean(string? text, int max)
    {
        var s = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > max ? s[..max].Trim() : s;
    }
}

public sealed class ZingerRoomManager
{
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";
    private readonly ConcurrentDictionary<string, ZingerGame> _games = new(StringComparer.OrdinalIgnoreCase);
    private readonly ZgContent _content;

    public ZingerRoomManager(ZgContent? content = null) => _content = content ?? new ZgContent();

    public ZingerGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12)) _games.TryRemove(old, out _);

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new ZingerGame(code, null, _content);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public ZingerGame? Find(string? code) => code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
