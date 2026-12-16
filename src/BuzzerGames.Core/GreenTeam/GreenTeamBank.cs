namespace BuzzerGames.Core.GreenTeam;

/// <summary>
/// The question cards (all original). Every card asks what most of the table will say, not what you would say yourself.
/// A game deals five of each kind. To add cards, add a line to the right list: the id is made from its words.
/// </summary>
public static class GtBank
{
    private static readonly (string Prompt, string[] Options)[] MultipleChoice =
    [
        ("What flavor is “green”?", ["Lime", "Watermelon", "Apple"]),
        ("Worst thing to find in your sandwich?", ["A hair", "A bug", "A staple"]),
        ("Which would be the worst roommate?", ["A drummer", "A snake", "A ghost"]),
        ("Most suspicious sound at 3 a.m.?", ["Footsteps", "Scratching in the wall", "Doorknob jiggling"]),
        ("First purchase after winning the lottery?", ["A house", "A boat", "Vacation"]),
        ("Worst household chore?", ["Dishes", "Laundry", "Bathrooms"]),
        ("Which animal do you want on your side in a fight?", ["Goose", "Kangaroo", "Hippo"]),
        ("Which fictional place would you move to?", ["Hogwarts", "The Shire", "Bikini Bottom"]),
        ("Worst place to sneeze loudly?", ["Library", "Funeral", "Job interview"]),
        ("Most overrated food?", ["Sushi", "Avocado toast", "Steak"]),
        ("Which of these is a sandwich?", ["Hot dog", "Burrito", "Pop-Tart"]),
        ("You walk into a pitch-dark house. First move?", ["Light switch", "Phone flashlight", "Stand still"]),
        ("Scariest thing at a sleepover?", ["Ghost stories", "Truth or dare", "Pranks while you sleep"]),
        ("Best thing to find in a coat pocket?", ["Cash", "Candy", "A gift card"]),
        ("Stuck in an elevator with whom?", ["A mime", "A clown", "A magician"]),
        ("Most awkward moment?", ["Waving at a non-waver", "Telling a waiter “you too”", "Calling a teacher “Mom”"]),
        ("Best smell?", ["Fresh-cut grass", "Fresh bread", "Campfire"]),
        ("Best sound?", ["Rain on a roof", "Ocean waves", "Crackling fire"]),
        ("Worst part of hosting a party?", ["Cleaning up", "Making small talk", "Cooking"]),
        ("Most controversial pizza topping?", ["Pineapple", "Anchovies", "Mushrooms"]),
        ("Which talent would you take instantly?", ["Piano", "Every language", "Juggling"]),
        ("Best sidekick?", ["Talking dog", "Robot butler", "Pet dragon"]),
        ("Worst superpower?", ["Always knowing the time", "Talking to houseplants", "Smelling like pancakes"]),
        ("What would your pet complain about first?", ["The food", "Being alone", "The vet"]),
        ("What ruins movie night fastest?", ["Someone talking", "Spoilers", "Loud chewing"]),
        ("Most overplayed holiday song?", ["Jingle Bell Rock", "Last Christmas", "Frosty the Snowman"]),
        ("Most useless invention?", ["Pet rock", "Selfie stick", "Fidget spinner"]),
        ("Worst thing to hear a pilot say?", ["Oops", "Is anyone here a pilot?", "Did we pack the parachutes?"]),
        ("Which animal would make the worst boss?", ["Cat", "Sloth", "Honey badger"]),
        ("Weirdest thing to put on a hot dog?", ["Peanut butter", "Mac and cheese", "Ice cream"]),
        ("Most likely thing in a junk drawer?", ["Batteries", "Rubber bands", "Takeout menus"]),
        ("Best way to wake up?", ["Gentle alarm", "Sunshine", "Smell of breakfast"]),
        ("Hardest thing to give up for a year?", ["Phone", "Chocolate", "Coffee"]),
        ("Best name for a pet goldfish?", ["Bubbles", "Goldie", "Nemo"]),
        ("Which dessert would you eat for every meal?", ["Pie", "Ice cream", "Brownies"]),
        ("Which would you swap for a day?", ["Your pet", "Your car", "Your phone"]),
        ("Worst thing to spill on yourself?", ["Coffee", "Spaghetti sauce", "Soda"]),
        ("What would you put on a family crest?", ["Bear", "Eagle", "Llama"]),
        ("Weirdest place to find glitter?", ["Your car", "Your lunch", "Your bed"]),
        ("Best thing to do on a free extra day each week?", ["Sleep in", "Go on an adventure", "Catch up on chores"]),
    ];

