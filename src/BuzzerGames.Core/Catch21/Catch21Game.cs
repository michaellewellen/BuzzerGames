using BuzzerGames.Core.CardSharks;
using BuzzerGames.Core.Jeopardy;

namespace BuzzerGames.Core.Catch21;

/// <summary>
/// One game of Catch 21 (the 2019 rules, with the family's changes).
///
///   Everyone starts a hand with one card. A right answer lets you freeze, or turn over the next card and keep it or give it to an
///   opponent who isn't frozen. Over 21 knocks you out; exactly 21 wins at once. A freeze has to beat every hand already frozen.
///   When only one player is left drawing, they draw until they beat the frozen hand or bust.
///
///   Hands 1 and 2 have all three. Two different winners play hand 3. One player winning both sends the other two to a high card
///   playoff to see who meets them. The winner of hand 3 plays the bonus with one power chip per hand won, plus one for making the final.
///
///   Bonus: three hands. Before each card, stop and take the money (once a hand is 21) or turn it over. A turned card must go in a
///   hand, or be thrown away with a chip; after a chip you have to turn the next one. Any bust loses it all.
///
/// Like the other games this knows nothing about web pages, and every public method takes one lock.
/// </summary>
public sealed class Catch21Game
{
    public const int PlayerSeats = 3;
    public const int NameMaxLength = 20;
    public const int FinalHand = 3;
    public static readonly IReadOnlyList<int> Payouts = [0, 2500, 5000, 25000];   // by the number of 21s

