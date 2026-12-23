using BuzzerGames.Core.CardSharks;
using BuzzerGames.Core.Catch21;
using BuzzerGames.Web.Components.Catch21;

static class Catch21WebChecks
{
    private static Card C(int rank, char suit = 'S') => new(rank, suit);

    public static string Tv(Catch21Checks.Table t) => Render.Html<C21TvView>(new() { ["Snapshot"] = t.S });
    public static string Emcee(Catch21Checks.Table t) => Render.Html<C21EmceeView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.S, ["Token"] = t.Emcee });
    public static string Phone(Catch21Checks.Table t, int i) =>
        Render.Html<C21PlayerView>(new() { ["Game"] = t.Game, ["Snapshot"] = t.S, ["Token"] = t.T[i], ["PlayerId"] = t.Id(i) });

    public static void All(Action<string, Action> run)
    {
        Console.WriteLine("Catch 21 screens");

        run("Catch 21: only the emcee sees which answer is right until it's revealed", () =>
        {
            var t = new Catch21Checks.Table([C(10), C(9), C(8)]);
            Check.True(Emcee(t).Contains("class=\"right"), "emcee sees the answer");
            Check.True(!Tv(t).Contains("class=\"right") && !Tv(t).Contains(" right\""), "TV doesn't");
            t.Right(0);
            Check.True(Phone(t, 0).Contains("Turn over a card") && Phone(t, 0).Contains("Freeze on 10"), "the winner's choices");
            Check.True(!Phone(t, 1).Contains("Turn over a card"), "nobody else's");
        });

        run("Catch 21: every screen draws in every phase of 40 games", () =>
        {
            for (var seed = 0; seed < 40; seed++)
            {
                var rng = new Random(seed);
                var t = new Catch21Checks.Table();
                for (var step = 0; step < 600 && t.S.Phase != C21Phase.GameOver; step++)
                {
                    Draw(t);
                    var s = t.S; var g = t.Game; var e = t.Emcee;
                    switch (s.Phase)
                    {
                        case C21Phase.Question:
                            g.OpenBuzzers(e);
                            Draw(t);
                            var able = s.Players.Where(p => !p.IsFrozen && !p.IsBusted && !p.IsSittingOut && !p.MissedQuestion).ToList();
                            g.Buzz(e, able[rng.Next(able.Count)].Id);
                            break;
                        case C21Phase.Answering: g.Answer(e, rng.Next(3)); break;
                        case C21Phase.Decide: if (!(rng.Next(2) == 0 && g.Freeze(e).Ok)) g.TurnCard(e); break;
                        case C21Phase.CardShown: if (!(rng.Next(3) == 0 && s.GiveTargets.Count > 0 && g.Give(e, s.GiveTargets[0]).Ok)) g.Keep(e); break;
                        case C21Phase.Kept: if (!(rng.Next(2) == 0 && g.Freeze(e).Ok)) g.StayIn(e); break;
                        case C21Phase.LastPlayer: g.DrawLast(e); break;
                        case C21Phase.PlayoffCard: g.PlayoffChoose(e, true); break;
                        case C21Phase.BonusReady: g.BonusTurn(e); break;
                        case C21Phase.BonusCard:
                            if (!g.BonusDiscard(e).Ok)
                                g.BonusPlace(e, Enumerable.Range(0, 3).First(i => Blackjack.Total(s.BonusHands[i]) != 21));
                            break;
                        default: g.Continue(e); break;
                    }
                }
                Draw(t);
            }

            static void Draw(Catch21Checks.Table t)
            {
                Tv(t); Emcee(t);
                for (var i = 0; i < 3; i++) Phone(t, i);
            }
        });
    }
}