    private static readonly (string A, string B)[] ThisOrThat =
    [
        ("Waffle fries", "Curly fries"),
        ("Bert", "Ernie"),
        ("Mashed potatoes", "Gravy"),
        ("Apple pie", "Vanilla ice cream"),
        ("Bouncy castle", "Ball pit"),
        ("Marshmallows", "Whipped cream"),
        ("Pirate", "Ninja"),
        ("Dinosaur", "Dragon"),
        ("Giant rubber duck", "Giant teddy bear"),
        ("Pickles", "Popcorn"),
        ("Spaghetti", "Meatballs"),
        ("Salsa", "Guacamole"),
        ("Hold music", "Elevator music"),
        ("Jelly", "Jam"),
        ("The first bite", "The last bite"),
        ("Cereal first", "Milk first"),
        ("Toast", "Bagel"),
        ("Trampoline", "Swing set"),
        ("Vampires", "Werewolves"),
        ("Wizards", "Robots"),
        ("Fireworks", "Bonfire"),
        ("Snowman", "Sandcastle"),
        ("Lava lamp", "Disco ball"),
        ("Moon", "Sun"),
        ("Spoon", "Fork"),
        ("Cheese puffs", "Potato chips"),
        ("Hot cocoa", "Apple cider"),
        ("Gingerbread house", "Snow fort"),
        ("Cowboy boots", "Rain boots"),
        ("Sleeping bag", "Hammock"),
        ("Ferris wheel", "Roller coaster"),
        ("Magic carpet", "Jetpack"),
        ("Clowns", "Mimes"),
        ("Bubble wrap", "Packing peanuts"),
        ("Kazoo", "Harmonica"),
        ("Pogo stick", "Unicycle"),
        ("Syrup", "Butter"),
        ("Llama", "Alpaca"),
        ("Dentist", "Haircut"),
        ("Pizza crust", "Pizza middle"),
        ("Lighthouse", "Windmill"),
        ("Garden gnome", "Pink flamingo"),
        ("Sneezing", "Hiccuping"),
        ("Treehouse", "Submarine"),
        ("Mustache", "Beard"),
        ("Cotton candy", "Candy apple"),
        ("Scarecrow", "Snowman’s carrot nose"),
        ("Sloth", "Penguin"),
        ("Alarm clock", "Rooster"),
        ("Soup", "Sandwich"),
        ("Duct tape", "Super glue"),
        ("Ghost", "Zombie"),
        ("Bunk bed", "Waterbed"),
        ("Sticky notes", "Highlighters"),
        ("Piñata", "Balloon"),
        ("Peeling an orange", "Peeling a banana"),
        ("Goldfish crackers", "Animal crackers"),
        ("Cats", "Dogs"),
        ("Hot dog", "Corn dog"),
        ("Sunrise", "Sunset"),
        ("Camping", "Hotel"),
        ("Cake", "Pie"),
        ("Batman", "Superman"),
        ("Pen", "Pencil"),
        ("Stairs", "Elevator"),
        ("Snow day", "Rainy day"),
        ("Pancakes", "Waffles"),
        ("Crunchy peanut butter", "Creamy peanut butter"),
    ];

    private static readonly string[] FillIn =
    [
        "Peanut butter and ____",
        "Mac and ____",
        "Rock, paper, ____",
        "Roses are red, violets are ____",
        "Name something you’d find in a junk drawer: ____",
        "Most popular pizza topping: ____",
        "Name a fruit that’s also a color: ____",
        "Santa’s helpers are called ____",
        "Name a famous mouse: ____",
        "Don’t count your chickens before they ____",
        "Name something you blow: ____",
        "Name something you wind up: ____",
        "Name a Muppet: ____",
        "Name something that comes in pairs: ____",
        "Name something round: ____",
        "Name something every campfire needs: ____",
        "Name something you lose all the time: ____",
        "Name something you find in a haunted house: ____",
        "Name a movie snack: ____",
        "Name a smell from grandma’s house: ____",
        "Name a tool every garage has: ____",
        "Name something you do in the shower: ____",
        "Name an animal with a trunk: ____",
        "Name something a pirate wants: ____",
        "Name something at a circus: ____",
        "Name something on a bed: ____",
        "Name a school supply: ____",
        "Name an ice cream topping: ____",
        "What has hands but can’t clap? ____",
        "What gets bigger the more you take away? ____",
        "Name a cartoon dog: ____",
        "Name something you say you’ll start tomorrow: ____",
        "Name something that’s better with bacon: ____",
        "Name a famous cheese: ____",
        "Name something you do with your eyes closed: ____",
        "Name a very loud animal: ____",
        "Name something you keep in a wallet: ____",
        "Name something to do on a rainy day: ____",
        "Name something sticky: ____",
        "Name something that’s always cold: ____",
    ];

    public static IReadOnlyList<GtQuestion> All { get; } = Build();

    /// <summary>A card's id comes from its words, not its place in the list, so the list can be edited without scrambling the memory of which cards were dealt.</summary>
    private static string Id(string prefix, string text) =>
        prefix + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..8].ToLowerInvariant();

    private static List<GtQuestion> Build()
    {
        var all = new List<GtQuestion>();
        for (var i = 0; i < MultipleChoice.Length; i++)
            all.Add(new(Id("mc", MultipleChoice[i].Prompt), GtKind.MultipleChoice, MultipleChoice[i].Prompt, MultipleChoice[i].Options));
        for (var i = 0; i < ThisOrThat.Length; i++)
            all.Add(new(Id("tt", ThisOrThat[i].A + "|" + ThisOrThat[i].B), GtKind.ThisOrThat, $"{ThisOrThat[i].A} or {ThisOrThat[i].B}?", [ThisOrThat[i].A, ThisOrThat[i].B]));
        for (var i = 0; i < FillIn.Length; i++)
            all.Add(new(Id("fi", FillIn[i]), GtKind.FillIn, FillIn[i], []));
        return all;
    }
}
