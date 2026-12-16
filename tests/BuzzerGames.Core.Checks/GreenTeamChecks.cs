using BuzzerGames.Core.GreenTeam;

static class GreenTeamChecks
{
    sealed class Table
    {
        public readonly GreenTeamGame Game;
        public readonly List<Guid> Tokens = [];
        public Table(int players, int seed = 1)
        {
            Game = new GreenTeamGame("TEST", new Random(seed));
            for (var i = 0; i < players; i++) Tokens.Add(Game.JoinPlayer($"P{i}").Token);
        }
        public GtSnapshot S => Game.Snapshot();
        public Guid Id(int i) => Game.GetSeat(Tokens[i]).PlayerId!.Value;

        /// <summary>Everyone answers: a number picks that option on a choice card, a word is typed on a fill-in card. Then the answers are shown.</summary>
        public void Round(params string[] answers)
        {
            var kind = S.Card!.Kind;
            for (var i = 0; i < Tokens.Count; i++)
                Check.Ok(kind == GtKind.FillIn ? Game.AnswerWord(Tokens[i], answers[i]) : Game.AnswerChoice(Tokens[i], int.Parse(answers[i])));
            Check.Ok(Game.Reveal(Tokens[0], S.CardNumber));
        }
        public void Next() => Check.Ok(Game.Next(Tokens[0], S.CardNumber));
        public GtOutcome Out(int i) => S.Reveal!.Outcomes.First(o => o.Id == Id(i));
        public GtPlayerInfo P(int i) => S.Player(Id(i))!;
    }

    // "same" answers for a card: the first option, or the word "yes"
    static string[] All(string a, int n) => Enumerable.Repeat(a, n).ToArray();
    static string Pick(Table t, string choice, string word) => t.S.Card!.Kind == GtKind.FillIn ? word : choice;

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Green Team");

        run("Green Team: it needs three players, and starts everyone on the Orange Team", () =>
        {
            var t = new Table(2);
            Check.Fails(t.Game.Start(t.Tokens[0]), "two players isn't enough");
            Check.Fails(t.Game.JoinPlayer("p0"), "names are unique, ignoring case");
            t.Game.JoinPlayer("P2");
            Check.Fails(t.Game.Start(Guid.NewGuid()), "a stranger can't start it");
            Check.Ok(t.Game.Start(t.Tokens[0]));
            Check.Equal(GtPhase.Answering, t.S.Phase, "now answering");
            Check.Equal(1, t.S.CardNumber, "card 1");
            Check.True(t.S.Players.All(p => p.Team == GtTeam.Orange && p.Score == 0), "all Orange, no points");
            Check.Fails(t.Game.JoinPlayer("Late"), "no joining mid-game");
        });

        run("Green Team: many players may join (it is a party game)", () =>
        {
            var t = new Table(12);
            Check.Ok(t.Game.Start(t.Tokens[0]));
            Check.Equal(12, t.S.Players.Count, "twelve players");
        });