    private sealed class PlayerState
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid Token { get; } = Guid.NewGuid();
        public required string Name { get; init; }
        public List<Card> Cards { get; } = [];
        public bool Frozen { get; set; }
        public bool Busted { get; set; }
        public bool SittingOut { get; set; }
        public bool Missed { get; set; }
        public int HandsWon { get; set; }
        public int Total => Blackjack.Total(Cards);
        public bool Live => !Frozen && !Busted && !SittingOut;
    }

    private readonly object _gate = new();
    private readonly ICatch21QuestionSource _source;
    private readonly Random _rng;
    private readonly Func<List<Card>> _newDeck;

    private readonly List<PlayerState> _players = [];
    private Guid? _emceeToken;
    private string? _emceeName;
    private C21Phase _phase = C21Phase.Lobby;
    private int _hand;
    private bool _playoff;
    private List<Card> _deck = [];
    private C21Question? _question;
    private List<string> _options = [];
    private int _correct = -1;
    private readonly List<int> _crossed = [];
    private bool _buzzersOpen;
    private bool _answerShown;
    private PlayerState? _acting;
    private Card? _shown;
    private string? _message;
    private PlayerState? _handWinner;
    private PlayerState? _finalist;          // already through to hand 3 while the other two play off
    private PlayerState? _champion;
    private List<Card>[] _bonus = [];
    private int _chips;
    private bool _usedChip;
    private bool _bonusBusted;
    private int _winnings;

    public Catch21Game(string code, ICatch21QuestionSource source, Random? rng = null, Func<List<Card>>? deck = null)
    {
        Code = code;
        _source = source;
        _rng = rng ?? new Random();
        _newDeck = deck ?? (() => Blackjack.Shuffled(_rng));
    }

    public string Code { get; }
    public DateTime CreatedAtUtc { get; } = DateTime.UtcNow;
    public event Action? Changed;

    // ---- Lobby ---------------------------------------------------------------------------

    public JoinResult JoinEmcee(string name) => Run(() =>
    {
        if (_phase != C21Phase.Lobby) return JoinResult.Fail("The game has already started.");
        if (_emceeToken is not null) return JoinResult.Fail("This game already has an emcee.");
        if (Clean(name) is not { } clean) return JoinResult.Fail("Please enter a name.");
        _emceeToken = Guid.NewGuid();
        _emceeName = clean;
        return JoinResult.Success(_emceeToken.Value);
    });

    public JoinResult JoinPlayer(string name) => Run(() =>
    {
        if (_phase != C21Phase.Lobby) return JoinResult.Fail("The game has already started.");
        if (_players.Count >= PlayerSeats) return JoinResult.Fail("All three player seats are taken.");
        if (Clean(name) is not { } clean) return JoinResult.Fail("Please enter a name.");
        if (_players.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase)))
            return JoinResult.Fail("Someone is already using that name.");
        var player = new PlayerState { Name = clean };
        _players.Add(player);
        return JoinResult.Success(player.Token);
    });

    public Seat GetSeat(Guid token)
    {
        lock (_gate)
        {
            if (token == _emceeToken) return new(Role.Emcee);
            var p = _players.FirstOrDefault(x => x.Token == token);
            return p is null ? new(Role.Spectator) : new(Role.Player, p.Id);
        }
    }

    public Result Start() => Run(() =>
    {
        if (_phase != C21Phase.Lobby) return Result.Fail("The game has already started.");
        if (_emceeToken is null || _players.Count < PlayerSeats) return Result.Fail("We need 1 emcee and 3 players first.");
        Begin();
        return Result.Success;
    });

    public Result Restart(Guid token, bool samePlayers) => Run(() =>
    {
        if (token != _emceeToken) return Result.Fail("Only the emcee can do that.");
        if (_phase != C21Phase.GameOver) return Result.Fail("The game isn't over yet.");
        if (samePlayers) Begin();
        else
        {
            _players.Clear();
            _champion = null;
            _finalist = null;
            _bonus = [];
            _phase = C21Phase.Lobby;
        }
        return Result.Success;
    });

    public Result ResetQuestions(Guid token) => Run(() =>
    {
        if (token != _emceeToken) return Result.Fail("Only the emcee can do that.");
        _source.ResetUsed();
        return Result.Success;
    });

    // ---- Questions -----------------------------------------------------------------------

    public Result OpenBuzzers(Guid token) => Run(() =>
    {
        if (token != _emceeToken) return Result.Fail("Only the emcee can do that.");
        if (_phase != C21Phase.Question) return Result.Fail("There's no question up.");
        _buzzersOpen = true;
        return Result.Success;
    });

    /// <summary>A player buzzes. The emcee can buzz for one by passing their id.</summary>
    public Result Buzz(Guid token, Guid? forPlayer = null) => Run(() =>
    {
        var player = Who(token, forPlayer);
        if (player is null) return Result.Fail("You aren't playing.");
        if (_phase != C21Phase.Question) return Result.Fail("Too slow!");
        if (!_buzzersOpen) return Result.Fail("Wait for the whole question.");
        if (!player.Live) return Result.Fail("You're not drawing cards in this hand.");
        if (player.Missed) return Result.Fail("You already missed this one.");
        _acting = player;
        _phase = C21Phase.Answering;
        return Result.Success;
    });

    public Result Answer(Guid token, int index) => Run(() =>
    {
        if (_phase != C21Phase.Answering || _acting is null) return Result.Fail("Nobody is answering right now.");
        if (token != _acting.Token && token != _emceeToken) return Result.Fail("It isn't your turn.");
        if (index < 0 || index >= _options.Count || _crossed.Contains(index)) return Result.Fail("Pick one of the answers that's left.");

        if (index == _correct)
        {
            _answerShown = true;
            _message = $"{_acting.Name} is right!";
            if (_playoff)
            {
                _shown = Draw();
                _phase = C21Phase.PlayoffCard;
            }
            else _phase = C21Phase.Decide;
            return Result.Success;
        }

        _acting.Missed = true;
        _crossed.Add(index);
        _message = $"No, {_acting.Name}.";
        _acting = null;
        if (_players.Any(p => p.Live && !p.Missed)) _phase = C21Phase.Question;   // buzzers stay open for the others
        else NobodyGets();
        return Result.Success;
    });

    /// <summary>The emcee gives up on a question nobody wants.</summary>
    public Result NoAnswer(Guid token) => Run(() =>
    {
        if (token != _emceeToken) return Result.Fail("Only the emcee can do that.");
        if (_phase is not (C21Phase.Question or C21Phase.Answering)) return Result.Fail("There's no question up.");
        _acting = null;
        NobodyGets();
        return Result.Success;
    });

    public Result Continue(Guid token) => Run(() =>
    {
        if (token != _emceeToken) return Result.Fail("Only the emcee can do that.");
        switch (_phase)
        {
            case C21Phase.NobodyGotIt: Ask(); break;
            case C21Phase.HandOver: AfterHand(); break;
            case C21Phase.PlayoffOver: StartHand(FinalHand, [_finalist!, _handWinner!]); break;
            default: return Result.Fail("There's nothing to continue.");
        }
        return Result.Success;
    });

    // ---- Cards ---------------------------------------------------------------------------

    public Result Freeze(Guid token) => Run(() =>
    {
        if (_phase is not (C21Phase.Decide or C21Phase.Kept)) return Result.Fail("You can't freeze right now.");
        if (!MayAct(token)) return Result.Fail("It isn't your turn.");
        if (!CanFreeze(_acting!)) return Result.Fail($"You have to freeze higher than {HighestFrozen()}.");
        var player = _acting!;
        player.Frozen = true;
        if (!SettleHand($"{player.Name} freezes on {player.Total}.")) Ask();
        return Result.Success;
    });

    /// <summary>After keeping a card: don't freeze, carry on.</summary>
    public Result StayIn(Guid token) => Run(() =>
    {
        if (_phase != C21Phase.Kept) return Result.Fail("There's nothing to pass up.");
        if (!MayAct(token)) return Result.Fail("It isn't your turn.");
        Ask();
        return Result.Success;
    });

    public Result TurnCard(Guid token) => Run(() =>
    {
        if (_phase != C21Phase.Decide) return Result.Fail("You can't turn a card right now.");
        if (!MayAct(token)) return Result.Fail("It isn't your turn.");
        _shown = Draw();
        _message = $"{_acting!.Name} turns a {_shown}.";
        _phase = C21Phase.CardShown;
        return Result.Success;
    });

    public Result Keep(Guid token) => Run(() =>
    {
        if (_phase != C21Phase.CardShown) return Result.Fail("There's no card to keep.");
        if (!MayAct(token)) return Result.Fail("It isn't your turn.");
        var player = _acting!;
        var card = _shown!.Value;
        _shown = null;
        if (Take(player, card, $"{player.Name} keeps the {card}.")) return Result.Success;
        // Still drawing after keeping it: they get a chance to freeze.
        if (player.Live) _phase = C21Phase.Kept;
        else Ask();
        return Result.Success;
    });

    public Result Give(Guid token, Guid targetId) => Run(() =>
    {
        if (_phase != C21Phase.CardShown) return Result.Fail("There's no card to give.");
        if (!MayAct(token)) return Result.Fail("It isn't your turn.");
        var target = _players.FirstOrDefault(p => p.Id == targetId);
        if (target is null || target == _acting || !target.Live) return Result.Fail("You can't give it to them.");
        var card = _shown!.Value;
        _shown = null;
        if (!Take(target, card, $"{_acting!.Name} gives the {card} to {target.Name}.")) Ask();
        return Result.Success;
    });

    /// <summary>The last player standing turns their next card.</summary>
    public Result DrawLast(Guid token) => Run(() =>
    {
        if (_phase != C21Phase.LastPlayer) return Result.Fail("It isn't time for that.");
        if (!MayAct(token)) return Result.Fail("It isn't your turn.");
        var card = Draw();
        Take(_acting!, card, $"{_acting!.Name} draws the {card}.");
        return Result.Success;
    });

    /// <summary>High card playoff: keep the top card, or hand it over and take the next one.</summary>
    public Result PlayoffChoose(Guid token, bool keep) => Run(() =>
    {
        if (_phase != C21Phase.PlayoffCard) return Result.Fail("There's no playoff card up.");
        if (!MayAct(token)) return Result.Fail("It isn't your turn.");
        var mine = _acting!;
        var theirs = _players.First(p => p != mine && p != _finalist);
        var first = _shown!.Value;
        var second = Draw();
        _shown = null;
        mine.Cards.Clear();
        theirs.Cards.Clear();
        mine.Cards.Add(keep ? first : second);
        theirs.Cards.Add(keep ? second : first);
        _acting = null;

        var a = mine.Cards[0].Rank;
        var b = theirs.Cards[0].Rank;
        if (a == b)
        {
            _message = "A tie! Another question.";
            _handWinner = null;
            _phase = C21Phase.NobodyGotIt;
            _answerShown = true;
        }
        else
        {
            _handWinner = a > b ? mine : theirs;
            _message = $"{_handWinner.Name} has the high card and goes to the final.";
            _phase = C21Phase.PlayoffOver;
        }
        return Result.Success;
    });

    // ---- Bonus ---------------------------------------------------------------------------

    public Result BonusTurn(Guid token) => Run(() =>
    {
        if (_phase != C21Phase.BonusReady) return Result.Fail("It isn't time for a card.");
        if (!MayBonus(token)) return Result.Fail("It isn't your bonus round.");
        _shown = Draw();
        _phase = C21Phase.BonusCard;
        _message = null;
        return Result.Success;
    });

    public Result BonusPlace(Guid token, int hand) => Run(() =>
    {
        if (_phase != C21Phase.BonusCard) return Result.Fail("There's no card to place.");
        if (!MayBonus(token)) return Result.Fail("It isn't your bonus round.");
        if (hand < 0 || hand >= _bonus.Length) return Result.Fail("Pick one of the three hands.");
        if (Blackjack.Total(_bonus[hand]) == 21) return Result.Fail("That hand is already 21.");
        _bonus[hand].Add(_shown!.Value);
        _shown = null;
        _usedChip = false;

        if (Blackjack.Total(_bonus[hand]) > 21)
        {
            _bonusBusted = true;
            EndBonus(0, "Bust! The money is gone.");
        }
        else if (TwentyOnes() == 3) EndBonus(Payouts[3], "Three 21s!");
        else _phase = C21Phase.BonusReady;
        return Result.Success;
    });

    public Result BonusDiscard(Guid token) => Run(() =>
    {
        if (_phase != C21Phase.BonusCard) return Result.Fail("There's no card to throw away.");
        if (!MayBonus(token)) return Result.Fail("It isn't your bonus round.");
        if (_chips == 0) return Result.Fail("No power chips left.");
        _chips--;
        _usedChip = true;
        _message = $"A power chip throws away the {_shown}.";
        _shown = null;
        _phase = C21Phase.BonusReady;
        return Result.Success;
    });

    public Result BonusStop(Guid token) => Run(() =>
    {
        if (!CanStop()) return Result.Fail("You need a 21, and you can't stop right after using a chip.");
        if (!MayBonus(token)) return Result.Fail("It isn't your bonus round.");
        var won = Payouts[TwentyOnes()];
        EndBonus(won, $"{_champion!.Name} takes the money.");
        return Result.Success;
    });

    // ---- Snapshot ------------------------------------------------------------------------

    public C21Snapshot Snapshot()
    {
        lock (_gate)
        {
            var pool = _source.Pool();
            var players = _players.Select(p => new C21PlayerInfo(p.Id, p.Name, [.. p.Cards], p.Total, p.Frozen, p.Busted,
                p.SittingOut, p.Missed, p == _acting, p.HandsWon)).ToList();
            var targets = _phase == C21Phase.CardShown ? _players.Where(p => p != _acting && p.Live).Select(p => p.Id).ToList() : [];
            var asking = _question is not null && _champion is null && _phase is not (C21Phase.Lobby or C21Phase.HandOver or C21Phase.PlayoffOver);
            return new C21Snapshot(Code, _phase, _emceeName, players, _hand, _playoff,
                asking ? _question!.Text : null, asking ? [.. _options] : [], [.. _crossed], _correct, _answerShown, _buzzersOpen,
                _acting?.Id, _shown, _phase is C21Phase.Decide or C21Phase.Kept && CanFreeze(_acting!), targets, _message,
                _phase is C21Phase.HandOver or C21Phase.PlayoffOver ? _handWinner?.Id : null, _champion?.Id,
                _bonus.Select(h => (IReadOnlyList<Card>)h.ToList()).ToList(), _chips, CanStop(),
                _phase == C21Phase.GameOver ? _winnings : Payouts[TwentyOnes()], _bonusBusted,
                _phase == C21Phase.Lobby && _emceeToken is not null && _players.Count == PlayerSeats, pool.Total, pool.Fresh);
        }
    }

    // ---- Inside --------------------------------------------------------------------------

    private void Begin()
    {
        foreach (var p in _players) p.HandsWon = 0;
        _champion = null;
        _finalist = null;
        _bonus = [];
        _chips = 0;
        _bonusBusted = false;
        _winnings = 0;
        StartHand(1, _players);
    }

    private void StartHand(int hand, IReadOnlyList<PlayerState> who)
    {
        _hand = hand;
        _playoff = false;
        _handWinner = null;
        _deck = _newDeck();
        foreach (var p in _players)
        {
            p.Cards.Clear();
            p.Frozen = p.Busted = false;
            p.SittingOut = !who.Contains(p);
            if (!p.SittingOut) p.Cards.Add(Draw());
        }
        Ask();
    }

    private void Ask()
    {
        _question = _source.Next(_rng);
        _options = [_question.Answer, .. _question.Wrong];
        for (var i = _options.Count - 1; i > 0; i--)
        {
            var j = _rng.Next(i + 1);
            (_options[i], _options[j]) = (_options[j], _options[i]);
        }
        _correct = _options.IndexOf(_question.Answer);
        _crossed.Clear();
        foreach (var p in _players) p.Missed = false;
        _buzzersOpen = false;
        _answerShown = false;
        _acting = null;
        _shown = null;
        _phase = C21Phase.Question;
    }

    private void NobodyGets()
    {
        _answerShown = true;
        _message = "Nobody got it.";
        _phase = C21Phase.NobodyGotIt;
    }

    /// <summary>Puts a card in a hand and sees whether that ends things. True if it did (or moved on to the last player).</summary>
    private bool Take(PlayerState p, Card card, string what)
    {
        p.Cards.Add(card);
        if (p.Total > 21) p.Busted = true;
        _message = what + (p.Busted ? $" {p.Name} busts!" : "");
        if (p.Total == 21) { WinHand(p, $"{what} 21! {p.Name} wins the hand."); return true; }
        return SettleHand(_message);
    }

    /// <summary>Checks for a winner, or for a single player left who has to chase. False means the questions carry on.</summary>
    private bool SettleHand(string what)
    {
        _message = what;
        var live = _players.Where(p => p.Live).ToList();
        var frozen = _players.Where(p => p.Frozen).OrderByDescending(p => p.Total).ToList();
        if (live.Count >= 2) return false;
        if (live.Count == 0) { WinHand(frozen[0], $"{what} {frozen[0].Name} wins the hand."); return true; }

        var last = live[0];
        if (frozen.Count == 0 || last.Total > frozen[0].Total) { WinHand(last, $"{what} {last.Name} wins the hand."); return true; }
        _acting = last;
        _phase = C21Phase.LastPlayer;
        return true;
    }

    private void WinHand(PlayerState winner, string message)
    {
        winner.HandsWon++;
        _handWinner = winner;
        _acting = null;
        _message = message;
        _phase = C21Phase.HandOver;
    }

    private void AfterHand()
    {
        var winner = _handWinner!;
        if (_hand == 1) StartHand(2, _players);
        else if (_hand == 2)
        {
            var winners = _players.Where(p => p.HandsWon > 0).ToList();
            if (winners.Count == 2) StartHand(FinalHand, winners);
            else StartPlayoff(winner);
        }
        else StartBonus(winner);
    }

    private void StartPlayoff(PlayerState finalist)
    {
        _finalist = finalist;
        _playoff = true;
        _handWinner = null;
        _deck = _newDeck();
        foreach (var p in _players)
        {
            p.Cards.Clear();
            p.Frozen = p.Busted = false;
            p.SittingOut = p == finalist;
        }
        Ask();
    }

    private void StartBonus(PlayerState champion)
    {
        _champion = champion;
        _chips = champion.HandsWon + 1;     // one per hand won, plus one for making the final
        _usedChip = false;
        _deck = _newDeck();
        foreach (var p in _players) { p.Cards.Clear(); p.Frozen = p.Busted = false; }
        _bonus = [[Draw()], [Draw()], [Draw()]];
        _message = $"{champion.Name} wins the match with {_chips} power chips.";
        _phase = C21Phase.BonusReady;
    }

    private void EndBonus(int won, string message)
    {
        _winnings = won;
        _message = message;
        _shown = null;
        _phase = C21Phase.GameOver;
    }

    private int TwentyOnes() => _bonus.Count(h => Blackjack.Total(h) == 21);
    private bool CanStop() => _phase == C21Phase.BonusReady && !_usedChip && TwentyOnes() > 0;

    private Card Draw()
    {
        if (_deck.Count == 0) _deck = _newDeck();
        var card = _deck[^1];
        _deck.RemoveAt(_deck.Count - 1);
        return card;
    }

    private int HighestFrozen() => _players.Where(p => p.Frozen).Select(p => p.Total).DefaultIfEmpty(0).Max();
    private bool CanFreeze(PlayerState p) => p.Live && p.Total > HighestFrozen();
    private bool MayAct(Guid token) => _acting is not null && (token == _acting.Token || token == _emceeToken);
    private bool MayBonus(Guid token) => _champion is not null && (token == _champion.Token || token == _emceeToken);

    private PlayerState? Who(Guid token, Guid? forPlayer) =>
        token == _emceeToken ? _players.FirstOrDefault(p => p.Id == forPlayer) : _players.FirstOrDefault(p => p.Token == token);

    private static string? Clean(string? raw)
    {
        var clean = (raw ?? "").Trim();
        if (clean.Length == 0) return null;
        return clean.Length > NameMaxLength ? clean[..NameMaxLength].Trim() : clean;
    }

    private T Run<T>(Func<T> action) where T : IResult
    {
        T result;
        lock (_gate) result = action();
        if (result.Ok) Changed?.Invoke();
        return result;
    }
}
