namespace BuzzerGames.Web.Components.OnePercent;

/// <summary>
/// Where each player sits on the stage: tiers of a horseshoe around the floor, seat 1 at the left end of the front tier. Positions are
/// percentages of the stage, so it fills any screen.
/// </summary>
public static class OpStageLayout
{
    private static readonly (double Rx, double Ry, int Seats)[] Tiers = [(29, 36, 12), (37, 48, 16), (45, 60, 20)];

    private const double CentreY = 64;
    private const double Left = 200, Right = -20;      // degrees: the horseshoe is open at the front
    private const double MaxGap = 32;                  // a few players sit near each other at the back rather than at the far ends

    /// <summary>Seats per tier for <paramref name="players"/>, front tier first. A very big crowd packs every tier tighter.</summary>
    public static int[] PerTier(int players)
    {
        if (players <= 0) return [];
        var tiers = players <= Tiers[0].Seats ? 1 : players <= Tiers[0].Seats + Tiers[1].Seats ? 2 : 3;
        var room = Tiers.Take(tiers).Sum(t => t.Seats);
        var counts = Tiers.Take(tiers).Select(t => players * t.Seats / room).ToArray();
        for (var i = tiers - 1; counts.Sum() < players; i = (i + tiers - 1) % tiers) counts[i]++;
        return counts;
    }

    public static IReadOnlyList<(double X, double Y)> Positions(int players)
    {
        var places = new List<(double, double)>();
        var counts = PerTier(players);
        for (var t = 0; t < counts.Length; t++)
        {
            var (rx, ry, _) = Tiers[t];
            var gap = counts[t] > 1 ? Math.Min(MaxGap, (Left - Right) / (counts[t] - 1)) : 0;
            var first = 90 + gap * (counts[t] - 1) / 2;
            for (var i = 0; i < counts[t]; i++)
            {
                var angle = (first - gap * i) * Math.PI / 180;
                places.Add((50 + rx * Math.Cos(angle), CentreY - ry * Math.Sin(angle)));
            }
        }
        return places;
    }
}
