using BuzzerGames.Core.Jeopardy;
using BuzzerGames.Core.Wheel;
using BuzzerGames.Web;

/// <summary>Wheel of Fortune's puzzles page: locked to strangers, and the board preview shows exactly the layout the game will use.</summary>
static class WheelWebChecks
{
    /// <summary>Set WHEEL_DUMP_DIR and the screens drawn here are saved as pages, to look at in a browser.</summary>
    private static void Dump(string name, string html)
    {
        var dir = Environment.GetEnvironmentVariable("WHEEL_DUMP_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".html"),
            "<!doctype html><html><head><meta charset=utf-8><link rel=stylesheet href=app.css></head><body>" + html + "</body></html>");
    }

    public static void Run(Action<string, Action> run)
    {
        Console.WriteLine("Wheel of Fortune screens");

        run("puzzles page: locked without the passcode, and it never lists puzzles to a stranger", () =>
        {
            using var dir = new TempDir();
            var store = new FolderWheelContent(dir.Path);
            var gate = Render.WfPuzzles(store, new FloorAdminAccess("secret", false));
            Check.True(Render.Has(gate, "Passcode"), "asks for the passcode");
            Check.True(!Render.Has(gate, "PIECE OF CAKE") && !Render.Has(gate, "NIAGARA"), "no puzzles before unlocking");
            var locked = Render.WfPuzzles(store, new FloorAdminAccess(null, false));
            Check.True(Render.Has(locked, "FLOOR_ADMIN_PASSCODE"), "tells you how to unlock it");
            Check.True(!Render.Has(locked, "PIECE OF CAKE"), "and lists nothing");
        });

        run("board preview: an empty box is a full green board", () =>
        {
            var html = Render.WfPreview("");
            Check.Equal(56, Render.Count(html, "<span class=\"wf-tile"), "14 columns by 4 rows");
            Check.Equal(4, Render.Count(html, "wf-none"), "the four corner cells of the short rows are not tiles");
            Check.Equal(52, Render.Count(html, "wf-blank"), "52 green tiles");
            Check.Equal(0, Render.Count(html, "wf-letter"), "no letters");
            Check.True(!Render.Has(html, "class=\"error\""), "no error for a box you haven't typed in yet");
        });

        run("board preview: a puzzle shows its letters where the TV will put them, with green around them", () =>
        {
            var html = Render.WfPreview("A piece of cake");
            Check.Equal(12, Render.Count(html, "wf-letter"), "A PIECE OF CAKE is 12 letters");
            Check.Equal(40, Render.Count(html, "wf-blank"), "the rest of the 52 tiles are green");
            Check.Equal(4, Render.Count(html, "wf-none"), "corners");
            Check.True(Render.Has(html, "2 lines") && Render.Has(html, "A PIECE") && Render.Has(html, "OF CAKE"), "the wrapping is spelled out: " + html);
            foreach (var letter in "APIECOFK") Check.True(Render.Has(html, ">" + letter + "</span>"), $"{letter} is on a tile");
        });

        run("board preview: a forced line break is honored, and a puzzle that can't be shown says why", () =>
        {
            var html = Render.WfPreview("GOOD MORNING/SUNSHINE");
            Check.True(Render.Has(html, "GOOD MORNING") && Render.Has(html, "SUNSHINE") && Render.Has(html, "2 lines"), "two lines, as typed");
            Check.Equal(19, Render.Count(html, "wf-letter"), "GOOD MORNING is 11 letters and SUNSHINE is 8");

            var bad = Render.WfPreview("SUPERCALIFRAGILISTICEXPIALIDOCIOUS");
            Check.True(Render.Has(bad, "class=\"error\"") && Render.Has(bad, "34"), "the reason names the word's length");
            Check.Equal(0, Render.Count(bad, "wf-letter"), "nothing is drawn for a puzzle that can't be shown");

            var symbol = Render.WfPreview("HELLO @ WORLD");
            Check.True(Render.Has(symbol, "@"), "an unsupported character is named");
        });

        run("lobby: phones offer both seats, only the emcee gets Start, and the TV shows the room and the three colors", () =>
        {
            var game = new WheelGame("ROOM", new FixedWheelContent(), new Random(1));
            var tv = Render.WfLobby(game.Snapshot(), new Seat(Role.Spectator), true);
            Check.True(Render.Has(tv, "ROOM") && Render.Has(tv, "Red") && Render.Has(tv, "Yellow") && Render.Has(tv, "Blue"), "the TV names the room and the colors");
            Check.True(!Render.Has(tv, "Join as Emcee"), "the TV never offers a seat");

            var phone = Render.WfLobby(game.Snapshot(), new Seat(Role.Spectator), false);
            Check.True(Render.Has(phone, "Join as Emcee") && Render.Has(phone, "Join as Player"), "a phone offers both");

            var emcee = game.JoinEmcee("Host").Token;
            foreach (var n in new[] { "Ann", "Bob", "Cy" }) game.JoinPlayer(n);
            var asEmcee = Render.WfLobby(game.Snapshot(), game.GetSeat(emcee), false);
            Check.True(Render.Has(asEmcee, "Start Game"), "the emcee can start once all three are in");
            var player = game.JoinPlayer("Dee");
            Check.True(!player.Ok, "a fourth player is turned away");
        });

        run("TV: the board shows only what has been found, never the answer", () =>
        {
            var t = new WheelTable(["BREAK THE ICE", "X", "X", "X", "X", "X"]);
            var html = Render.WfTv(t);
            Check.True(!Render.Has(html, "BREAK THE ICE") && !Render.Has(html, "BREAK"), "the answer is nowhere on the TV");
            Check.Equal(11, Render.Count(html, "wf-t wf-letter"), "BREAK THE ICE has 11 letter tiles, all still blank");
            Check.Equal(0, Render.Count(html, "wf-show"), "no letters showing");
            Check.True(Render.Has(html, t.S.Category), "the category is shown");
            Check.Equal(3, Render.Count(html, "wf-score wf-"), "three score panels");

            t.Call('K');
            var after = Render.WfTv(t);
            Check.Equal(1, Render.Count(after, "wf-show"), "after the reveal there is one K tile showing");
            Check.True(Render.Has(after, "wf-show\">K</span>"), "and it is a K");
            Check.True(!Render.Has(after, "BREAK"), "still no answer text");
        });

        run("TV: lit tiles are blue and say nothing until the game reveals them", () =>
        {
            var t = new WheelTable(["BETTER LATE THAN NEVER", "X", "X", "X", "X", "X"]);
            t.SpinToCash();
            Check.Ok(t.Game.StageLetter(t.Emcee, 'T'));
            Check.Ok(t.Game.ConfirmLetter(t.Emcee));
            Check.Equal(WheelPhase.Reveal, t.S.Phase, "revealing");
            var html = Render.WfTv(t, watching: true);   // a spectator sees every lit tile at once; the TV itself brings them up one by one
            Check.Equal(4, Render.Count(html, "wf-lit"), "the four T's are lit");
            Check.Equal(0, Render.Count(html, "wf-show"), "and they show no letter yet");
            Check.Equal('T', t.S.RevealLetter, "the snapshot says which letter is coming");
        });

        run("TV: scores, the active player and the Million wedge badge", () =>
        {
            var t = new WheelTable(["BETTER LATE THAN NEVER", "X", "X", "X", "X", "X"]);
            t.SpinTo(x => x.Kind == SliceKind.Million);
            var html = Render.WfTv(t);
            Check.True(Render.Has(html, "wf-score wf-red active"), "Ann (Red) is the one up");
            Check.True(Render.Has(html, "$1,000,000 wedge"), "the Million wedge badge shows for the holder");
            Check.True(Render.Has(html, "Ann") && Render.Has(html, "Bob") && Render.Has(html, "Cy"), "all three names");
        });

        run("wheel: 24 wedges drawn, three clickers, and the picked-up Million wedge becomes a plain Bankrupt", () =>
        {
            var t = new WheelTable();
            var disc = Render.WfDisc(t.S);
            Check.Equal(26, Render.Count(disc, "class=\"wf-slice "), "26 slices: 23 whole wedges plus the three-way wedge");
            Check.Equal(72, Render.Count(disc, "wf-peg"), "72 pegs: three per wedge");
            Check.Equal(3, Render.Count(disc, "wf-flap wf-flap-"), "three clickers");
            Check.True(Render.Has(disc, "wf-flap-red") && Render.Has(disc, "wf-flap-yellow") && Render.Has(disc, "wf-flap-blue"), "in the three colors");
            // The labels are stacked: one <text> per character, so "$1,000,000" is no longer one run of text.
            Check.Equal(21, Render.Count(disc, ">$</text>"), "a $ starts each of the 21 cash stacks");
            Check.Equal(3, Render.Count(disc, ">K</text>"), "BANKRUPT is stacked letter by letter on the whole Bankrupt wedge and on the two thin ones beside the Million (none is left blank)");
            Check.True(Render.Has(disc, ">LOSE</text>") && Render.Has(disc, ">A</text>") && Render.Has(disc, ">TURN</text>"), "Lose a Turn is one word per line");
            Check.True(Render.Has(disc, ">ONE</text>") && Render.Count(disc, ">M</text>") >= 1 && Render.Count(disc, ">I</text>") >= 2, "the Million slice reads ONE, then M I L L I O N");
            Check.Equal(1, Render.Count(disc, "wf-flap-red active"), "the first player's clicker is the active one");

            t.SpinTo(x => x.Kind == SliceKind.Million);
            var after = Render.WfDisc(t.S);
            Check.Equal(24, Render.Count(after, "class=\"wf-slice "), "24 slices once the wedge is picked up");
            Check.Equal(72, Render.Count(after, "wf-peg"), "the pegs stay at every 5 degrees");
            Check.True(!Render.Has(after, "$1,000,000"), "no Million slice any more");
            Check.Equal(2, Render.Count(after, "wf-slice wf-bankrupt"), "two plain Bankrupt wedges");
        });

        run("player phone: the spin pad only for the player up, with no number and no slider anywhere", () =>
        {
            var t = new WheelTable();
            var up = Render.WfPlayer(t, 0);
            Check.True(Render.Has(up, "id=\"wf-pad\""), "the player up gets the spin pad");
            Check.True(!Render.Has(up, "type=\"range\"") && !Render.Has(up, "wf-power") && !Render.Has(up, "+10") && !Render.Has(up, "−10"), "no slider, no readout, no nudge buttons");
            Check.True(!Render.Has(up, "400") && !Render.Has(up.ToLowerInvariant(), "sweet"), "nothing gives the sweet spot away");
            var waiting = Render.WfPlayer(t, 1);
            Check.True(!Render.Has(waiting, "id=\"wf-pad\""), "the others only wait");
            Check.True(Render.Has(waiting, "Ann"), "and see who is up");
        });

        run("emcee phone: sees the answer, keypad locks called letters and the wrong kind, Confirm appears only once a letter is typed", () =>
        {
            var t = new WheelTable(["BREAK THE ICE", "X", "X", "X", "X", "X"]);
            Check.True(Render.Has(Render.WfEmcee(t), "BREAK THE ICE"), "the emcee sees the answer");
            Check.True(Render.Has(Render.WfEmcee(t), "Buy a vowel") && Render.Has(Render.WfEmcee(t), "solving"), "turn buttons");
            t.SpinToCash();
            var keys = Render.WfEmcee(t);
            Check.True(!Render.Has(keys, "Confirm"), "no Confirm before a letter is typed");
            Check.True(Render.ButtonDisabled(keys, "A") && Render.ButtonDisabled(keys, "E"), "vowels are locked while calling a consonant");
            Check.True(!Render.ButtonDisabled(keys, "K"), "consonants are open");
            Check.Ok(t.Game.StageLetter(t.Emcee, 'K'));
            var staged = Render.WfEmcee(t);
            Check.True(Render.Has(staged, "Confirm K"), "Confirm K appears");
            Check.True(Render.Has(staged, "Wrong key"), "and a way to take it back");
        });

        run("emcee phone: solving, continuing, and Undo", () =>
        {
            var t = new WheelTable(["BREAK THE ICE", "X", "X", "X", "X", "X"]);
            Check.Ok(t.Game.BeginSolve(t.Emcee));
            var solving = Render.WfEmcee(t);
            Check.True(Render.Has(solving, "Correct") && Render.Has(solving, "Incorrect"), "the judging buttons");
            Check.Ok(t.Game.JudgeSolve(t.Emcee, true));
            var over = Render.WfEmcee(t);
            Check.True(Render.Has(over, "Next puzzle"), "continue to the next puzzle");
            Check.True(!Render.ButtonDisabled(over, "Undo"), "Undo is there");
        });

        run("TV: the solver's panel lights up while the puzzle is over, with their money still showing; it stops when the emcee continues", () =>
        {
            var t = new WheelTable(["BREAK THE ICE", "X", "X", "X", "X", "X"]);
            t.Call('K');
            var money = t.Bank(0);
            Check.Ok(t.Game.BeginSolve(t.Emcee));
            Check.True(!Render.Has(Render.WfTv(t, watching: true), "celebrate"), "nobody celebrates before the ruling");
            Check.Ok(t.Game.JudgeSolve(t.Emcee, true));
            var tv = Render.WfTv(t, watching: true);
            Check.Equal(1, Render.Count(tv, "celebrate"), "exactly one panel celebrates");
            Check.True(Render.Has(tv, $"${money:N0}") && Render.Has(tv, "Total $0"), "the money is still the round's money, not yet in the total");
            Check.Ok(t.Game.Continue(t.Emcee));
            var next = Render.WfTv(t, watching: true);
            Check.True(!Render.Has(next, "celebrate"), "no celebration in the next puzzle");
            Check.True(Render.Has(next, $"Total ${money:N0}"), "the money moved into Red's total");
        });

        run("toss-up screens: the TV shows the category (not the dollar value) and no answer letters, phones get a buzzer, the emcee gets the controls", () =>
        {
            var quick = new[] { new WheelQuickSet("q1", "Things With Wheels", ["BICYCLE", "SKATEBOARD", "ROLLER COASTER"]) };
            var t = new WheelTable(["BREAK THE ICE", "A PIECE OF CAKE", "FRESH FALLEN SNOW", "THE GRAND CANYON", "HOMEMADE APPLE PIE", "A QUIET LAKE CABIN"], quick: quick);
            for (var i = 0; i < 2; i++) { Check.Ok(t.Game.SkipPuzzle(t.Emcee)); Check.Ok(t.Game.Continue(t.Emcee)); }

            var tv = Render.WfTv(t, watching: true);
            Check.True(Render.Has(tv, "Things With Wheels"), "the TV shows the category");
            Check.True(!Render.Has(tv, "$1,000"), "and not the dollar value");
            Check.True(!Render.Has(tv, "BICYCLE"), "the answer isn't");
            Check.True(Render.Has(Render.WfEmcee(t), "Start the toss-up") && Render.Has(Render.WfEmcee(t), "BICYCLE"), "the emcee can start it and sees the answer");
            Check.True(!Render.Has(Render.WfPlayer(t, 0), "wf-buzz"), "no buzzer until it starts");

            Check.Ok(t.Game.StartQuickRound(t.Emcee));
            Check.True(Render.Has(Render.WfPlayer(t, 0), "wf-buzz") && Render.Has(Render.WfPlayer(t, 2), "wf-buzz"), "every player has a buzzer");
            Check.True(!Render.Has(Render.WfPlayer(t, 0), "wf-letterboard"), "and no used-letter board");
            var emcee = Render.WfEmcee(t);
            Check.True(Render.Has(emcee, "Show another letter") && Render.Has(emcee, "Ann buzzed") && Render.Has(emcee, "Cy buzzed"), "the emcee's fallbacks");

            Check.Ok(t.Game.Buzz(t.Tokens[1]));
            Check.True(Render.Has(Render.WfEmcee(t), "Correct") && Render.Has(Render.WfEmcee(t), "Incorrect"), "judging buttons");
            Check.True(Render.Has(Render.WfPlayer(t, 1), "You buzzed in"), "Bob is told");
            Check.True(Render.Has(Render.WfPlayer(t, 0), "Bob buzzed in"), "the others see who got there first");
            Check.True(!Render.Has(Render.WfPlayer(t, 0), "wf-buzz"), "and can't buzz");

            Check.Ok(t.Game.JudgeQuick(t.Emcee, false));
            Check.True(!Render.Has(Render.WfPlayer(t, 1), "wf-buzz") && Render.Has(Render.WfPlayer(t, 1), "locked out"), "Bob is locked out");
            Check.True(Render.Has(Render.WfPlayer(t, 0), "wf-buzz"), "Ann's buzzer is still live");

            Check.Ok(t.Game.Buzz(t.Tokens[0]));
            Check.Ok(t.Game.JudgeQuick(t.Emcee, true));
            Check.Equal(1, Render.Count(Render.WfTv(t, watching: true), "celebrate"), "the toss-up winner is celebrated on the TV");
            Check.True(Render.Has(Render.WfEmcee(t), "Next puzzle"), "the emcee continues");
        });

        run("bonus screens: 24 face-down cards with no values, the category choice, the clock, and the card turning over at the end", () =>
        {
            var bonus = new[] { new WheelPuzzle("b1", "Place", "THE GRAND CANYON"), new WheelPuzzle("b2", "Thing", "CHOCOLATE CAKE"), new WheelPuzzle("b3", "Person", "ABRAHAM LINCOLN") };
            var t = new WheelTable(["BREAK THE ICE", "A PIECE OF CAKE", "FRESH FALLEN SNOW", "THE GRAND CANYON", "HOMEMADE APPLE PIE", "A QUIET LAKE CABIN"], bonus: bonus);
            for (var guard = 0; guard < 20 && t.S.Phase != WheelPhase.BonusPick; guard++)
                Check.Ok(t.S.Phase == WheelPhase.PuzzleOver ? t.Game.Continue(t.Emcee) : t.Game.SkipPuzzle(t.Emcee));
            Check.Equal(WheelPhase.BonusPick, t.S.Phase, "bonus round");
            var up = t.S.Active;

            var tv = Render.WfTv(t, watching: true);
            Check.True(Render.Has(tv, "BONUS ROUND"), "titled");
            Check.Equal(24, Render.Count(tv, "class=\"wf-card "), "24 cards");
            Check.True(!tv.Contains("40,000") && !tv.Contains("100,000"), "and no prize values on them");
            Check.True(Render.Has(Render.WfPlayer(t, up), "wf-cardbtn") && Render.Count(Render.WfPlayer(t, up), "wf-cardbtn") == 24, "the bonus player has 24 cards to pick from");
            Check.True(!Render.Has(Render.WfPlayer(t, (up + 1) % 3), "wf-cardbtn"), "the others don't");
            Check.True(Render.Has(Render.WfEmcee(t), "Pick one at random"), "the emcee can pick for them");

            Check.Ok(t.Game.PickCard(t.Tokens[up], 11));
            tv = Render.WfTv(t, watching: true);
            Check.True(Render.Has(tv, "picked") && Render.Has(tv, "Place") && Render.Has(tv, "Thing") && Render.Has(tv, "Person"), "the picked card and the three categories show");
            var emcee = Render.WfEmcee(t);
            Check.True(Render.Has(emcee, "Place") && Render.Has(emcee, "Thing") && Render.Has(emcee, "Person"), "the emcee taps one");

            Check.Ok(t.Game.ChooseBonusCategory(t.Emcee, 1));
            Check.True(Render.Has(Render.WfEmcee(t), "consonants to go") || Render.Has(Render.WfEmcee(t), "consonant"), "the emcee is told what's left to call");
            foreach (var letter in "CHZO")
            {
                Check.Ok(t.Game.StageLetter(t.Emcee, letter)); Check.Ok(t.Game.ConfirmLetter(t.Emcee));
                tv = Render.WfTv(t, watching: true);
                Check.True(Render.Has(tv, "FREE LETTERS") && Render.Has(tv, "THEIR PICKS"), "the free letters and the picks sit either side of the clock");
            }
            Check.Equal(WheelPhase.BonusShow, t.S.Phase, "all four are in");
            tv = Render.WfTv(t, watching: true);
            Check.Equal(4, Render.Count(tv, "wf-bl "), "the picks show on the TV (plus the six free letters): 10 letter boxes in all");
            Check.True(Render.Has(Render.WfEmcee(t), "Reveal their letters"), "the emcee reveals them");
            Check.Ok(t.Game.RevealBonusLetters(t.Emcee));
            Check.Ok(t.Game.FinishReveal());
            Check.True(Render.Has(Render.WfEmcee(t), "Your time starts now"), "the clock button");
            Check.Ok(t.Game.StartBonusClock(t.Emcee));
            tv = Render.WfTv(t, watching: true);
            Dump("bonus-clock", tv);
            Check.True(Render.Has(tv, "wf-clock"), "a clock is on the TV");
            Check.True(!Render.Has(tv, "CHOCOLATE"), "without the answer");
            Check.True(Render.Has(Render.WfEmcee(t), "Solved") && Render.Has(Render.WfEmcee(t), "Not solved"), "the emcee rules");

            Check.Ok(t.Game.JudgeBonus(t.Emcee, true));
            tv = Render.WfTv(t, watching: true);
            Dump("bonus-envelope", tv);
            Check.True(Render.Has(tv, "opening"), "the card is being opened");
            Check.True(!Render.Has(tv, "wf-digits"), "with no prize on the page yet");
            Check.True(Render.Has(Render.WfEmcee(t), "Show the prize now") && !Render.Has(Render.WfEmcee(t), "Finish the game"), "the emcee can't finish until it's shown");
            Check.Ok(t.Game.FinishBonusReveal());
            tv = Render.WfTv(t, watching: true);
            Dump("bonus-prize", tv);
            var prize = t.S.Bonus!.Prize!.Value;
            Check.True(Render.Has(tv, $"${prize:N0}".Replace("$", "")) && Render.Has(tv, "turned") && Render.Has(tv, "wf-digits"), "then the card turns over to show the prize, a character at a time");
            Check.Equal(1, Render.Count(tv, "celebrate"), "the winner is celebrated");
            Check.True(Render.Has(Render.WfEmcee(t), "Finish the game"), "the emcee finishes the game");

            var winner = t.S.Players[t.S.Active];
            Check.Ok(t.Game.Continue(t.Emcee));
            tv = Render.WfTv(t, watching: true);
            Dump("winner", tv);
            Check.True(Render.Has(tv, "TODAY&#x27;S BIG WINNER") || Render.Has(tv, "TODAY'S BIG WINNER"), "the TV announces the big winner");
            Check.True(Render.Has(tv, winner.Name) && Render.Has(tv, "wf-winner-amount") && Render.Has(tv, "won today"), "with their name and what they won");
            Check.True(!Render.Has(tv, "wf-tvboard"), "instead of the board");
        });

        run("game list: Wheel of Fortune is playable and points at /wheel-of-fortune", () =>
        {
            var tile = BuzzerGames.Web.Games.GameCatalog.All.Single(g => g.Name == "Wheel of Fortune");
            Check.True(tile.IsPlayable && tile.Url == "/wheel-of-fortune", "the tile points at /wheel-of-fortune");
        });

        run("TV shows only the puzzle, the category and the money; the used-letter board lives on the phones", () =>
        {
            var t = new WheelTable(["BREAK THE ICE", "X", "X", "X", "X", "X"]);
            t.Call('K');
            var tv = Render.WfTv(t);
            Check.True(!Render.Has(tv, "wf-letterboard") && !Render.Has(tv, "Puzzle 1 of") && !Render.Has(tv, "wf-tv-message"), "no letter board, puzzle counter or message on the TV");
            Check.True(!Render.Has(tv, "is up") && !Render.Has(tv, "spin, buy a vowel"), "no turn text on the TV");
            Check.True(Render.Has(tv, "wf-category") && Render.Count(tv, "wf-score wf-") == 3, "category and three scores");

            var player = Render.WfPlayer(t, 1);
            Check.True(Render.Has(player, "wf-letterboard"), "a player's phone has the letter board");
            Check.Equal(1, Render.Count(player, "wf-ltr used"), "with the one called letter struck out");
            Check.True(Render.Has(player, t.S.Category), "and the category");
            Check.True(Render.Has(Render.WfEmcee(t), "wf-letterboard"), "the emcee sees it while waiting for a spin");
        });

        run("board: matched tiles turn blue one at a time, then into letters one at a time", () =>
        {
            var t = new WheelTable(["BETTER LATE THAN NEVER", "X", "X", "X", "X", "X"]);
            t.SpinToCash();
            Check.Ok(t.Game.StageLetter(t.Emcee, 'T'));
            Check.Ok(t.Game.ConfirmLetter(t.Emcee));
            string Board(int lit, int shown) => Render.Html<BuzzerGames.Web.Components.Wheel.WheelBoardView>(new() { ["Tiles"] = t.S.Board, ["RevealLetter"] = t.S.RevealLetter, ["Shown"] = shown, ["LitShown"] = lit });
            Check.Equal(0, Render.Count(Board(0, 0), "wf-lit"), "none blue to start");
            Check.Equal(2, Render.Count(Board(2, 0), "wf-lit"), "two blue after two dings");
            Check.Equal(4, Render.Count(Board(4, 0), "wf-lit"), "all four blue");
            var mid = Board(4, 2);
            Check.Equal(2, Render.Count(mid, "wf-turn"), "two have turned into letters");
            Check.Equal(2, Render.Count(mid, "wf-lit"), "two are still blue");
            Check.Equal(4, Render.Count(Board(4, 4), "wf-show"), "all four letters showing");
        });
    }
}