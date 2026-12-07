using System.Collections.Concurrent;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.AmericaSays;

/// <summary>
/// One game of America Says: two teams of four, an emcee with a phone, and a TV. The emcee sees all seven answers and taps the ones he hears.
///
/// Each round both teams get their own puzzle. The team up has a clock; clearing all seven pays a bonus, otherwise the other team steals,
/// untimed, until its first wrong guess. After three rounds the leader plays the bonus round (a tie goes to a one-question buzz-off first).
///
/// The class knows nothing about web pages. Every public method takes one lock and returns a Result instead of throwing.
/// </summary>
public sealed class AmericaSaysGame
{
    private const int None = -1;
    private const int HistoryLimit = 80;
    private const string NotEmcee = "Only the emcee can do that.";

    /// <summary>Everything that changes during play, so Undo can put it all back by swapping one object.</summary>
    private sealed class State
    {
        public AmsPhase Phase = AmsPhase.Lobby;
        public string[] Names = ["Team A", "Team B"];
        public int[] Scores = new int[AmericaSaysRules.Teams];
        public int Seconds = AmericaSaysRules.DefaultSeconds;
        public int Round = 1;
        public int Team;
        public int Player = 1;
        public AmsPuzzle? Puzzle;
        public int[] Found = [];            // per slot: None, or the team that got it (Shown = revealed by the emcee, nobody scores)
        public bool StealStarted;
        public int TieBuzzer = None;
        public int Winner = None;

        // The clock: how much was granted (penalties shrink it), how much ran before the last pause, and when it last started.
        public double Allowance;
        public double Used;
        public DateTime? RunningSince;
        public int Penalties;

        public List<AmsPuzzle> Bonus = [];
        public int[] BonusFound = new int[AmericaSaysRules.BonusPuzzles];   // bit mask of the slots found in each bonus puzzle
        public int[] BonusShown = new int[AmericaSaysRules.BonusPuzzles];   // bit mask of the missed slots the emcee has revealed since
        public int BonusAt;
        public bool PassUsed;
        public int Passed = None;

        public string? Message;

        public State Clone()
        {
            var copy = (State)MemberwiseClone();
            copy.Names = (string[])Names.Clone();
            copy.Scores = (int[])Scores.Clone();
            copy.Found = (int[])Found.Clone();
            copy.Bonus = [.. Bonus];
            copy.BonusFound = (int[])BonusFound.Clone();
            copy.BonusShown = (int[])BonusShown.Clone();
            return copy;
        }
    }

    private const int Shown = 9;

    private readonly object _gate = new();
    private readonly IAmericaSaysContent _content;
    private readonly Random _rng;
    private readonly Func<DateTime> _now;
    private readonly List<State> _history = [];
    private readonly HashSet<string> _seen = [];     // puzzles this game has already put in front of the emcee
    private Guid? _emceeToken;
    private State _s = new();

    public AmericaSaysGame(string code, IAmericaSaysContent content, Random? rng = null, Func<DateTime>? now = null)
    {
        Code = code;
        _content = content;
        _rng = rng ?? new Random();
        _now = now ?? (() => DateTime.UtcNow);
        CreatedAtUtc = DateTime.UtcNow;
    }

    public string Code { get; }
    public DateTime CreatedAtUtc { get; }
    public event Action? Changed;

    public AmsPhase Phase { get { lock (_gate) return _s.Phase; } }

    // ---- The lobby -----------------------------------------------------------------------

    public JoinResult JoinEmcee() => Run(() =>
    {
        if (_emceeToken is not null) return JoinResult.Fail("This game already has an emcee.");
        _emceeToken = Guid.NewGuid();
        return JoinResult.Success(_emceeToken.Value);
    });

