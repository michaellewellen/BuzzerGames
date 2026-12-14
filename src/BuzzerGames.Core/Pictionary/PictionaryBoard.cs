namespace BuzzerGames.Core.Pictionary;

/// <summary>The five kinds of word. The square a team stands on says which kind it draws.</summary>
public enum PictCategory
{
    PeoplePlacesAnimals, // yellow  P
    Object,              // blue    O
    Action,              // orange  A
    Difficult,           // green   D
    AllPlay              // red     AP, always an all play
}

public static class PictCategories
{
    public static readonly PictCategory[] All = [PictCategory.PeoplePlacesAnimals, PictCategory.Object, PictCategory.Action, PictCategory.Difficult, PictCategory.AllPlay];

    public static string Name(PictCategory c) => c switch
    {
        PictCategory.PeoplePlacesAnimals => "People, Places & Animals",
        PictCategory.Object => "Object",
        PictCategory.Action => "Action",
        PictCategory.Difficult => "Difficult",
        _ => "All Play"
    };

    /// <summary>The letter printed on the board square.</summary>
    public static string Letter(PictCategory c) => c switch
    {
        PictCategory.PeoplePlacesAnimals => "P",
        PictCategory.Object => "O",
        PictCategory.Action => "A",
        PictCategory.Difficult => "D",
        _ => "AP"
    };

    /// <summary>The name used for this category in the word-bank file.</summary>
    public static string Key(PictCategory c) => c switch
    {
        PictCategory.PeoplePlacesAnimals => "people",
        PictCategory.Object => "objects",
        PictCategory.Action => "actions",
        PictCategory.Difficult => "difficult",
        _ => "allplay"
    };
}

/// <summary>
/// The track: 55 squares from START (a P) to FINISH (an AP), the colors repeating P, O, A, D, AP all the way round.
/// <see cref="CellAt"/> says where each square sits on an 11 by 11 grid, copied from the real board's winding path.
/// </summary>
public static class PictionaryBoard
{
    public const int Squares = 55;
    public const int Columns = 11;
    public const int Rows = 11;

    // (column, row) of squares 1..55. Each square touches the one before it.
    private static readonly (int Col, int Row)[] Cells =
    [
        (2, 4), (1, 4), (0, 4), (0, 3), (0, 2), (0, 1), (0, 0), (1, 0), (2, 0), (3, 0),               //  1-10
        (4, 0), (4, 1), (4, 2), (5, 2), (6, 2), (6, 1), (6, 0), (7, 0), (8, 0), (9, 0),               // 11-20
        (10, 0), (10, 1), (10, 2), (10, 3), (10, 4), (9, 4), (8, 4), (8, 5), (8, 6), (9, 6),          // 21-30
        (10, 6), (10, 7), (10, 8), (10, 9), (10, 10), (9, 10), (8, 10), (7, 10), (6, 10), (6, 9),     // 31-40
        (6, 8), (5, 8), (4, 8), (4, 9), (4, 10), (3, 10), (2, 10), (1, 10), (0, 10), (0, 9),          // 41-50
        (0, 8), (0, 7), (0, 6), (1, 6), (2, 6)                                                        // 51-55
    ];

    /// <summary>The kind of word for a square (1 to 55).</summary>
    public static PictCategory CategoryAt(int square)
    {
        var s = Math.Clamp(square, 1, Squares);
        return PictCategories.All[(s - 1) % 5];
    }

    public static (int Col, int Row) CellAt(int square) => Cells[Math.Clamp(square, 1, Squares) - 1];
}
