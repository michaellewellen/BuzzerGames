namespace BuzzerGames.Core.Qwixx;

/// <summary>
/// The computer player. Its main idea is to skip as few squares as possible, and to accept a bigger skip only in a row that is already worth a
/// lot. A cross is worth what it adds to the score, weighed against the squares it gives up forever. Zero or less means "not worth it".
/// </summary>
internal static class QwixxBot
{
    private const double GainWeight = 0.35, Eagerness = 2.0;

    /// <summary>Below this, the roller would rather take the penalty than make the cross.</summary>
    public const double PenaltyFloor = -3.0;

    public static double Value(QxSheet sheet, QxMark mark)
    {
        var position = QwixxRules.PositionOf(mark.Row, mark.Number);
        var skipped = position - sheet.Last(mark.Row) - 1;
        var gain = sheet.Count(mark.Row) + 1;
        if (position == QwixxRules.Squares - 1) gain += sheet.Count(mark.Row) + 2;    // the lock is a second cross
        return gain * GainWeight + Eagerness - skipped;
    }
}

/// <summary>The crosses on one sheet.</summary>
internal sealed class QxSheet
{
    public bool[][] Crossed { get; } = [new bool[11], new bool[11], new bool[11], new bool[11]];
    public bool[] LockMark { get; } = new bool[4];
    public int Penalties { get; set; }

    public int Last(int row) => Array.LastIndexOf(Crossed[row], true);
    public int Count(int row) => Crossed[row].Count(x => x) + (LockMark[row] ? 1 : 0);
    public int RowScore(int row) => QwixxRules.Points(Count(row));
    public int Total => Enumerable.Range(0, 4).Sum(RowScore) - Penalties * QwixxRules.PenaltyPoints;

    public bool CanCross(QxMark m, bool[] closed)
    {
        if (m.Row is < 0 or > 3 || m.Number is < 2 or > 12 || closed[m.Row]) return false;
        var position = QwixxRules.PositionOf(m.Row, m.Number);
        return position > Last(m.Row) && (position < QwixxRules.Squares - 1 || Count(m.Row) >= QwixxRules.NeededToLock);
    }

    /// <summary>Makes the cross. True when it was the last square, which locks the row.</summary>
    public bool Cross(QxMark m)
    {
        var position = QwixxRules.PositionOf(m.Row, m.Number);
        Crossed[m.Row][position] = true;
        if (position != QwixxRules.Squares - 1) return false;
        LockMark[m.Row] = true;
        return true;
    }

    public QxSheet Copy()
    {
        var c = new QxSheet { Penalties = Penalties };
        for (var r = 0; r < 4; r++) { Array.Copy(Crossed[r], c.Crossed[r], 11); c.LockMark[r] = LockMark[r]; }
        return c;
    }

    public void Clear() { foreach (var r in Crossed) Array.Clear(r); Array.Clear(LockMark); Penalties = 0; }
}
