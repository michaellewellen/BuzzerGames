using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.OnePercent;

/// <summary>
/// One game of The 1% Club for any number of players. Fifteen questions from 90% down to 1%. A wrong answer puts that player's $1,000 in the
/// pot and they play on for pride. One house rule the show doesn't need: if everyone still in would go out on the same question, nobody does,
/// so there is always somebody to face the 1%.
/// </summary>
public sealed class OnePercentGame
{
    private sealed class Player
    {
        public required Guid Id;
        public required Guid Token;
        public required int Number;      // their seat on the stage
        public required string Name;
        public OpStanding Standing = OpStanding.In;
        public bool PassUsed;
        public OpChoice Choice;
        public int RightCount;
        public int Winnings;
        public bool DroppedLast;         // went out on the question just gone: their light goes out on the stage

        // this question only
        public string Typed = "";
        public bool Locked;
        public bool Passing;
        public bool? Mark;           // the emcee's ruling; null means "go by the answer list"
        public bool? LastRight;
        public bool JustOut;

        public Player Copy() => (Player)MemberwiseClone();
    }

    private readonly object _gate = new();
    private readonly IOnePercentContent _content;
    private readonly Random _rng;
    private readonly Func<DateTime> _now;
    private readonly HashSet<string> _seen = [];
    private List<Player> _players = [];
    private Guid? _emceeToken;
    private OpPhase _phase = OpPhase.Lobby;
    private int _step;
    private OpQuestion? _question;
    private bool _seenBefore;
    private DateTime? _runningSince;
    private int _starters;                // how many played from the first question
    private int _pot;
    private bool _wipeout;
    private int _offer;                   // what each finalist is offered to stop
    private (List<Player> Players, int Pot)? _beforeReveal;

    public OnePercentGame(string code, IOnePercentContent content, Random? rng = null, Func<DateTime>? clock = null)
    {
        Code = code;
        _content = content;
        _rng = rng ?? new Random();
        _now = clock ?? (() => DateTime.UtcNow);
        CreatedAtUtc = _now();
    }

    public string Code { get; }
    public DateTime CreatedAtUtc { get; }
    public event Action? Changed;

    private const string NotEmcee = "Only the emcee can do that.";

    // ---- Joining ---------------------------------------------------------------------------

    public JoinResult JoinEmcee() => Run(() =>
    {
        if (_emceeToken is not null) return new JoinResult(false, "An emcee is already running this game.");
        _emceeToken = Guid.NewGuid();
        return new JoinResult(true, Token: _emceeToken.Value);
    });

