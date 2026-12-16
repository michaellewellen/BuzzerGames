namespace BuzzerGames.Core.GreenTeam;

/// <summary>
/// The question cards (all original). Every card asks what most of the table will say, not what you would say yourself.
/// A game deals five of each kind. To add cards, add a line to the right list: the id is made from its position.
/// </summary>
public static class GtBank
{
    private static readonly (string Prompt, string[] Options)[] MultipleChoice =
    [
        ("What flavor is “green”?", ["Lime", "Watermelon", "Apple"]),
        ("Best pizza topping?", ["Pepperoni", "Mushroom", "Pineapple", "Sausage"]),
        ("Best ice cream flavor?", ["Vanilla", "Chocolate", "Strawberry"]),
        ("Best movie snack?", ["Popcorn", "Candy", "Nachos"]),
        ("Best season?", ["Spring", "Summer", "Fall", "Winter"]),
        ("Best pet?", ["Dog", "Cat", "Fish", "Bird"]),
        ("Best breakfast food?", ["Pancakes", "Bacon", "Cereal", "Eggs"]),
        ("Best pie?", ["Apple", "Pumpkin", "Cherry", "Pecan"]),
        ("Best kind of vacation?", ["Beach", "Mountains", "Theme park", "Big city"]),
        ("Best sandwich?", ["Turkey", "Ham", "Grilled cheese", "Peanut butter and jelly"]),
        ("Best holiday?", ["Christmas", "Halloween", "Thanksgiving", "Fourth of July"]),
        ("Best superpower?", ["Flying", "Invisibility", "Super strength", "Time travel"]),
        ("Most useful kitchen gadget?", ["Microwave", "Blender", "Toaster", "Air fryer"]),
        ("Best candy?", ["Chocolate bar", "Gummy bears", "Sour candy", "Licorice"]),
        ("Scariest animal?", ["Snake", "Spider", "Shark", "Bear"]),
        ("Best day of the week?", ["Friday", "Saturday", "Sunday"]),
        ("Most annoying sound?", ["Alarm clock", "Loud chewing", "Fingernails on a chalkboard", "Barking dog"]),
        ("Best fast-food side?", ["French fries", "Onion rings", "Tater tots"]),
        ("Best Christmas treat?", ["Sugar cookies", "Fudge", "Candy canes", "Hot chocolate"]),
        ("Best thing about summer?", ["Swimming", "Barbecues", "No school", "Long days"]),
        ("Best sport to watch?", ["Football", "Basketball", "Baseball", "Soccer"]),
        ("Best fruit?", ["Strawberry", "Banana", "Apple", "Grapes"]),
        ("Best way to cook an egg?", ["Scrambled", "Fried", "Boiled"]),
        ("Best pasta shape?", ["Spaghetti", "Macaroni", "Penne"]),
        ("Best drink with dinner?", ["Water", "Soda", "Milk", "Lemonade"]),
        ("Best place to nap?", ["Couch", "Bed", "Hammock", "Car"]),
        ("Best Thanksgiving dish?", ["Turkey", "Stuffing", "Mashed potatoes", "Pie"]),
        ("Best color for a car?", ["Black", "White", "Red", "Blue"]),
        ("Best taco filling?", ["Beef", "Chicken", "Fish", "Beans"]),
        ("Best soda?", ["Cola", "Root beer", "Lemon-lime", "Orange"]),
    ];

    private static readonly (string A, string B)[] ThisOrThat =
    [
        ("Waffle fries", "Curly fries"), ("Bert", "Ernie"), ("Cats", "Dogs"), ("Pancakes", "Waffles"),
        ("Sunrise", "Sunset"), ("Beach", "Mountains"), ("Coffee", "Tea"), ("Summer", "Winter"),
        ("Chocolate", "Vanilla"), ("Crunchy peanut butter", "Creamy peanut butter"), ("Sweet", "Salty"),
        ("Early bird", "Night owl"), ("The book", "The movie"), ("Pizza", "Tacos"), ("Hot dog", "Hamburger"),
        ("Ketchup", "Mustard"), ("Movie theater", "Movie at home"), ("Texting", "Calling"),
        ("Window seat", "Aisle seat"), ("Shower", "Bath"), ("Road trip", "Flight"), ("Sandals", "Sneakers"),
        ("Cake", "Pie"), ("Batman", "Superman"), ("Star Wars", "Star Trek"), ("Pen", "Pencil"),
        ("Stairs", "Elevator"), ("Cookies", "Brownies"), ("Camping", "Hotel"), ("Snow day", "Rainy day"),
    ];

    private static readonly string[] FillIn =
    [
        "Peanut butter and ____", "Salt and ____", "Rock, paper, ____", "Name a yellow fruit: ____",
        "Santa Claus lives at the North ____", "Twinkle, twinkle, little ____", "A dog says ____",
        "Name a farm animal that gives milk: ____", "Happy Birthday to ____", "The cat in the ____",
        "The sky is ____", "Bread and ____", "Ladies and ____", "A baby cow is called a ____",
        "Name a day of the weekend: ____", "Name a red fruit: ____", "Name a winter holiday: ____",
        "Name a pizza topping: ____", "Name a sport played with a bat: ____", "Name an orange vegetable: ____",
        "Name something you find at the beach: ____", "Name a cold kitchen appliance: ____",
        "Name a superhero: ____", "Name a fast-food restaurant: ____", "Name something you wear on your feet: ____",
        "Name a type of tree: ____", "Name something with wheels: ____", "Name a bird: ____",
        "Roses are red, violets are ____", "Name a color of the rainbow: ____",
    ];

    public static IReadOnlyList<GtQuestion> All { get; } = Build();

    private static List<GtQuestion> Build()
    {
        var all = new List<GtQuestion>();
        for (var i = 0; i < MultipleChoice.Length; i++)
            all.Add(new($"mc{i}", GtKind.MultipleChoice, MultipleChoice[i].Prompt, MultipleChoice[i].Options));
        for (var i = 0; i < ThisOrThat.Length; i++)
            all.Add(new($"tt{i}", GtKind.ThisOrThat, $"{ThisOrThat[i].A} or {ThisOrThat[i].B}?", [ThisOrThat[i].A, ThisOrThat[i].B]));
        for (var i = 0; i < FillIn.Length; i++)
            all.Add(new($"fi{i}", GtKind.FillIn, FillIn[i], []));
        return all;
    }
}