    public Result Start(Guid token, string? teamA = null, string? teamB = null, int seconds = AmericaSaysRules.DefaultSeconds) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase != AmsPhase.Lobby) return Result.Fail("The game has already started.");
        if (!AmericaSaysRules.SecondsChoices.Contains(seconds)) return Result.Fail("Pick one of the clock lengths.");
        if (_content.Count < AmericaSaysRules.MinPuzzles)
            return Result.Fail($"The bank has {_content.Count} puzzles; a game needs at least {AmericaSaysRules.MinPuzzles}. Add some on the questions page.");

        _s.Names[0] = Clean(teamA, "Team A");
        _s.Names[1] = Clean(teamB, "Team B");
        _s.Seconds = seconds;
        BeginTurn(1, 0);
        return Result.Success;
    });

    // ---- A turn --------------------------------------------------------------------------

    private void BeginTurn(int round, int team)
    {
        _s.Round = round;
        _s.Team = team;
        _s.Player = 1;
        Load(Draw(round));
        _s.Allowance = _s.Seconds;
        _s.Used = 0;
        _s.RunningSince = null;
        _s.Penalties = 0;
        _s.StealStarted = false;
        _s.Phase = AmsPhase.Ready;
        _s.Message = $"Round {round}: {_s.Names[team]}, you're up!";
    }

    private AmsPuzzle Draw(int level)
    {
        // A bank that has run dry (lots of swaps) starts repeating rather than stopping the party.
        var puzzle = _content.Take(_rng, level, _seen) ?? _content.Take(_rng, level, [])!;
        _seen.Add(puzzle.Id);
        return puzzle;
    }

    private AmsPuzzle DrawBonus(int answers)
    {
        var puzzle = _content.TakeBonus(_rng, answers, _seen);
        if (puzzle is null) return Draw(2);
        _seen.Add(puzzle.Id);
        return puzzle;
    }

    private void Load(AmsPuzzle puzzle)
    {
        _s.Puzzle = puzzle;
        _s.Found = Enumerable.Repeat(None, puzzle.Answers.Count).ToArray();
    }

    /// <summary>A dud puzzle: deal another before it goes on the TV.</summary>
    public Result Swap(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase is not (AmsPhase.Ready or AmsPhase.TieReady)) return Result.Fail("It's too late to swap this one.");
        Load(Draw(_s.Phase == AmsPhase.TieReady ? 2 : _s.Round));
        return Result.Success;
    });

    /// <summary>Put the puzzle on the TV for the team to look at while the emcee reads it. The clock waits.</summary>
    public Result ShowPuzzle(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase is not (AmsPhase.Ready or AmsPhase.BonusReady)) return Result.Fail("There's no puzzle waiting.");
        Remember();
        if (_s.Phase == AmsPhase.Ready)
        {
            _s.Phase = AmsPhase.Peek;
            _content.MarkUsed(_s.Puzzle!.Id);
        }
        else
        {
            _s.Phase = AmsPhase.BonusPeek;
            _content.MarkUsed(_s.Bonus[_s.BonusAt].Id);
        }
        _s.Message = null;
        return Result.Success;
    });

    public Result StartClock(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase is not (AmsPhase.Peek or AmsPhase.BonusPeek)) return Result.Fail("The clock can't start now.");
        Remember();
        _s.Phase = _s.Phase == AmsPhase.Peek ? AmsPhase.Playing : AmsPhase.BonusPlay;
        _s.RunningSince = _now();
        _s.Message = null;
        return Result.Success;
    });

    public Result PauseClock(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (!OnTheClock) return Result.Fail("There is no clock to pause.");
        if (Expire()) return Result.Success;
        if (_s.RunningSince is null) _s.RunningSince = _now();
        else
        {
            _s.Used = Elapsed();
            _s.RunningSince = null;
        }
        return Result.Success;
    });

    /// <summary>The screens call this when their countdown reaches zero. It does nothing early.</summary>
    public Result TimeUp() => Run(() =>
        OnTheClock && Expire() ? Result.Success : Result.Fail("There is still time on the clock."));

    /// <summary>
    /// The emcee tapped an answer. <paramref name="screen"/> is the phase his phone was showing, so a tap that lands just as the clock runs out
    /// is never handed to the stealing team by accident.
    /// </summary>
    public Result Correct(Guid token, int index, AmsPhase screen) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (OnTheClock && Expire()) return Result.Success;
        if (screen != _s.Phase) return Result.Fail("The clock ran out just then. Use \"beat the buzzer\" if they got it in time.");
        return _s.Phase switch
        {
            AmsPhase.Playing => Found(index, _s.Team),
            AmsPhase.Steal => Found(index, 1 - _s.Team),
            AmsPhase.BonusPlay => BonusRight(index),
            _ => Result.Fail("Answers can't be marked now.")
        };
    });

    private Result Found(int index, int team)
    {
        if (index < 0 || index >= _s.Found.Length || _s.Found[index] != None) return Result.Fail("That one is already up.");
        Remember();
        _s.Found[index] = team;
        _s.Scores[team] += AmericaSaysRules.PointsPerRound * _s.Round;
        var stealing = _s.Phase == AmsPhase.Steal;
        if (stealing) _s.StealStarted = true;
        if (_s.Found.All(f => f != None))
        {
            if (!stealing) ClearBoard();
            else EndTurn($"{_s.Names[team]} stole the rest!");
        }
        return Result.Success;
    }

    private void ClearBoard()
    {
        var bonus = AmericaSaysRules.ClearBonusPerRound * _s.Round;
        _s.Scores[_s.Team] += bonus;
        EndTurn($"{_s.Names[_s.Team]} cleared the board: +{bonus:N0}!");
    }

    /// <summary>An answer said in time but tapped late: it goes to the team that was playing, as long as no steal has landed yet.</summary>
    public Result BeatTheBuzzer(Guid token, int index) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase != AmsPhase.Steal || _s.StealStarted) return Result.Fail("It's too late for that.");
        if (index < 0 || index >= _s.Found.Length || _s.Found[index] != None) return Result.Fail("That one is already up.");
        Remember();
        _s.Found[index] = _s.Team;
        _s.Scores[_s.Team] += AmericaSaysRules.PointsPerRound * _s.Round;
        if (_s.Found.All(f => f != None)) ClearBoard();
        return Result.Success;
    });

    /// <summary>A wrong guess: on the clock the turn moves to the next player; on a steal it ends the steal.</summary>
    public Result Wrong(Guid token, AmsPhase screen) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (OnTheClock && Expire()) return Result.Success;
        if (screen != _s.Phase) return Result.Fail("The clock ran out just then.");
        if (OnTheClock)
        {
            Remember();
            _s.Player = _s.Player % AmericaSaysRules.Players + 1;
            return Result.Success;
        }
        if (_s.Phase != AmsPhase.Steal) return Result.Fail("There's no guess to mark.");
        Remember();
        EndTurn($"{_s.Names[1 - _s.Team]}'s steal is over.");
        return Result.Success;
    });

    public Result OutOfTurn(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (!OnTheClock) return Result.Fail("There's no clock running.");
        if (Expire()) return Result.Success;
        Remember();
        _s.Allowance -= AmericaSaysRules.PenaltySeconds;
        _s.Penalties++;
        Expire();
        return Result.Success;
    });

    private void EndTurn(string message)
    {
        StopClock();
        _s.Phase = AmsPhase.TurnOver;
        _s.Message = message;
    }

    /// <summary>
    /// Show off one answer nobody got, picked by the emcee: after a turn, or after a lost bonus round. It pays nothing.
    /// </summary>
    public Result Reveal(Guid token, int index) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase == AmsPhase.TurnOver)
        {
            if (index < 0 || index >= _s.Found.Length || _s.Found[index] != None) return Result.Fail("That one is already up.");
            _s.Found[index] = Shown;
            return Result.Success;
        }
        if (_s.Phase != AmsPhase.BonusOver) return Result.Fail("Not yet.");
        var at = _s.BonusAt;
        if (index < 0 || index >= Needed(at) || !Hidden(at, index)) return Result.Fail("That one is already up.");
        _s.BonusShown[at] |= 1 << index;
        return Result.Success;
    });

    private bool Hidden(int puzzle, int index) => ((_s.BonusFound[puzzle] | _s.BonusShown[puzzle]) & (1 << index)) == 0;

    /// <summary>The next bonus puzzle, going round from the one on screen, that still has something hidden. Null when there is none.</summary>
    private int? NextToShow() => Enumerable.Range(1, AmericaSaysRules.BonusPuzzles - 1)
        .Select(step => (_s.BonusAt + step) % AmericaSaysRules.BonusPuzzles)
        .Where(puzzle => Enumerable.Range(0, Needed(puzzle)).Any(i => Hidden(puzzle, i)))
        .Cast<int?>().FirstOrDefault();

    /// <summary>After a lost bonus round, put the next puzzle with missed answers on the TV, still hidden.</summary>
    public Result NextMissed(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase != AmsPhase.BonusOver) return Result.Fail("Not yet.");
        if (NextToShow() is not { } next) return Result.Fail("There are no other missed answers.");
        GoToBonus(next);
        return Result.Success;
    });

    public Result Continue(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase != AmsPhase.TurnOver) return Result.Fail("The turn isn't over.");
        Remember();
        if (_s.Team == 0) BeginTurn(_s.Round, 1);
        else if (_s.Round < AmericaSaysRules.Rounds) BeginTurn(_s.Round + 1, 0);
        else if (_s.Scores[0] == _s.Scores[1])
        {
            Load(Draw(2));
            _s.Phase = AmsPhase.TieReady;
            _s.Message = "A tie! One player from each team to the mouse.";
        }
        else BeginBonus(_s.Scores[0] > _s.Scores[1] ? 0 : 1);
        return Result.Success;
    });

    // ---- The tiebreaker ------------------------------------------------------------------

    public Result ShowTiebreaker(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase != AmsPhase.TieReady) return Result.Fail("There's no tiebreaker waiting.");
        Remember();
        _content.MarkUsed(_s.Puzzle!.Id);
        _s.TieBuzzer = None;
        _s.Phase = AmsPhase.TieBuzz;
        _s.Message = $"Left click for {_s.Names[0]}, right click for {_s.Names[1]}.";
        return Result.Success;
    });

    /// <summary>A mouse click on the TV (or the emcee saying who was first). Only the first one counts.</summary>
    public Result Buzz(int team) => Run(() =>
    {
        if (_s.Phase != AmsPhase.TieBuzz || team is < 0 or >= AmericaSaysRules.Teams) return Result.Fail("It's not time to buzz.");
        Remember();
        _s.TieBuzzer = team;
        _s.Phase = AmsPhase.TieAnswer;
        _s.Message = $"{_s.Names[team]} buzzed in!";
        return Result.Success;
    });

    /// <summary>Right wins it for the team that buzzed; wrong hands the game to the other team.</summary>
    public Result JudgeTiebreaker(Guid token, bool right) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase != AmsPhase.TieAnswer) return Result.Fail("Nobody has buzzed.");
        Remember();
        BeginBonus(right ? _s.TieBuzzer : 1 - _s.TieBuzzer);
        return Result.Success;
    });

    // ---- The bonus round -----------------------------------------------------------------

    private void BeginBonus(int team)
    {
        _s.Winner = team;
        _s.Team = team;
        _s.Player = 1;
        _s.Bonus = Enumerable.Range(0, AmericaSaysRules.BonusPuzzles).Select(i => DrawBonus(Needed(i))).ToList();
        _s.BonusFound = new int[AmericaSaysRules.BonusPuzzles];
        _s.BonusShown = new int[AmericaSaysRules.BonusPuzzles];
        _s.BonusAt = 0;
        _s.PassUsed = false;
        _s.Passed = None;
        _s.Allowance = AmericaSaysRules.BonusSeconds;
        _s.Used = 0;
        _s.RunningSince = null;
        _s.Penalties = 0;
        _s.Phase = AmsPhase.BonusReady;
        _s.Message = $"{_s.Names[team]} wins and plays the bonus round!";
    }

    /// <summary>Bonus puzzle n (counting from 0) asks for its top n + 1 answers.</summary>
    private static int Needed(int puzzle) => puzzle + 1;

    private bool Solved(int puzzle) => _s.BonusFound[puzzle] == (1 << Needed(puzzle)) - 1;

    private Result BonusRight(int index)
    {
        var at = _s.BonusAt;
        if (index < 0 || index >= Needed(at) || (_s.BonusFound[at] & (1 << index)) != 0) return Result.Fail("That one is already up.");
        Remember();
        _s.BonusFound[at] |= 1 << index;
        if (!Solved(at))
        {
            _s.Message = null;
            return Result.Success;
        }
        // The clock stops the moment a puzzle is finished.
        StopClock();
        if (NextUnsolved() is null)
        {
            _s.Phase = AmsPhase.BonusOver;
            _s.Message = $"All ten! {_s.Names[_s.Team]} wins ${AmericaSaysRules.BonusPrize:N0}!";
        }
        else
        {
            _s.Phase = AmsPhase.BonusSolved;
            _s.Message = "Got it!";
        }
        return Result.Success;
    }

    /// <summary>The next puzzle still to solve, in order, with the passed one left until the others are done.</summary>
    private int? NextUnsolved() => Enumerable.Range(0, AmericaSaysRules.BonusPuzzles)
        .Where(i => !Solved(i)).OrderBy(i => i == _s.Passed).ThenBy(i => i).Cast<int?>().FirstOrDefault();

    /// <summary>After a solved puzzle, put the next one up for a look. The clock stays stopped.</summary>
    public Result NextBonus(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase != AmsPhase.BonusSolved || NextUnsolved() is not { } next) return Result.Fail("There's no next puzzle waiting.");
        Remember();
        GoToBonus(next);
        _s.Phase = AmsPhase.BonusPeek;
        _s.Message = null;
        return Result.Success;
    });

    private void GoToBonus(int puzzle)
    {
        _s.BonusAt = puzzle;
        _content.MarkUsed(_s.Bonus[puzzle].Id);
    }

    private bool CanPass => _s.Phase == AmsPhase.BonusPlay && !_s.PassUsed && _s.BonusAt < AmericaSaysRules.BonusPuzzles - 1;

    public Result Pass(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (OnTheClock && Expire()) return Result.Success;
        if (!CanPass) return Result.Fail("There's one pass, on the first three puzzles only.");
        Remember();
        _s.PassUsed = true;
        _s.Passed = _s.BonusAt;
        // Their one stop of the clock: the next puzzle goes up for a look, and waits.
        StopClock();
        GoToBonus(_s.BonusAt + 1);
        _s.Phase = AmsPhase.BonusPeek;
        _s.Message = null;
        return Result.Success;
    });

    public Result PlayAgain(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_s.Phase != AmsPhase.BonusOver) return Result.Fail("The game isn't over.");
        var old = _s;
        _s = new State { Names = old.Names, Seconds = old.Seconds };
        _history.Clear();
        BeginTurn(1, 0);
        return Result.Success;
    });

    // ---- Undo ----------------------------------------------------------------------------

    public Result Undo(Guid token) => Run(() =>
    {
        if (!IsEmcee(token)) return Result.Fail(NotEmcee);
        if (_history.Count == 0) return Result.Fail("There's nothing to undo.");
        var back = _history[^1];
        _history.RemoveAt(_history.Count - 1);

        // Undoing a tap must never rewind time. While the clock is going it just carries on; after the buzzer the tap comes off and the
        // time stays up. Only an undone penalty gives seconds back, and a turn that ended early comes back paused.
        var onClockThen = back.Phase is AmsPhase.Playing or AmsPhase.BonusPlay;
        var sameTurn = back.Round == _s.Round && back.Team == _s.Team;
        if (onClockThen && sameTurn && back.Phase == _s.Phase)
        {
            back.Used = _s.Used;
            back.RunningSince = _s.RunningSince;
        }
        else if (onClockThen && sameTurn && Left() <= 0.05 && back.Allowance <= _s.Allowance)
        {
            back.Used = back.Allowance;
            back.Phase = back.Phase == AmsPhase.Playing ? AmsPhase.Steal : AmsPhase.BonusOver;
            back.Message = _s.Message;
        }
        _s = back;
        return Result.Success;
    });

    // ---- The clock -----------------------------------------------------------------------

    private bool OnTheClock => _s.Phase is AmsPhase.Playing or AmsPhase.BonusPlay;

    private double Elapsed() => _s.Used + (_s.RunningSince is { } since ? (_now() - since).TotalSeconds : 0);

    private double Left() => Math.Max(0, _s.Allowance - Elapsed());

    private void StopClock()
    {
        _s.Used = Elapsed();
        _s.RunningSince = null;
    }

    /// <summary>If the clock has run out, move on. Call only while on the clock.</summary>
    private bool Expire()
    {
        if (Left() > 0.05) return false;
        StopClock();
        if (_s.Phase == AmsPhase.Playing)
        {
            _s.Phase = AmsPhase.Steal;
            _s.Message = $"Time! {_s.Names[1 - _s.Team]} can steal.";
        }
        else
        {
            _s.Phase = AmsPhase.BonusOver;
            _s.Message = "Time!";
        }
        return true;
    }

    // ---- Seats and the snapshot ----------------------------------------------------------

    public Seat GetSeat(Guid token)
    {
        lock (_gate) return _emceeToken == token ? new Seat(Role.Emcee) : new Seat(Role.Spectator);
    }

    public AmsSnapshot Snapshot()
    {
        lock (_gate)
        {
            var s = _s;
            var bonus = s.Phase is AmsPhase.BonusReady or AmsPhase.BonusPeek or AmsPhase.BonusPlay or AmsPhase.BonusSolved or AmsPhase.BonusOver;
            var question = "";
            IReadOnlyList<AmsSlot> slots = [];
            if (bonus)
            {
                var puzzle = s.Bonus[s.BonusAt];
                question = puzzle.Question;
                slots = puzzle.Answers.Take(Needed(s.BonusAt))
                    .Select((a, i) => new AmsSlot(i, !Hidden(s.BonusAt, i), (s.BonusShown[s.BonusAt] & (1 << i)) != 0 ? Shown : s.Team, a, Hint(a))).ToList();
            }
            else if (s.Phase != AmsPhase.Lobby && s.Puzzle is { } p)
            {
                var tie = s.Phase is AmsPhase.TieReady or AmsPhase.TieBuzz or AmsPhase.TieAnswer;
                question = p.Question;
                slots = p.Answers.Take(tie ? 1 : p.Answers.Count)
                    .Select((a, i) => new AmsSlot(i, s.Found[i] != None, s.Found[i], a, Hint(a))).ToList();
            }

            return new AmsSnapshot(
                Code, s.Phase, _emceeToken is not null,
                [.. s.Names], [.. s.Scores],
                s.Round, s.Team, s.Player, s.Seconds,
                s.Phase == AmsPhase.Lobby ? s.Seconds : Left(), s.RunningSince is not null, s.Penalties,
                question, slots,
                s.Phase == AmsPhase.Steal && !s.StealStarted, s.TieBuzzer, s.Winner,
                bonus
                    ? new AmsBonusInfo(s.BonusAt, Enumerable.Range(0, AmericaSaysRules.BonusPuzzles).Sum(i => int.PopCount(s.BonusFound[i])),
                        Needed(s.BonusAt), s.PassUsed, CanPass, Enumerable.Range(0, AmericaSaysRules.BonusPuzzles).All(Solved),
                        s.Phase == AmsPhase.BonusOver && NextToShow() is not null)
                    : null,
                s.Message, _history.Count > 0 && s.Phase != AmsPhase.Lobby);
        }
    }

    public static IReadOnlyList<AmsWordHint> Hint(string answer) =>
        answer.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Where(char.IsLetterOrDigit).ToArray())      // a quote mark or an & is never the clue
            .Where(w => w.Length > 0)
            .Select(w => new AmsWordHint(char.ToUpperInvariant(w[0]), w.Length)).ToList();

    // ---- Plumbing ------------------------------------------------------------------------

    private static string Clean(string? raw, string fallback)
    {
        var line = string.Join(' ', (raw ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length > AmericaSaysRules.NameMaxLength) line = line[..AmericaSaysRules.NameMaxLength].Trim();
        return line.Length > 0 ? line : fallback;
    }

    private void Remember()
    {
        var copy = _s.Clone();
        copy.Used = Elapsed();
        copy.RunningSince = null;
        _history.Add(copy);
        if (_history.Count > HistoryLimit) _history.RemoveAt(0);
    }

    private bool IsEmcee(Guid token) => _emceeToken is not null && _emceeToken == token;

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        lock (_gate) result = action();
        if (result.Ok) Changed?.Invoke();
        return result;
    }
}

/// <summary>Keeps every running America Says game in memory, findable by its short room code.</summary>
public sealed class AmericaSaysRoomManager(IAmericaSaysContent content)
{
    // No vowels, so a room code can never spell a word you'd rather not show on the big screen.
    private const string CodeAlphabet = "BCDFGHJKLMNPQRSTVWXZ";

    private readonly ConcurrentDictionary<string, AmericaSaysGame> _games = new(StringComparer.OrdinalIgnoreCase);

    public AmericaSaysGame Create()
    {
        foreach (var (old, game) in _games)
            if (game.CreatedAtUtc < DateTime.UtcNow.AddHours(-12)) _games.TryRemove(old, out _);

        while (true)
        {
            var code = new string(Enumerable.Range(0, 4).Select(_ => CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)]).ToArray());
            var game = new AmericaSaysGame(code, content);
            if (_games.TryAdd(code, game)) return game;
        }
    }

    public AmericaSaysGame? Find(string? code) =>
        code is not null && _games.TryGetValue(code.Trim(), out var game) ? game : null;
}