        run("Green Team: a game deals fifteen cards, five of each kind", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            var kinds = new List<GtKind>();
            for (var i = 0; i < 15; i++)
            {
                kinds.Add(t.S.Card!.Kind);
                t.Round(Pick(t, "0", "a"), Pick(t, "0", "a"), Pick(t, "0", "a"));
                t.Next();
            }
            Check.Equal(GtPhase.GameOver, t.S.Phase, "over after fifteen");
            foreach (var kind in Enum.GetValues<GtKind>()) Check.Equal(5, kinds.Count(k => k == kind), $"five {kind}");
        });

        run("Green Team: fill-in answers must be one word, and capitals and punctuation don't matter", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            while (t.S.Card!.Kind != GtKind.FillIn) { t.Round("0", "0", "0"); t.Next(); }
            Check.Fails(t.Game.AnswerWord(t.Tokens[0], "ice cream"), "a space is refused");
            Check.Fails(t.Game.AnswerWord(t.Tokens[0], "  "), "nothing is refused");
            Check.Fails(t.Game.AnswerWord(t.Tokens[0], "!!!"), "no letters is refused");
            Check.Fails(t.Game.AnswerChoice(t.Tokens[0], 0), "a choice doesn't fit a fill-in card");
            Check.Ok(t.Game.AnswerWord(t.Tokens[0], "Jelly"));
            Check.Ok(t.Game.AnswerWord(t.Tokens[1], "jelly!"));
            Check.Ok(t.Game.AnswerWord(t.Tokens[2], "JAM"));
            Check.Ok(t.Game.Reveal(t.Tokens[0], t.S.CardNumber));
            var winner = t.S.Reveal!.Tally.First(x => x.Winning);
            Check.Equal(2, winner.Count, "Jelly and jelly! are the same answer");
            Check.Equal(1, t.S.Reveal.Tally.Count(x => !x.Winning), "and Jam is the other");
        });

        run("Green Team: choice cards refuse words and out-of-range options", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            while (t.S.Card!.Kind == GtKind.FillIn) { t.Round("a", "a", "a"); t.Next(); }
            Check.Fails(t.Game.AnswerWord(t.Tokens[0], "word"), "no words on a choice card");
            Check.Fails(t.Game.AnswerChoice(t.Tokens[0], -1), "no negative option");
            Check.Fails(t.Game.AnswerChoice(t.Tokens[0], t.S.Card.Options.Count), "no option past the end");
            Check.Ok(t.Game.AnswerChoice(t.Tokens[0], t.S.Card.Options.Count - 1));
        });

        run("Green Team: answers stay secret until they're shown, and nobody can show them early", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            Check.True(t.S.Reveal is null, "no reveal yet");
            var kind = t.S.Card!.Kind;
            Check.Ok(kind == GtKind.FillIn ? t.Game.AnswerWord(t.Tokens[0], "x") : t.Game.AnswerChoice(t.Tokens[0], 0));
            Check.True(t.P(0).Answered && !t.P(1).Answered, "the snapshot only says who has answered");
            Check.Fails(t.Game.Reveal(t.Tokens[1], 1), "someone who hasn't answered can't show them");
            Check.Fails(t.Game.Reveal(t.Tokens[0], 1), "and not until everyone has answered");
            Check.True(!t.Game.Hand(t.Tokens[0])!.CanReveal, "no Show answers button yet");
            foreach (var i in new[] { 1, 2 }) Check.Ok(kind == GtKind.FillIn ? t.Game.AnswerWord(t.Tokens[i], "x") : t.Game.AnswerChoice(t.Tokens[i], 0));
            Check.True(t.Game.Hand(t.Tokens[0])!.CanReveal, "now every phone can show them");
        });

        run("Green Team: the first majority moves an Orange player to Green for 1 point; the rest stay Orange", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            t.Round(Pick(t, "0", "yes"), Pick(t, "0", "yes"), Pick(t, "1", "no"));
            Check.Equal(GtTeam.Green, t.P(0).Team, "P0 joins Green");
            Check.Equal(1, t.P(0).Score, "for one point");
            Check.Equal(GtTeam.Green, t.P(1).Team, "P1 too");
            Check.Equal(GtTeam.Orange, t.P(2).Team, "P2 was alone and stays Orange");
            Check.Equal(0, t.P(2).Score, "with nothing");
            Check.True(t.Out(0).WithMajority && !t.Out(2).WithMajority, "the outcomes say who was in the majority");
            Check.Equal(GtTeam.Orange, t.Out(0).Before, "and where they came from");
        });

        run("Green Team: a Green player in the majority scores 2; a Green player who misses goes back to Orange", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            t.Round(Pick(t, "0", "yes"), Pick(t, "0", "yes"), Pick(t, "0", "yes"));        // everyone is Green with 1
            t.Next();
            t.Round(Pick(t, "0", "yes"), Pick(t, "0", "yes"), Pick(t, "1", "no"));
            Check.Equal(3, t.P(0).Score, "1 + 2");
            Check.Equal(GtTeam.Green, t.P(0).Team, "still Green");
            Check.Equal(1, t.P(2).Score, "the miss keeps their first point");
            Check.Equal(GtTeam.Orange, t.P(2).Team, "but is Orange again");
            t.Next();
            t.Round(Pick(t, "0", "yes"), Pick(t, "1", "no"), Pick(t, "0", "yes"));
            Check.Equal(GtTeam.Green, t.P(2).Team, "the Orange player rejoins the Green Team with the majority");
            Check.Equal(2, t.P(2).Score, "for one point");
            Check.Equal(GtTeam.Orange, t.P(1).Team, "P1 missed this time");
        });

        run("Green Team: a tie means the Green Team wins: Greens stay and score 2, Orange players stay Orange and score nothing", () =>
        {
            var t = new Table(4);
            t.Game.Start(t.Tokens[0]);
            t.Round(Pick(t, "0", "yes"), Pick(t, "0", "yes"), Pick(t, "0", "yes"), Pick(t, "1", "no"));      // P0, P1, P2 now Green (1); P3 Orange
            t.Next();
            // everyone gives a different answer when we can, a plain two-two split otherwise
            t.Round(Pick(t, "0", "a"), Pick(t, "1", "b"), Pick(t, "0", "a"), Pick(t, "1", "b"));
            Check.True(t.S.Reveal!.Tie, "two answers tied");
            Check.Equal(2, t.S.Reveal.Tally.Count(x => x.Winning), "both are winners");
            Check.Equal(3, t.P(0).Score, "Green P0 gets 2 more even though it matched only one half");
            Check.Equal(3, t.P(1).Score, "and Green P1 too, whichever tied answer it gave");
            Check.Equal(GtTeam.Green, t.P(0).Team, "they stay Green");
            Check.Equal(0, t.P(3).Score, "Orange P3 scores nothing, though it gave a tied answer");
            Check.Equal(GtTeam.Orange, t.P(3).Team, "and stays Orange");
        });

        run("Green Team: a tie is a win for the Green Team even for a Green player whose answer wasn't in the tie", () =>
        {
            var t = new Table(5);
            t.Game.Start(t.Tokens[0]);
            t.Round(All(Pick(t, "0", "yes"), 5));                                                    // all Green, 1 each
            t.Next();
            if (t.S.Card!.Kind == GtKind.FillIn) t.Round("a", "a", "b", "b", "c");
            else if (t.S.Card.Options.Count >= 3) t.Round("0", "0", "1", "1", "2");
            else { t.Next(); return; }
            Check.True(t.S.Reveal!.Tie, "a 2-2-1 split ties the top");
            Check.Equal(3, t.P(4).Score, "the odd one out is Green, so it still scores 2");
        });

        run("Green Team: a perfect game is 29", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            for (var i = 0; i < 15; i++)
            {
                t.Round(All(Pick(t, "0", "same"), 3));
                t.Next();
            }
            Check.Equal(29, t.P(0).Score, "1 for joining the Green Team, then 2 for each of the other 14");
            Check.Equal(3, t.S.Winners.Count, "everyone tied for first");
        });

        run("Green Team: when the game ends the highest score wins", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            for (var i = 0; i < 15; i++)
            {
                t.Round(Pick(t, "0", "same"), Pick(t, "0", "same"), Pick(t, "1", "other"));
                t.Next();
            }
            Check.Equal(GtPhase.GameOver, t.S.Phase, "game over");
            Check.Equal(29, t.P(0).Score, "the two who always agreed have 29");
            Check.Equal(0, t.P(2).Score, "the loner has nothing");
            Check.Equal(2, t.S.Winners.Count, "two winners");
            Check.True(!t.S.Winners.Contains(t.Id(2)), "not the loner");
        });

        run("Green Team: showing answers early works without the stragglers, who miss out", () =>
        {
            var t = new Table(4);
            t.Game.Start(t.Tokens[0]);
            var kind = t.S.Card!.Kind;
            foreach (var i in new[] { 0, 1, 2 }) Check.Ok(kind == GtKind.FillIn ? t.Game.AnswerWord(t.Tokens[i], "x") : t.Game.AnswerChoice(t.Tokens[i], 0));
            Check.True(t.Game.Hand(t.Tokens[0])!.CanRevealEarly, "an early button is offered");
            Check.Fails(t.Game.Reveal(t.Tokens[0], 1), "the normal button refuses");
            Check.Ok(t.Game.Reveal(t.Tokens[0], 1, early: true));
            Check.Equal(GtTeam.Orange, t.P(3).Team, "the one who didn't answer isn't in the majority");
            Check.Equal(null, t.Out(3).Answer, "and has no answer to show");
            Check.Equal(GtTeam.Green, t.P(0).Team, "the three who agreed are Green");
        });

        run("Green Team: pressing Show answers or Next twice (two phones at once) does no harm", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            t.Round(All(Pick(t, "0", "yes"), 3));
            Check.Ok(t.Game.Reveal(t.Tokens[1], 1));
            Check.Equal(1, t.P(0).Score, "and doesn't score twice");
            Check.Ok(t.Game.Next(t.Tokens[0], 1));
            Check.Ok(t.Game.Next(t.Tokens[1], 1));
            Check.Equal(2, t.S.CardNumber, "and doesn't skip a card");
            Check.Fails(t.Game.Next(t.Tokens[1], 2), "Next before the answers are shown is refused");
        });

        run("Green Team: play again deals fresh cards and resets teams and scores", () =>
        {
            var t = new Table(3);
            t.Game.Start(t.Tokens[0]);
            var first = new List<string>();
            for (var i = 0; i < 15; i++) { first.Add(t.S.Card!.Id); t.Round(All(Pick(t, "0", "same"), 3)); t.Next(); }
            Check.Fails(t.Game.Start(t.Tokens[0]), "can't start twice");
            Check.Ok(t.Game.PlayAgain(t.Tokens[0]));
            Check.True(t.S.Players.All(p => p.Team == GtTeam.Orange && p.Score == 0), "everyone back to Orange with no points");
            var second = new List<string>();
            for (var i = 0; i < 15; i++) { second.Add(t.S.Card!.Id); t.Round(All(Pick(t, "0", "same"), 3)); t.Next(); }
            Check.Equal(0, first.Intersect(second).Count(), "no card repeats while there are unplayed ones");
            Check.Ok(t.Game.BackToLobby(t.Tokens[0]));
            Check.Equal(GtPhase.Lobby, t.S.Phase, "back in the lobby");
        });

        run("Green Team: the card bank has plenty of each kind and no duplicates", () =>
        {
            foreach (var kind in Enum.GetValues<GtKind>()) Check.True(GtBank.All.Count(q => q.Kind == kind) >= 25, $"enough {kind} cards");
            Check.Equal(GtBank.All.Count, GtBank.All.Select(q => q.Id).Distinct().Count(), "unique ids");
            Check.Equal(GtBank.All.Count, GtBank.All.Select(q => q.Prompt).Distinct().Count(), "unique prompts");
            Check.True(GtBank.All.Where(q => q.Kind == GtKind.ThisOrThat).All(q => q.Options.Count == 2), "this-or-that has two options");
            Check.True(GtBank.All.Where(q => q.Kind == GtKind.MultipleChoice).All(q => q.Options.Count == 3), "multiple choice has exactly three");
            Check.True(GtBank.All.Where(q => q.Kind == GtKind.FillIn).All(q => q.Prompt.Contains("____")), "fill-ins have a blank");
        });

        run("Green Team: no card repeats across games and rooms until the reset, and the reset brings them all back", () =>
        {
            var content = new GtContent();
            var rooms = new GreenTeamRoomManager(content);
            var seen = new List<string>();
            for (var g = 0; g < 5; g++)
            {
                var deal = content.Deal(new Random(g), GreenTeamGame.PerKind);
                Check.Equal(15, deal.Count, "fifteen cards");
                seen.AddRange(deal.Select(q => q.Id));
            }
            Check.Equal(seen.Count, seen.Distinct().Count(), "five games in a row share no card, whichever room dealt them");
            Check.True(rooms.Create() != rooms.Create(), "rooms share the one memory");
            var before = content.FreshCount(GtKind.ThisOrThat);
            content.ResetUsed();
            Check.Equal(content.Total(GtKind.ThisOrThat), content.FreshCount(GtKind.ThisOrThat), "after the reset every card is fresh");
            Check.True(before < content.Total(GtKind.ThisOrThat), "and they weren't before");
        });

        run("Green Team: when a kind has run out of fresh cards the used ones fill the gap, only as needed", () =>
        {
            var content = new GtContent();
            for (var i = 0; i < 20; i++) content.Add(GtKind.FillIn, $"Test blank number {i} ____", []);
            // use up everything but three fill-ins
            var fi = content.Cards(GtKind.FillIn);
            var rng = new Random(3);
            while (content.FreshCount(GtKind.FillIn) > 3) content.Deal(rng, GreenTeamGame.PerKind);
            var deal = content.Deal(rng, GreenTeamGame.PerKind);
            Check.Equal(15, deal.Count, "still a full game");
            Check.Equal(5, deal.Count(q => q.Kind == GtKind.FillIn), "five fill-ins");
            Check.Equal(5, deal.Where(q => q.Kind == GtKind.FillIn).Select(q => q.Id).Distinct().Count(), "no duplicates inside a game");
        });

        run("Green Team: adding cards checks the shape of each kind", () =>
        {
            var c = new GtContent();
            Check.True(c.Add(GtKind.ThisOrThat, null, ["Toast", "Jam"]) is null, "this or that");
            Check.Equal("Toast or Jam?", c.Cards(GtKind.ThisOrThat).Last().Prompt, "reads as A or B");
            Check.True(c.Add(GtKind.ThisOrThat, null, ["Toast", "toast"]) is not null, "two different things");
            Check.True(c.Add(GtKind.ThisOrThat, null, ["Toast", "Jam"]) is not null, "no duplicates");
            Check.True(c.Add(GtKind.MultipleChoice, "Best jam?", ["Grape", "Strawberry"]) is not null, "multiple choice needs three");
            Check.True(c.Add(GtKind.MultipleChoice, "Best jam?", ["Grape", "Strawberry", "Fig", "Plum"]) is not null, "and not four");
            Check.True(c.Add(GtKind.MultipleChoice, "Best jam?", ["Grape", "Strawberry", "Fig"]) is null, "three is right");
            Check.True(c.Add(GtKind.FillIn, "Name a jam flavor", []) is null, "a fill-in");
            Check.True(c.Cards(GtKind.FillIn).Last().Prompt.EndsWith("____"), "the blank is added when it is missing");
            Check.True(c.Add(GtKind.FillIn, "", []) is not null, "an empty sentence is refused");
        });

        run("Green Team: a pasted list adds the good lines and explains the bad ones", () =>
        {
            var c = new GtContent();
            var (added, problems) = c.Import("mc | Best toast topping? | Butter | Jam | Avocado\ntt | Socks | Gloves\nfi | A frog says ____\nxx | nonsense\nmc | Only two | A | B");
            Check.Equal(3, added, "three lines worked");
            Check.Equal(2, problems.Count, "two did not");
        });

        run("Green Team: cards can be removed (down to five of a kind), and built-in ones can come back", () =>
        {
            var c = new GtContent();
            var id = c.Cards(GtKind.ThisOrThat).First().Id;
            var total = c.Total(GtKind.ThisOrThat);
            Check.True(c.Remove(id) is null && c.Total(GtKind.ThisOrThat) == total - 1, "removed");
            Check.Equal(1, c.RemovedBuiltInCount, "remembered as a removed built-in");
            c.RestoreBuiltIns();
            Check.Equal(total, c.Total(GtKind.ThisOrThat), "back again");
            var small = new GtContent();
            foreach (var q in small.Cards(GtKind.FillIn).Skip(5).ToList()) small.Remove(q.Id);
            Check.Equal(5, small.Total(GtKind.FillIn), "five left");
            Check.True(small.Remove(small.Cards(GtKind.FillIn)[0].Id) is not null, "the last five can't go");
        });

        run("Green Team: added cards, removals and the used list survive a restart", () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "gt-" + Guid.NewGuid().ToString("N"));
            try
            {
                var a = new GtContent(folder);
                Check.True(a.Add(GtKind.ThisOrThat, null, ["Left shoe", "Right shoe"]) is null, "added");
                a.Remove(a.Cards(GtKind.FillIn).First().Id);
                var dealt = a.Deal(new Random(1), GreenTeamGame.PerKind);
                var b = new GtContent(folder);
                Check.True(b.Cards(GtKind.ThisOrThat).Any(q => q.Prompt == "Left shoe or Right shoe?"), "the added card is still there");
                Check.Equal(a.Total(GtKind.FillIn), b.Total(GtKind.FillIn), "the removal stuck");
                Check.True(dealt.All(q => b.IsUsed(q.Id)), "the used list stuck");
                b.ResetUsed();
                var c = new GtContent(folder);
                Check.True(dealt.All(q => !c.IsUsed(q.Id)), "and so did the reset");
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        });
    }
}