    public JoinResult JoinPlayer(string? name) => Run(() =>
    {
        var clean = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > OnePercentRules.NameMaxLength) clean = clean[..OnePercentRules.NameMaxLength].Trim();
        if (clean.Length == 0) return new JoinResult(false, "Type your name.");
        if (_players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase)))
            return new JoinResult(false, "Someone already has that name.");
        var number = Enumerable.Range(1, _players.Count + 1).First(n => _players.All(p => p.Number != n));
        var player = new Player { Id = Guid.NewGuid(), Token = Guid.NewGuid(), Number = number, Name = clean };
        if (_phase != OpPhase.Lobby) player.Standing = OpStanding.Out;      // latecomers play for pride
        _players.Add(player);
        return new JoinResult(true, Token: player.Token);
    });

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            if (_emceeToken == token) return new Seat(Role.Emcee);
            var player = _players.FirstOrDefault(p => p.Token == token);
            return player is null ? new Seat(Role.Spectator) : new Seat(Role.Player, player.Id);
        }
    }

    public Result Remove(Guid token, Guid playerId) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Lobby) return Result.Fail("Players can only be removed before the game starts.");
        _players.RemoveAll(p => p.Id == playerId);
        return Result.Success;
    });

    // ---- Running the questions -------------------------------------------------------------

    public Result Start(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Lobby) return Result.Fail("The game has already started.");
        if (_players.Count == 0) return Result.Fail("Nobody has joined yet.");
        if (_content.Count < OnePercentRules.Ladder.Length)
            return Result.Fail($"The bank needs at least {OnePercentRules.Ladder.Length} questions. Add them on the questions page.");
        Begin();
        return Result.Success;
    });

    private void Begin()
    {
        foreach (var p in _players)
        {
            p.Standing = OpStanding.In;
            p.PassUsed = false;
            p.Choice = OpChoice.Undecided;
            p.RightCount = 0;
            p.Winnings = 0;
            p.JustOut = false;
        }
        _starters = _players.Count;
        _pot = 0;
        Prepare(0);
    }

    private void Prepare(int step)
    {
        _step = step;
        _question = Draw();
        _runningSince = null;
        _wipeout = false;
        _beforeReveal = null;
        foreach (var p in _players)
        {
            p.DroppedLast = p.JustOut;
            p.Typed = "";
            p.Locked = p.Passing = p.JustOut = false;
            p.Mark = p.LastRight = null;
        }
        _phase = OpPhase.Ready;
        if (step != OnePercentRules.FinalStep) return;
        _phase = OpPhase.FinalChoice;
        _offer = _starters * OnePercentRules.BuyoutPerPlayer / Math.Max(1, _players.Count(p => p.Standing == OpStanding.In));
    }

    private OpQuestion Draw()
    {
        var percent = OnePercentRules.Ladder[_step];
        // A bank that has run dry repeats rather than stopping the party; the emcee is told.
        var question = _content.Take(_rng, percent, _seen) ?? _content.Take(_rng, percent, [])!;
        _seen.Add(question.Id);
        _seenBefore = _content.IsUsed(question.Id);
        return question;
    }

    public Result Swap(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase is not (OpPhase.Ready or OpPhase.FinalChoice)) return Result.Fail("It's too late to swap this one.");
        _question = Draw();
        return Result.Success;
    });

    public Result ShowQuestion(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase is not (OpPhase.Ready or OpPhase.FinalChoice)) return Result.Fail("There's no question waiting.");
        if (_phase == OpPhase.FinalChoice)
            foreach (var p in _players.Where(p => p.Standing == OpStanding.In))
            {
                if (p.Choice == OpChoice.Buyout)
                {
                    p.Standing = OpStanding.Bought;
                    p.Winnings = _offer;
                }
                else
                {
                    p.Choice = OpChoice.Play;
                    if (!p.PassUsed) _pot += OnePercentRules.Stake;      // playing the 1% risks your own $1,000 too
                }
            }
        _content.MarkUsed(_question!.Id);
        _phase = OpPhase.Reading;
        return Result.Success;
    });

    public Result StartClock(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Reading) return Result.Fail("Put the question up first.");
        _runningSince = _now();
        _phase = OpPhase.Answering;
        return Result.Success;
    });

    /// <summary>A finalist's decision, from their phone. It can be changed until the 1% question goes up.</summary>
    public Result Choose(Guid token, OpChoice choice) => Run(() =>
    {
        var p = Find(token);
        if (p is null || _phase != OpPhase.FinalChoice || p.Standing != OpStanding.In) return Result.Fail("There's no choice to make right now.");
        p.Choice = choice;
        return Result.Success;
    });

    // ---- Answering -------------------------------------------------------------------------

    /// <summary>
    /// What a player has typed so far. It is kept without being locked in, so an answer still counts if the clock beats their thumb.
    /// No screen redraws for this.
    /// </summary>
    public void Typing(Guid token, string? text)
    {
        lock (_gate)
        {
            var p = Find(token);
            if (p is null || _phase != OpPhase.Answering || p.Locked || Left() <= 0) return;
            p.Typed = Clip(text);
        }
    }

    public Result LockIn(Guid token, string? text) => Run(() =>
    {
        var p = Find(token);
        if (p is null) return Result.Fail("You're not in this game.");
        if (_phase != OpPhase.Answering || Left() <= 0) return Result.Fail("Time's up.");
        if (p.Locked) return Result.Fail("You're already locked in.");
        var typed = Clip(text);
        if (typed.Length == 0) return Result.Fail("Give an answer first.");
        p.Typed = typed;
        p.Locked = true;
        CloseIfEveryoneIsIn();
        return Result.Success;
    });

    public Result Pass(Guid token) => Run(() =>
    {
        var p = Find(token);
        if (p is null || _phase != OpPhase.Answering || Left() <= 0) return Result.Fail("You can't pass right now.");
        if (!PassAllowed || p.Standing != OpStanding.In || p.PassUsed || p.Locked) return Result.Fail("You can't pass this one.");
        p.PassUsed = p.Passing = p.Locked = true;
        p.Typed = "";
        CloseIfEveryoneIsIn();
        return Result.Success;
    });

    private bool PassAllowed => _step >= OnePercentRules.PassFromStep && _step < OnePercentRules.FinalStep;

    // The clock only stops early when everyone has locked in, so the people playing for pride still get their go.
    private void CloseIfEveryoneIsIn()
    {
        if (_players.All(p => p.Locked)) Close();
    }

    private void Close()
    {
        _runningSince = null;
        _phase = OpPhase.Review;
    }

    /// <summary>The screens call this when their countdown reaches zero. It does nothing early.</summary>
    public Result TimeUp() => Run(() =>
    {
        if (_phase != OpPhase.Answering || Left() > 0.05) return Result.Fail("There is still time on the clock.");
        Close();
        return Result.Success;
    });

    /// <summary>The emcee ends the question early (everyone's clearly done).</summary>
    public Result CloseAnswers(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Answering) return Result.Fail("No question is open.");
        Close();
        return Result.Success;
    });

    // ---- Checking --------------------------------------------------------------------------

    private bool IsRight(Player p) => !p.Passing && (p.Mark ?? OnePercentAnswers.Matches(_question!, p.Typed));

    /// <summary>The emcee's ruling. It beats the answer list, either way.</summary>
    public Result SetMark(Guid token, IReadOnlyCollection<Guid> playerIds, bool right) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Review) return Result.Fail("Answers can only be overruled before the reveal.");
        foreach (var p in _players.Where(p => playerIds.Contains(p.Id) && !p.Passing)) p.Mark = right;
        return Result.Success;
    });

    /// <summary>Show the answer and knock out whoever missed it.</summary>
    public Result Reveal(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Review) return Result.Fail("There's nothing to reveal.");
        _beforeReveal = (_players.Select(p => p.Copy()).ToList(), _pot);

        foreach (var p in _players)
        {
            p.LastRight = p.Passing ? null : IsRight(p);
            if (p.LastRight == true) p.RightCount++;
        }

        var playing = _players.Where(p => p.Standing == OpStanding.In).ToList();
        if (_step == OnePercentRules.FinalStep) PayOut(playing);
        else
        {
            foreach (var p in playing.Where(p => p.Passing)) _pot += OnePercentRules.Stake;
            var missed = playing.Where(p => p.LastRight == false).ToList();
            _wipeout = missed.Count > 0 && missed.Count == playing.Count;
            if (!_wipeout)
                foreach (var p in missed)
                {
                    p.Standing = OpStanding.Out;
                    p.JustOut = true;
                    if (!p.PassUsed) _pot += OnePercentRules.Stake;      // a passer's stake is already in
                }
        }
        _phase = OpPhase.Reveal;
        return Result.Success;
    });

    // Everyone who gets the 1% right splits the pot.
    private void PayOut(List<Player> finalists)
    {
        var winners = finalists.Where(p => p.LastRight == true).ToList();
        foreach (var p in winners) p.Winnings = _pot / winners.Count;
    }

    /// <summary>Take the reveal back, to overrule something and reveal again.</summary>
    public Result BackToChecking(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Reveal || _beforeReveal is not { } before) return Result.Fail("There's nothing to take back.");
        // Anyone who joined since stays.
        var late = _players.Where(p => before.Players.All(b => b.Id != p.Id)).ToList();
        _players = [.. before.Players, .. late];
        _pot = before.Pot;
        _beforeReveal = null;
        _wipeout = false;
        _phase = OpPhase.Review;
        return Result.Success;
    });

    private bool CanSkipToFinal =>
        _phase == OpPhase.Reveal && _step < OnePercentRules.FinalStep - 1 && _players.Count(p => p.Standing == OpStanding.In) == 1;

    public Result Next(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Reveal) return Result.Fail("Reveal the answer first.");
        if (_step == OnePercentRules.FinalStep) _phase = OpPhase.Over;
        else Prepare(_step + 1);
        return Result.Success;
    });

    /// <summary>With one player left, the rest of the ladder is optional.</summary>
    public Result SkipToFinal(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (!CanSkipToFinal) return Result.Fail("That's only for when one player is left.");
        Prepare(OnePercentRules.FinalStep);
        return Result.Success;
    });

    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_phase != OpPhase.Over) return Result.Fail("The game isn't over.");
        Begin();
        return Result.Success;
    });

    // ---- Reading ---------------------------------------------------------------------------

    private double Left() => _runningSince is { } since ? Math.Max(0, OnePercentRules.Seconds - (_now() - since).TotalSeconds) : 0;

    public OpKey? Key(Guid token)
    {
        lock (_gate)
        {
            if (!IsEmcee(token) || _question is not { } q || _phase == OpPhase.Lobby) return null;
            return new OpKey(q.Text, q.Answer, q.Accept, q.Why, q.Picture, _seenBefore, q.Choices, Pictures(q));
        }
    }

    public IReadOnlyList<OpReviewRow> Review(Guid token)
    {
        lock (_gate)
        {
            if (!IsEmcee(token) || _phase != OpPhase.Review) return [];
            return _players.Select(p => new OpReviewRow(
                p.Id, p.Name, p.Typed, IsRight(p), p.Standing, p.Passing,
                // identical answers are ruled on together; people who typed nothing are ruled on one by one
                (_question!.Choices.Count > 0 ? p.Typed : OnePercentAnswers.Normalize(p.Typed)) is { Length: > 0 } n ? n : p.Id.ToString())).ToList();
        }
    }

    /// <summary>A player's own answer, for their own phone.</summary>
    public string MyAnswer(Guid token)
    {
        lock (_gate) return Find(token)?.Typed ?? "";
    }

    public OpSnapshot Snapshot()
    {
        lock (_gate)
        {
            var shown = _phase is OpPhase.Reading or OpPhase.Answering or OpPhase.Review or OpPhase.Reveal;
            var revealed = _phase == OpPhase.Reveal;
            return new OpSnapshot(
                Code, _phase, _emceeToken is not null,
                _players.Select(p => new OpPlayerInfo(p.Id, p.Number, p.Name, p.Standing, p.Locked, p.Passing, p.PassUsed, p.Choice,
                    p.RightCount, p.Winnings, p.LastRight, p.JustOut, p.DroppedLast)).ToList(),
                _step, OnePercentRules.Ladder[_step],
                shown ? _question!.Text : null, shown ? _question!.Picture : null, shown ? _question!.Choices : [], shown ? Pictures(_question!) : [],
                _phase == OpPhase.Answering ? Left() : OnePercentRules.Seconds, _phase == OpPhase.Answering,
                _pot, _offer,
                revealed ? _question!.Answer : null, revealed ? _question!.Why : null,
                PassAllowed, _wipeout, CanSkipToFinal);
        }
    }

    private static IReadOnlyList<string?> Pictures(OpQuestion q) => Enumerable.Range(0, q.Choices.Count).Select(q.ChoicePicture).ToArray();

    // ---- Plumbing --------------------------------------------------------------------------

    private static string Clip(string? text)
    {
        var s = (text ?? "").Trim();
        return s.Length > OnePercentRules.AnswerMaxLength ? s[..OnePercentRules.AnswerMaxLength] : s;
    }

    private Player? Find(Guid token) => _players.FirstOrDefault(p => p.Token == token);

    private bool IsEmcee(Guid token) => _emceeToken is not null && _emceeToken == token;

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        lock (_gate) result = action();
        if (result.Ok) Changed?.Invoke();
        return result;
    }
}

/// <summary>Keeps every running game in memory, findable by its short room code.</summary>
public sealed class OnePercentRoomManager(IOnePercentContent content)
{
    // No vowels, so a room code can never spell a word you'd rather not show on the big screen.
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";

    private readonly ConcurrentDictionary<string, OnePercentGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public OnePercentGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12)) _games.TryRemove(old, out _);

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new OnePercentGame(code, content);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public OnePercentGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
