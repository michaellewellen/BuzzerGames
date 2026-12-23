# BuzzerGames

Making our favorite game shows playable, on phones, with a big screen in the middle of the room.

Right now there are twelve games: **Jeopardy**, **Press Your Luck**, **Password Plus**, **Match Game**, **Card Sharks**, **The Floor**, **Wheel of Fortune**, **$100,000 Pyramid**, **Family Feud**, **America Says**, **The 1% Club** and **Nertz**. The site opens on a
"pick a game" page.

## How a Jeopardy game works

- One **emcee** and three **players**. Everyone joins from the same web address.
- The **big screen** (a TV or projector) opens the site and taps **Create a new game**. That lands on
  `/jeopardy/ABCD/board`, which shows a big QR code while people join and becomes the game board when the game starts.
  The big screen never takes a seat, and it never shows an answer, so it is safe to put on a TV.
- Phones scan the QR code (or type the four-letter room code). That opens `/jeopardy/ABCD`, which offers
  **Join as Emcee** and **Join as Player**. Once the table is full, **Start Game** appears.
- Phones deliberately do **not** show the clue text. Everyone reads the clue off the big screen.
- Contestants call out a category and amount. The **emcee taps that clue** on their phone, and the clue appears on the big screen.
- Buzzers are open the whole time the clue is showing. **First buzz wins.**
- The emcee sees the correct answer and taps **Correct** or **Wrong**.
  Wrong costs points and the clue goes live again for everyone else.
- If nobody knows it, the emcee taps **reveal the answer**. Whoever picked last keeps control.
- Whoever answered last correctly picks the next clue.
- Two rounds, Daily Doubles (1 in round one, 2 in round two), and Final Jeopardy with wagers and typed answers.

## How a Press Your Luck game works

Same setup as Jeopardy: create it on the TV at `/press-your-luck`, one emcee and three players join by QR code.

- **Question round.** The TV asks an open question and the first player to buzz gives a guess out loud. The emcee taps right or wrong (and can type what they said).
  - Right: two bogus answers join it and the guesser earns **3 spins**.
  - Wrong: the real answer plus one bogus answer are shown.
  - The other two players pick one of the three choices on their phones. A correct pick earns **1 spin**. Wrong picks cost nothing.
- **Big Board.** 18 squares, three faces each, so the light really lands on one of 54 outcomes. Fewest spins goes first. A player taps **SPIN**, then **PRESS!** to stop the light. Cash, cash plus a spin, prizes, Pick a Corner, or a **Whammy** that wipes out the money they won *this round*. Whatever a player has when round 1 ends is **locked in** (shown with a lock on the score strip), so a round 2 Whammy can't take it, and the winner is whoever has the most after both rounds combined. Four Whammies and they are out. Spins can be passed to the highest-scoring opponent after at least one spin.
- Two rounds; the second round pays more.
- The light is decided by the server, so a laggy phone can't cheat. `PressLagMs` and `TickMs` in `PressYourLuckGame.cs` control the lag allowance and speed.

**Sound.** The TV has a "Click to turn on sound" button (browsers require a click). It plays built-in beeps. To use your own, drop files in `src/BuzzerGames.Web/wwwroot/sounds/` named `spin` (loops while the light runs and cuts off the moment someone presses) and `whammy` (plays on a Whammy), as `.mp3`, `.wav` or `.ogg`. Anything missing falls back to a built-in beep, and cash and prize results are silent because the host reads the amount.

**Pictures.** Put these in `src/BuzzerGames.Web/wwwroot/images/`: `whammy1.png` to `whammy6.png` (square; every Whammy square on a board gets one picked at random, and the one you hit is blown up in the middle) and `press_your_luck.png` (the logo in the middle, 4 squares wide by 3 tall, shown whenever there is no result). If a picture is missing the game draws a stand-in, so nothing breaks.

**Big Bucks.** One square per board. When the light lands on it, it pays the best cash amount showing on the board at that moment, and that square lights up too.

**Move One Space.** Two squares per board. Landing on one lets the player choose the square on either side of it, seeing what each shows, and take that. It never sits on a corner or next to Pick a Corner or another Move One Space.

**Colors and lights.** Cash squares are dealt one of eight colors (`.c0` to `.c7` in `app.css`), Big Bucks is green, and the square the light is on gets a ring of blinking bulbs.

**Questions.** Write them at `/press-your-luck/questions` (behind the admin passcode, with a link on the Press Your Luck start page): add one at a time (category, question, right answer, two wrong answers people might really say, level 1 or 2, holiday or not) or paste a list, one per line as `Category | Question | Answer | Wrong | Wrong | level`. The bank starts as the built-in questions from `src/BuzzerGames.Core/Data/PressYourLuck/questions.json` and lives in `pyl/bank.json` in the data folder (`PYL_DATA_DIR`, else `FLOOR_DATA_DIR`, so on Railway it survives deploys). Each game deals six from different categories; round 2 favors level 2, and a holiday question only appears when the holiday box is ticked. **Questions don't repeat**: every question that has been dealt is remembered (across games and rooms, and restarts) and stays out until the emcee taps **Reset the questions** in the lobby or on the game-over screen. If the bank runs out of fresh questions, used ones come back only as needed to fill a game. It does not use the Jeopardy bank.

**Editing the board.** `src/BuzzerGames.Core/Data/PressYourLuck/board-1.json` and `board-2.json` hold the square counts, the cash values and the prize list for each round. Round 1 leans on the newer show (lots of `+ SPIN`), round 2 on the older one (more prizes). Whammies per face (2, 3 and 4) are set there too. The values are my guesses, not the real 80s table.

## How a Password Plus game works

Five people: **Emcee**, **Team A** (player 1, player 2) and **Team B** (player 1, player 2). Everyone joins from a phone; the TV
is the `/board` address.

**A puzzle (a round)** has a secret "big word" (always a person, place or thing) and five password words that hint at it, played one after another, getting easier: word 1 is true but almost useless, word 5 makes it obvious. The game is **spoken**: clues and guesses are said out loud, nothing is typed. The TV shows the puzzle board, modelled on the show's Password Puzzle (the neon sign on top, five stacked word slots below), with the two team scores underneath. A word appears in its slot only once it is guessed or posted, and when the puzzle is solved the big word replaces the sign.

**Roles swap per puzzle, not per word.** In puzzle 1 player 1 on each team gives clues and player 2 guesses; in puzzle 2 they swap; and so on.

**A word.** The clue-giver's phone shows the password; the guesser's phone is idle (guessers never see it). The team on the clock gives ONE spoken word and their guesser says a guess. The emcee rules with three buttons: green ✓ (the guesser got the word), red ✗ (wrong) and yellow ! (invalid clue: more than one word, part of the password...). Wrong or invalid, and the turn passes to the other team; an invalid clue costs only that clue. Each side gets 3 tries, 6 in all. If nobody gets the word it goes up on the board, control stays where it was, and the puzzle carries on (nobody gets a shot at the big word from that one).

**Control.** A coin flip decides who has control for the first word. At the start of *every* word both clue-givers see the new password, and the clue-giver on the team with control decides **Play** (their team gives the first clue) or **Pass** (the other team does), based on how clueable the word looks, so there is real strategy in being the second team to clue. Whichever team gets a word right takes control (or keeps it), even if they then miss the big word. When a team **solves the big word** and scores, control goes to the *other* team for the next puzzle, so one team can't run away with the game. If nobody gets a word, control doesn't move.

**The big word.** When the emcee marks a word right, just that word is revealed and only that guesser may try the big word; the emcee rules it right or wrong. Right: the puzzle is over, it scores, and everything is revealed. Wrong: the puzzle carries on to the next word, and that team keeps control. The exception is word 5: the guesser, then their clue-giver, then the other team's guesser, then their clue-giver. If nobody gets word 5, the last team to guess a word in this puzzle starts that same chain. If nobody guessed a single word, the puzzle is thrown out.

**Scoring.** Puzzles are worth 100, 100, then 200 each. The first team to **500** goes to the bonus round. Only one team scores per puzzle, so there are never ties, and the game just deals more puzzles if it needs them. 

**The bonus round.** The winning team gets ten single words in alphabetical order, one per letter, starting at a random letter and wrapping from Z back to A (so Q to Z, or X to G). It runs on the TV with a 60-second clock, the ten letters typed out (A B C D…), and the current word in giant type. One partner faces the TV and gives clues out loud; the other sits with their back to it and guesses. Nobody uses their phone: **only the emcee rules**, with three buttons: a green ✓ (got it), a yellow PASS, and a red ✗ (a clue rule was broken, so the word is zapped). A passed word goes to the back of the line and comes up again after the J word if there is still time; a zapped word is lost for good. $100 per word, **$10,000 for all ten**. The clock is the server's, so the round ends by itself when time is up. Before starting, the emcee can swap who gives the clues (player 1 does by default).

**Bonus words.** `src/BuzzerGames.Core/Data/Password/bonus-words.txt`: one word per line, in any order (the letter is just the first letter), `#` for comments. Single words only: common things, places, or a first or last name of someone famous ("Clinton" yes, "Anderson" too vague). Just paste more words in and rebuild; the checks make sure every letter has enough. Words that were dealt recently are skipped, so games on the same night don't repeat until a letter runs out of fresh ones.

**Playing again.** After the bonus round the emcee chooses: *same players* (everyone stays signed in), *switch partners* (same phones, no QR code; the two second players trade teams, so A1 + B2 play B1 + A2), or *new players* (back to the lobby, everyone scans again).

**Emcee tools.** The emcee's phone shows the password, the big word and the other answers to accept, and has the ✓ / ✗ / ! buttons and Correct / Wrong for the big word. "Swap this puzzle" (two taps, to be safe) throws out a dud puzzle and starts the next one at word 1, with scores and control untouched.

**What makes a good password.** The clue-giver only ever sees the password in play, never the big word, so a clue that leaks the big word is legal (that's part of the fun). The one thing that matters is that a password is easy to *clue*: concrete and vivid with an obvious association. Abstract words (think, open, blow) have no single hook and make a miserable password. (The bonus round is different: the guesser knows the letter, so abstract words work there.)

**Puzzles.** `src/BuzzerGames.Core/Data/Password/puzzles.json`: each entry has a `kind` (Person, Place or Thing), the `answer`, five `words` ordered from vague to obvious, and optional `alsoAccept`. Each game deals 12, avoiding the same kind twice in a row.

## How a Match Game works

An **emcee**, a panel of **celebrities** (two or more, no upper limit) and two contestant **teams, A and B**. The teams never log in: they
just know which team they are on and speak their answers out loud. Only the emcee and the celebrities use phones.

1. **Each team gets three questions**, alternating A, B, A, B, A, B. The emcee reads a fill-in-the-blank question about a family member.
   Every celebrity in play types a secret answer on their phone, then the emcee closes the answers. The team says its guess out loud
   (the emcee may type it in to show on the TV).
2. **The reveal.** The celebrities reveal in seat order, each with their own button, so they can explain their answer or get excited. The emcee
   rules **match** or **no match** on each one, and the TV stamps the result. Each match is a point for the team that is up.
3. **A celebrity who matches sits out that team's remaining questions.** Each team tracks its own list, so if Team A matches celebrities 1, 2 and 3
   its next question uses only 4, 5 and 6, while Team B still has everyone. Only the celebrities in a question answer and reveal.
4. **An early win.** After each full round (one play by A, one by B), if exactly one team has matched every celebrity, that team wins on the
   spot and goes to the Super Match. If both teams matched everyone, it goes to the tiebreaker.
5. **Ties** after the six questions are settled by one tiebreaker question per team with every celebrity back in play, repeated until someone leads.
6. **The Super Match** goes to the winning team. Each blank has three fixed popular answers worth **$500, $250 and $100**
   ("Super ___": Mario, Man, Market). Part one is all spoken: the emcee picks three celebrities as advisors, they advise the contestant out loud
   (they may all be garbage), and the contestant says an answer. The emcee records which popular answer it matched, if any, and only that answer
   sets the stake, or a consolation **$50** if it isn't on the board. Then the emcee reveals the board slowly, $100 first, then $250, then $500.
   The matched row lights up, and all three are shown. Part two uses the phones again, with a second, different Super Match blank: the contestant plays for **ten times** the stake and picks one celebrity,
   who secretly types an answer. The contestant says theirs out loud, the celebrity does the reveal on their own phone, and the emcee judges an exact match.

Celebrities who join after the start play from the next question. After the game the emcee can play again with the same panel.

**Question bank:** there are no built-in questions: write your own at `/match-game/questions` (behind the same admin passcode as the other editors; there is a link on the Match Game start page). Write each question with a blank (`___`) and `{name}` where a family name goes, add them one at a time or paste a list (one per line), and edit the family names and the Super Match blanks on the same page. A game can't start until there is at least one question; with a small bank it just repeats some. The bank lives in `match/bank.json` in the data folder (`MATCH_DATA_DIR`, else `FLOOR_DATA_DIR`, so on Railway it sits on the same Volume and survives deploys). `src/BuzzerGames.Core/Data/Match/match-game.json` only holds the starter names and Super Match blanks used the first time the game runs.

## How a Card Sharks game works

One emcee runs everything from a phone; the two teams just play out loud. The TV shows the survey question and both rows of cards.

1. The emcee reads a survey question ("We asked 100 married men..."); the answer is a number from 0 to 100, visible only on the emcee's phone.
2. The guessing team says a number and the emcee types it in. The other team calls higher or lower. A right call wins control; a wrong call (or an exact hit) leaves control with the guesser. The guesser alternates each question.
3. The team in control gets its base card turned over and may keep it or swap it once for the top card of its own 52-card deck (final). Whichever card they end up with is **locked in**. Then it calls higher or lower on each next card. A tie is a miss. Aces are high.
4. The first card is frozen by default, so a miss never takes it. After a right call the team may freeze at a later card: its progress is locked and the turn ends. A miss removes every card turned since the last freeze (or since the first card), and the other team plays its row (first card turned and locked, no swap, it may freeze and may win).
5. Completing the row (7 cards in games one and two, 4 in the tiebreaker) wins the game. Four questions per game; the fourth is sudden death: the control winner decides who finishes, no freezing, finish or lose.
6. First to two games wins the match.

**Money Cards (the bonus round).** The match winners start with $200 and one 52-card deck. Bet at least $50 and call higher or lower on each card (a tie loses the bet). The bottom row is the base card plus 3 more; clearing it moves the last card up to start the $400 row (+$400), and clearing that moves its last card up to the Big Bet row (+$1,000), where one bet of at least half the money decides the prize. The base card of each row can be kept or changed once. Lose everything on a bet and the card that sank you moves up to the next row with that row's money ($400, then $1,000), so one bad bet doesn't end it. Only losing everything on the Big Bet leaves $0.

Survey questions live in an editable bank at `/card-sharks/questions` (stored at `cardsharks/bank.json` in the data folder; `CARDSHARKS_DATA_DIR`, else `FLOOR_DATA_DIR`). Add one at a time (question plus the real result) or paste a list, one `Question | answer` per line. The built-in questions come in marked **placeholder (made-up result)**, since their numbers were invented; one button removes them all once you have real surveys. Questions don't repeat until the emcee taps "Put all the questions back in play" (lobby and end-of-match screens, or the questions page).

## How a Floor game works

Create it on the TV at `/the-floor`. Everyone scans the QR code; one person joins as the **emcee**, everyone else joins as a **player**.

- **Pick an expertise.** Each player picks one topic (Dog Breeds, Acronyms, Movie Posters...). A topic can be held by one player at a time.
- **Build the floor.** The emcee taps **Build the floor** (4 to 20 players). Each player gets one square, packed into as close to a block as possible
  (a ragged top row is fine). Each territory shows the player's name and **all** their topics.
- **First challenge.** The first challenger is chosen completely at random. A challenger may only challenge a **neighbor** (a square sharing an edge).
- **The duel.** Both players are quizzed on the **defender's** topics. The challenger goes first. Each player has their own clock (45 seconds by default);
  only one runs at a time. The picture is on the TV, the answer is on the emcee's phone only. The emcee taps **Correct** (the clock passes to the other
  player and a new picture comes up) or **Pass** (the answer shows to the room for 3 seconds with the clock still running, then a new picture).
  Run out of time and the whole TV goes red. Undo takes back the last Correct or Pass, and Pause stops the clocks.
- **The takeover.** The winner takes the loser's territory, and (unless the emcee switched **Winner inherits topics** off) the loser's topics too.
  A defender with several topics is asked a mix, their own topic a little more often. The winner challenges next, or can **pass**:
  another living player is then picked at random and has to challenge (a turn that was passed to you can't be passed on).
- **The final duel.** With two players left there are no neighbors to challenge. The player who won the duel that left two chooses: **their list** (every topic they have won, and they go first) or **the other player's list** (and the other player goes first). Pictures come only from the chosen list, with the same lean toward the owner's home topic as any duel. The emcee can choose for them, or take the choice back before the duel starts. If the chosen list has run low, its owner picks a new topic first.
- **Running out of pictures.** A picture is never shown twice in a game. If a defender's topics have run low they must pick a new topic before they can be
  challenged (or the emcee assigns a random one). If a duel runs out of pictures mid-way, whoever has more time left wins.
- **Topics get used up.** A topic picked in one game can't be picked in the next until the emcee taps **Make all topics eligible again** in the lobby.

### Topics and pictures

Open `/the-floor/topics` (there is a link at the bottom of the Floor start page). Make a topic, then paste screen clips straight in
(**Win+Shift+S**, then **Ctrl+V**), type the answer, and press Enter. Or drop in many files at once; the answer is guessed from the file name.
Pictures are shrunk to about 900 pixels in your browser before they are uploaded.

- A picture's **file name is its answer**: `golden-retriever.jpg` is shown to the emcee as "Golden Retriever". `_2` or ` (2)` on the end is ignored.
  Anything a file name can't spell (a colon, say) is kept in an `answers.txt` beside the pictures.
- A topic can also hold **text prompts** (`prompts.txt`, one per line: `clue | answer | other accepted answers separated by ;`).
- A topic needs at least 20 pictures before players can pick it (`FLOOR_MIN_PROMPTS` changes this). A duel uses roughly 35 to 50 pictures,
  and a topic that keeps winning gets quizzed again, so **aim for 100 or more per topic**. The topics page shows a rough "duels" estimate.
- Three small text topics ship inside the program (Acronyms, Finish the Book Title, Name the Movie from the Quote) so there is something to play on day one.

### Sound on The Floor

Every sound is generated in the browser (Web Audio), so there are no audio files to host. Only the TV plays sound. Chrome blocks audio until someone interacts with the page, so tap **Tap for sound** in the TV's top bar once (the first click or key press on the TV also turns it on). The choice is remembered. Hear every effect without a game at `/the-floor/sounds`.

### Railway setup for The Floor

Pictures and the list of used-up topics live in a folder, so on Railway they need a **Volume**:

1. Service → **Volumes** → add a volume mounted at `/data`.
2. Service → **Variables**: `FLOOR_DATA_DIR` = `/data`, and `FLOOR_ADMIN_PASSCODE` = a passcode of your choosing (the topics page is locked without it).
3. Redeploys keep everything in `/data`. Without the volume the pictures vanish on every deploy.

On your own computer neither variable is needed: pictures go in a `floor-data` folder (ignored by git) and the topics page opens without a passcode.

## How a $100,000 Pyramid game works

- Only an **emcee** (one phone) and a **TV**. Create the game on the TV (`/pyramid`); it shows a QR code. The emcee scans it, taps **I'm the emcee** (no name, no password) and **Start Game**. The emcee organizes two teams offline ("Team A" and "Team B").
- A **game** is six topics in a pyramid, three per team, 7 words each (21 is perfect). The emcee reveals the topics one at a time, the team up picks one, and the emcee taps it. The clue giver faces the TV, the guesser doesn't. The emcee reads the description, taps **Start the clock**, and the TV shows the clock, the current word and the team's score. The emcee marks each word ✓, ✗ (dead) or **Pass** (goes to the back). A round is 30 seconds for 7 words, 1 point each.
- The team with the lower score picks first each round; a tie keeps the order. One topic per game is a **Mystery 7**: the team only gets the title, and the emcee reveals what the words had in common afterward (7 of 7 wins a special prize).
- A tie after six topics goes to the **tiebreaker**: a coin flip decides who picks one of two letters, the other team gets the other, and each gets seven words starting with it. Repeat until someone wins.
- The winner plays the **bonus pyramid**: 60 seconds, six subjects ("Things a toaster might say"), the emcee marks **Valid** (the square turns to dollars), **Invalid** (gone for good) or **Pass** (tap a passed square to come back). $25,000 for all six (the squares alone add up to $12,000), or $100,000 (squares add up to $40,000) when the same team reaches the pyramid twice. The emcee can override the prize.
- A **match** is two games; between them the emcee swaps the celebrities. Topics are managed at `/pyramid/topics` (same passcode as The Floor and Wheel).

## How a Family Feud game works

- Only an **emcee** (one phone) and a **TV** (a laptop on the big screen). Create the game on the TV (`/family-feud`); it shows a QR code. The emcee scans it, taps **I'm the emcee**, names the two families and taps **Start Game**. Nobody else signs in.
- **Buzzers are the mouse**: for the face-off, one family's player clicks the **left** button on the laptop and the other the **right** button (the right-click menu is suppressed). First click wins the buzz.
- Each round: the emcee reads the question, the families face off, and the emcee marks the first answer. The better answer chooses to **play or pass**. The family in control keeps going: the emcee taps the answer on his phone when it's on the board (the panel slides left to show the answer and its points) or **Strike** when it isn't. Three strikes and the other family gets one **steal** answer. Whoever wins the round banks the points. The round's points go onto that family's score the instant it's won, and the emcee then reveals what was left on the board one answer per tap, bottom to top.
- Rounds 1 and 2 are worth face value, round 3 is **double**, round 4 onward **triple**, until a family reaches **300**. The game picks the boards to match: rounds 1 to 3 get longer boards (five to eight answers), and the triple rounds get four-answer boards, the winner-takes-all finish. Skipping a question gets you another of the same kind, and a bank short of four-answer boards just uses whatever it has. Points are banked when the emcee taps **Continue**.
- **Fast Money**: one player from the winning family answers five questions, then a second player answers the same five (repeating the first player's words is rejected). There's no clock: the emcee just types as fast as they talk, and the survey answers aren't on his screen while he reads. When a player finishes, their answers are revealed right away, before the next player comes in: the emcee taps **Reveal** to show what they said, then taps the survey answer it matches (so "Potato" can count as "Potatoes") or the **zero**. The second player can't be matched to a survey answer the first already got. Once the reveal is done the first player's answers are covered up again (their score stays on the board) so the second player can't read them. The second player comes in, sees that score, and turns their back to the screen; the emcee then taps **Reveal [player 1]'s answers for the audience** and all five answers and points go up. They stay up through the second player's turn and reveal, so the two sets can be compared as it happens. After the second player, every answer is shown and the total is checked against **200**.
- **The question is never on the TV.** The emcee reads it aloud (and repeats it for each contestant); it is only on his phone, along with every answer. The TV shows just the round, the board, the strikes and the scores.
- A board holds three to eight answers. Questions live on `/family-feud/questions` (behind the same passcode as the other admin pages): add one at a time or paste lines like `Name something you bring to the beach | Towel: 38 | Sunscreen: 25 | Umbrella: 15`.
- The bank ships with about 6,500 **real Family Feud boards** (real survey counts) from the ProtoQA dataset, filtered for a family crowd: nothing with drinking, drugs, sex, violence or crude language, and at least four answers. They're bundled as `Data/Feud/feud-starter.json` and loaded the first time the game runs. Redeploying with a newer starter set swaps out the older set's questions and leaves any you added yourself. To rebuild the bundle, or make a smaller file to paste into the questions page: `git clone --depth 1 https://github.com/iesl/protoqa-data`, then `python tools/import_protoqa.py protoqa-data --json src/BuzzerGames.Core/Data/Feud/feud-starter.json` (or `--text feud-import.txt -n 300`).
- Question data: ProtoQA (Boratko et al., 2020), licensed CC BY 4.0, https://github.com/iesl/protoqa-data.
- The TV never contains an unrevealed answer in its page; only the emcee's phone has the full list.

## How an America Says game works

- Only an **emcee** (one phone) and a **TV**. Create the game on the TV (`/america-says`); the emcee scans the QR code, names the teams, picks the clock (30, 45 or 60 seconds) and starts.
- Three rounds. Each team gets its own puzzle each round: a fill-in-the-blank with **seven answers**, shown as first letters and a line. The emcee taps each answer he hears. Answers are worth 100, 200, 300; all seven in time adds 1,000, 2,000, 3,000.
- **Starting a turn:** the emcee taps **Start the game** (later turns: **Show the puzzle**) to put it on the TV, reads the question while the team looks, then taps **Start the clock**.
- **Turns:** the TV shows PLAYER 1 to 4. "Wrong, next player" moves it along. "Out of turn" takes 5 seconds.
- **Steal:** when time runs out the other team guesses, untimed, until its first miss. "Beat the buzzer" credits an answer that was said in time but tapped late. Afterward the emcee taps the missed answers to reveal them one at a time (a lost bonus round works the same way).
- **Tie:** one question, first letter of the top answer; left or right mouse button on the TV buzzes. A miss gives the game to the other team.
- **Bonus:** every puzzle goes up for a look with the clock stopped, and the emcee starts it. Finishing a puzzle stops the clock; the emcee then shows the next one. The pass also stops the clock. 60 seconds, four puzzles wanting the top 1, 2, 3 and 4 answers, one pass on the first three. All ten wins $15,000.
- **Puzzles** are added at `/america-says/questions` (admin passcode), one at a time or pasted: `level | question | seven answers`, most popular first. Level matches the round. Bonus puzzles are `B | question | one to four answers`. The bank starts empty; "Load practice puzzles" adds a few to try the game with.

## How a 1% Club game works

Create it on the TV at `/one-percent`. Any number of players scan the QR code and type a name; the emcee scans the same code and taps **I'm the emcee**.

- **The stage.** Everyone gets a number, shown on their phone and on a lit seat on the TV. Between questions the TV shows the studio, and the lights of anyone just knocked out switch off one by one.
- **Fifteen questions**, from the 90% one down to the 1% one. For each, the emcee taps **Show the question**, reads it out, then **Your time starts now** for 30 seconds. Players type (or tap a choice) on their phones.
- **The emcee has the last word.** Before anything is revealed, the emcee sees every answer, with identical ones grouped, and can tap to overrule. Marking already forgives capitals, spacing, "the", and numbers written as words. **Wait, go back and re-check** undoes a reveal.
- **Money.** Everyone starts with $1,000. Miss a question and yours goes in the pot; you keep answering for pride. From the 50% question each player has **one pass**, which also costs their $1,000 but keeps them in.
- **If everyone still in misses, nobody goes out**, so somebody always reaches the 1%.
- **The 1%.** Each finalist takes the buyout ($200 for every player who started, split between the finalists) or plays for the pot. Playing puts their own unspent $1,000 in. Those who get it right split the pot.

**Question maker** at `/one-percent/questions` (admin passcode). **Load the 60 starter puzzles** first, or write your own: a difficulty, the question, an optional picture, and either a typed answer or two to six choices. Each choice can be words, a picture or both. Big phone photos are shrunk before upload. There is also a paste-import box, and **Upload a question pack**: one zip holding `pack.json` (`{"questions":[{"percent":90,"question":"","answer":"","accept":[],"choices":[],"why":"","picture":"pictures/a.jpg","choicePictures":[]}]}`) and the pictures it names. Loading the same pack again adds nothing.

**Sound.** Built-in beeps. To use your own, add `onepercent-start`, `onepercent-think` (plays under the 30 seconds), `onepercent-tick`, `onepercent-timeup` and `onepercent-reveal` to `wwwroot/sounds/` as `.mp3`, `.wav` or `.ogg`.

## How a Nertz game works

Everybody plays solitaire at the same time onto shared piles in the middle. Make a game at `/nertz`; the TV shows the middle and the scores, and everyone scans the QR code and types a name. There is no emcee. Up to 16 players. The lobby has two steps: each player picks one of the twelve decks in the box (one player per deck) and settles on it, and only when everyone has can anyone deal; its back, with the NERTZ badge in that deck's colors, and the color of its card frames are theirs for the game. A table of more than twelve gets extra decks handed out automatically.

Each phone has a 13-card Nertz pile, four work piles and a stream flipped three at a time. Tap a card, then tap where it goes; **double-tap** a card to send it to the middle (aces start piles, then build same-suit up to king). Work piles build down in alternating colors. The server decides every race in arrival order, so exactly one player gets each card. Emptying your Nertz pile ends the round: +1 per card in the middle, -2 per Nertz card left. The score sheet on the TV and the phones has a column for every round, with the round's best score starred and the overall leader crowned. First to the target score (50 to 200, default 100) wins; if two-thirds of the table vote "We're stuck" the round ends with no caller.

The lobby also lets anyone pick how the table looks for everybody: the table color, and the card fronts (classic, or a four-color deck with green clubs and blue diamonds). The deck backs are in `wwwroot/backs/` (0.png to 15.png). Card pictures are the public-domain Byron Knoll deck, rendered to `wwwroot/cards/{Rank}{Suit}.png` (for example `AS.png`, `10H.png`), with the four-color set in `wwwroot/cards4/`. To use another deck, replace those 52 files with the same names.

## How a Wizard game works

A trick-taking game for three to six seats. Make a game at `/wizard`: **on this phone** (you play from the phone; the TV is optional) or **for the TV** (the TV shows the table and the scores, and everyone scans the QR code). Up to six people join; the lobby picks the number of seats (3 to 6) and how well the computer players play (**Easy**, **Medium**, **Hard**, or **Random**, which gives each computer its own level). Empty seats are filled with computer players when the game starts.

**Rules as built.** 60 cards: the 52 ordinary cards (ace high), four Wizards and four Jesters. The game has 60 / seats rounds (20 at three seats, 15 at four, 12 at five, 10 at six); round *r* deals *r* cards each. The next card is turned up for trump (a Wizard lets the dealer choose the trump, a Jester means no trump, and the last round has no card to turn). The dealer moves one seat clockwise each round. **Bidding is free** (zero up to the number of cards), starting with the player to the dealer's left and going clockwise, so you see the earlier bids before you bid. That player also leads the first trick; the winner of each trick leads the next. Follow the suit led if you can; a Wizard or a Jester can always be played. The first Wizard wins; otherwise the highest trump; otherwise the highest card of the suit led. A Jester led leaves the suit to the first ordinary card played after it, and a trick of nothing but Jesters goes to the first. Score: exactly your bid is 20 plus 10 a trick; otherwise minus 10 for every trick you were off.

**On the phone.** The table is a polygon (a pentagon for five seats, a hexagon for six) with you at the bottom and everyone else round the edge in turn order. The card each seat has played lies in front of it, the trump card is in the middle, and each seat shows its bid, the tricks it has taken, its score and the dealer's button. Keeping track of who is out of which suit is up to you (the computer players do track it). To play a card: tap it to lift it, tap it again to play. Cards you may not play are dimmed. After a trick the cards stay on the table for a couple of seconds with the winner outlined. At the end of a round everybody sees the score sheet (best score of each round starred, leader crowned) and anyone taps to deal the next.

**The computer players.** They only know what a person at the table would: their own hand, the cards that have been played, and the suits others failed to follow. Easy counts roughly and plays carelessly. Medium estimates its tricks card by card, adjusts for the other bids, and plays each trick toward its own bid (win as cheaply as it can while it needs tricks; dump Jesters and high cards when it doesn't). It treats a Wizard as a trick in the bank: while its Wizards cover the bid it holds them and plays the rest of its hand to lose, chases any extra tricks with ordinary cards, and spends a Wizard only when every remaining trick must be won, except that a bot holding a Wizard that covers its bid will sometimes lead it early: the chance grows with the Wizards still unseen and the tricks left to play, drops to nothing once the other Wizards have shown, and each bot has its own temperament (set when the game starts), so you can't count on any bot doing the same thing every time. Hard works out what the others could be holding, deals those cards out at random over and over, plays each guess to the end and picks the bid or card that scores best on average (about a tenth of a second a move, set by `WizBots.HardSamples` and `HardBudgetMs`).

**Card art.** The Wizard and Jester art and the card back are Mike's own; every Wizard uses one picture and every Jester another: `wwwroot/cards/WZ1.png` to `WZ4.png`, `JT1.png` to `JT4.png` and `WZBACK.png`. The ordinary cards are the same `wwwroot/cards/` set Nertz uses. To use different art (your own scans, say), replace those files and keep the names.

## How a Pictionary game works

Two teams, any size (at least two players each), race round a 55-square winding board. Make a game at `/pictionary`; the TV shows the board only, and everyone scans the QR code, types a name and picks a team. There is no emcee: anyone can start the game, and the rival team is the judge.

- Each team has a fixed drawing order. The drawer draws on their phone and the team's phones show it live; teammates guess out loud.
- **Judging (honor system).** In an ordinary round the word shows on every phone of the OTHER team, and they tap "They got it" when the drawer's team says it. In an all play both drawers see the word, and each team gets a "They got it" button to tap when the other team says it. Whoever taps first settles the round.
- Winning a drawing means the team rolls the die (swipe it on the phone) and moves that many squares, then draws again.
- The board colors are the categories: yellow P (people, places, animals), blue O (objects), tan A (actions), green D (difficult), red AP (all play). A card has all five words, and one or two of the non-AP words get a diamond and are played as all play.
- **All play**: both teams draw the same word at once. If the other team guesses first they steal the turn, but they don't move until they win a drawing on their own turn.
- Winning a drawing while standing on square 55 (the finish, an all play) wins the game.
- Only a word that is actually drawn is used up; the other words on the card go back in the shuffle.
- Defaults: 60 seconds to draw (changeable in the lobby), a random team starts, and a timeout passes the turn without moving anyone. Before the clock starts, anyone can swap an absent drawer, deal a different card, or start the clock.

Words: 250 per category come built in. `/pictionary/words` (admin passcode, same as The Floor's) lets you add and remove words and reset which have been used. The bank lives in a `pictionary/` folder inside `PICTIONARY_DATA_DIR`, or else `FLOOR_DATA_DIR`, so on Railway it shares the volume The Floor already uses.

## How a Taboo game works

Two teams, two or more players each, and no emcee. Create the game on the TV (Board Games), everyone scans the QR code and picks a team, then choose the **pink** or **blue** cards and start from any phone.

- The clue giver sees the card and a Pass button. Their teammates see only the clock and guess out loud.
- The other team sees the card too. They start the clock, hit **BUZZ** for a taboo word (the clock stops while they rule), and tap **Correct**.
- +1 for a right answer, -1 for a violation, one free pass per turn and -1 for each pass after it. A turn never scores below zero, and the card on screen when time runs out scores nothing.
- A round is a turn for each team. The game ends once everyone on the bigger team has given clues; a tie plays another round.
- After each turn the TV lists every card and what happened to it.
- A card that has been dealt doesn't come back until you reset that color (lobby settings or the card editor).

The card editor is at `/taboo/cards` (admin passcode). It refuses a second card for the same answer word. Cards and the used list are saved in `taboo/` in the data folder.

## How a Telestrations game works

4 to 12 players, no teams and no emcee. Create the game on the TV (Board Games) and everyone scans the QR code.

- Everyone gets a card of five words. One die roll for the table: 1 to 5 picks that word, 6 means everyone chooses.
- Books alternate between drawing and guessing and travel in joining order. There is no clock; books queue up behind slow players.
- With an even number of players you draw your own word first. With an odd number your neighbor draws it, so books end on a guess. A book stops after 8 pages.
- Someone with nothing on their pile can skip a player whose phone has died. That book may then end on a drawing.
- At the end the TV shows one book at a time and its owner turns the pages. No score.

Words are edited at `/telestrations/words` (admin passcode). Drawings are only kept in memory, so a restart or redeploy ends a game in progress.

## How a Qwixx game works

Board Games, then Qwixx. One to eight people, each on their own phone (best held sideways), with an optional TV that shows the dice and every sheet. Computer players can be added up to a table of five; someone playing alone gets at least one.

- **Rolling.** The roller shakes the phone and stops, or grabs the dice and slides up.
- **White dice.** Everyone may cross off the sum of the two white dice in any row. Choices stay hidden until everyone has made one.
- **Coloured die.** The roller alone may then add one white die to one coloured die and cross that off in that colour.
- **Crossing off** is optional and goes left to right. A roller who crosses nothing all turn takes a -5 penalty.
- **Locking** the last square of a row needs five crosses already in it, and the lock counts as one more. That colour's die leaves the game.
- **The end** comes when two rows are locked or someone has four penalties.

## Couch games and the installable app

`/couch` lists the games that need no TV and no emcee (Yahtzee, Qwixx, Wizard): one tap starts a phone-only game and shows its room code, and anyone else types the code on the same page. The site is also an installable web app (`wwwroot/manifest.webmanifest`, which opens `/couch`). On Android, Chrome's menu offers "Install app"; on an iPhone, Safari's Share button has "Add to Home Screen". It still needs an internet connection, since the games run on the server.

## How a Hearts game works

Hearts is for one to four people at `/hearts`; computer players fill the empty seats, so two on the couch is a full game. Every heart is worth 1 point and the Queen of Spades 13, and the lowest score wins.

- **Passing:** each hand starts with passing three cards: left, then right, then across, then no pass, and round again. Tap three cards, then the button.
- **Playing:** the 2 of clubs leads. Follow suit if you can. Nobody can lead a heart until one has been played (only a heart breaks hearts, the Queen of Spades doesn't), and there are no points on the first trick.
- **Shooting the moon:** take all 26 points and you choose: subtract 26 from your own score, or add 26 to everyone else's.
- **The end:** the game ends when someone reaches 100, and the lowest score wins. Ties share the win.
- **Computer players:** Easy, Medium, Hard, or Random, which gives each computer its own level so you can't be sure who is who. Hard plays out guesses about the unseen cards before every move.
- **Screens:** it is fully playable on phones alone (start it from `/couch`). The TV screen at `/hearts/{CODE}/board` is optional and never shows anybody's hand.

The rules live in `BuzzerGames.Core/Hearts`, with the pure engine in `HeartsGame.cs`, the bots in `HeartsBots.cs` and the checks in `tests/BuzzerGames.Core.Checks/HeartsChecks.cs`.

## How a Wheel of Fortune game works

Create it on the TV at `/wheel-of-fortune`. The emcee and three players scan the QR code: the players take Red, Yellow and Blue in the order they join, and the emcee taps **Start Game**. Six regular puzzles are played, with a Triple Toss-Up set after puzzles 2 and 4 and the Bonus Round at the end (any of those is skipped if the puzzle store has none of it).

- **The TV** shows only the puzzle, the category and everyone's money (the letters used, whose turn it is and what happened are on the phones). When someone spins, the wheel fills the screen in a tilted view, then swings in close on that player's clicker. Matching tiles turn blue one at a time with a ding each, then turn into the letters one at a time. The wheel has a peg every 5 degrees, so every wedge clicks three times. Tap **Tap for sound** once on the TV (the first click also does it).
- **Players' phones** have the category, the letters used so far, and on their turn a spin pad: put a finger on the circle, swirl it and let go. How fast the finger was moving as it let go sets the spin (nothing on screen shows the strength, and one particular speed brings the wheel back to the same wedge). The speed range is set by `MIN_SPEED` and `MAX_SPEED` at the top of `wwwroot/js/wheelpad.js`. Everything else is said out loud.
- **The emcee's phone** shows the secret answer. They tap the letter the player says, see **Confirm K**, then confirm (so a typo can't cost anyone a turn), buy a vowel for a player, mark a solve **Correct** or **Incorrect**, skip a puzzle, and **Undo** any step.
- If the TV page is closed, the emcee's phone finishes the spin and the reveal itself a few seconds late, so the game never gets stuck.

**Rules as built.** Three players, six regular puzzles (puzzle n starts with player (n-1) % 3). The wheel has 24 wedges of 15 degrees: 21 cash wedges ($500 to $5,000), one Bankrupt, one Lose a Turn, and one wedge split into three 5-degree slices (Bankrupt, $1,000,000, Bankrupt). Landing on the Million slice picks up the wedge and pays $1,500 a letter; the wedge then becomes a plain 15-degree Bankrupt for the rest of the puzzle. Consonants pay the wedge value per letter, vowels cost $250 from the round bank (charged even on a miss), a wrong letter passes the turn, Bankrupt wipes the round bank (and a held Million wedge is lost for good). Only the puzzle solver banks the round money. The emcee types each letter, confirms it (typos happen), and judges solves. Undo is available all game.

**Triple Toss-Ups.** A set is three themed puzzles worth $1,000, $2,000 and $3,000. The TV shows the puzzle and its category (the dollar amount is for the emcee to say, not on the screen), the emcee taps **Start the toss-up**, and letters reveal one at a time (the TV drives the pace; the emcee also has **Show another letter** as a fallback). Anyone can hit **BUZZ** on their phone; the first one in is announced and the emcee judges. A wrong answer locks that player out for the rest of that puzzle. If every letter shows and nobody gets it, the puzzle ends. The winner is celebrated, and the money banks when the emcee continues.

**Bonus Round.** The leader plays (a tie is broken at random). They pick one of 24 face-down cards on their phone ($40,000 to $100,000; if they won the Million wedge, one random card is $1,000,000). The emcee taps one of three categories and the puzzle goes up with RSTLNE showing. The TV puts the **free letters on the left**, the clock and card in the middle and **their picks on the right**, so every hint is on screen for the last seconds. The player calls **all four letters at once** (three consonants and a vowel); the emcee types them in and they appear on the right, but nothing changes on the board until the emcee taps **Reveal their letters**, and then the matching tiles light up and turn into letters slowly, one at a time. Then the emcee taps **Your time starts now** and the TV counts down 10 seconds (`BonusSeconds` in `WheelRules.cs`). The clock is for show: the emcee judges the answer (**Solved** or **Not solved**). Either way the puzzle shows and the card is opened slowly (it shakes and ticks, then the prize appears one character at a time; the prize is never in the TV's page until that moment). Only a correct answer pays. **Finish the game** adds the prize to the total and puts the winner's name and the money they won that day on the big screen (a tie shows every winner).

**Spin.** Each player swirls a finger around a circle on their phone; the swirl's speed becomes a power from 0 to 1000. The wheel travels 0.5 to 1.75 turns, and a power of exactly 400 is the sweet spot (one full turn, back to the same place). The wheel stops with the clicker between two pegs, so a 15-degree wedge has three possible stopping places (the Million slice has one). The landing is worked out on the server before the wheel moves, so the animation can never disagree with the result.

**Puzzles.** Open `/wheel-of-fortune/puzzles` (same `FLOOR_ADMIN_PASSCODE` and data folder as The Floor, so there is no new Railway setup). Add puzzles one at a time with a live board preview, or paste many in the import box:

```
# regular
Phrase | THE EARLY BIRD CATCHES THE WORM
# quick
Things in a Kitchen | WOODEN SPOON | CAST IRON PAN | OVEN MITT
# bonus
Place | NIAGARA FALLS
```

Regular lines are `category | puzzle`, quick sets are `theme | puzzle 1 | puzzle 2 | puzzle 3`. Use `/` inside a puzzle to force a line break. Puzzles are stored in `wheel/puzzles.json` in the data folder; a handful of starters are added on first run. A puzzle must fit the 12/14/14/12 board.

**Getting lots of puzzles.** `tools/scrape_wheel_compendium.py` (Python 3, nothing to install) reads the Buy a Vowel Boards Puzzle Compendium and writes a `wheel-import.txt` in the importer format. Regular rounds (including prize puzzles) become regular puzzles, each Triple Toss-Up becomes a quick set, and the Bonus Round puzzles become bonus puzzles. It skips puzzles that can't fit the board, duplicates, alcohol/coffee puzzles and word-play bonus categories. Run it on your own computer (it pauses between requests and caches pages), then paste the file into the import box:

```
python tools/scrape_wheel_compendium.py --seasons 30-44
```

`--help` lists the options (`--regular`, `--quick`, `--bonus` cap how many are written; `--list-categories` shows the bonus categories).

## Credits

Match Game is owned by Fremantle; this is a private party game. The Super Match blanks draw on the transcribed episode data from
[matchgame.info](https://matchgame.info) ([rebeccadrucker/match-game-data](https://github.com/rebeccadrucker/match-game-data)), licensed CC BY 4.0.
The rankings in `match-game.json` were then modernized and edited by hand.

## Run it on your computer

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project src/BuzzerGames.Web
```

Then open <http://localhost:5080>. To try the whole thing by yourself you need **five windows**:

1. Window 1 is the TV: click Create a new game on `/jeopardy`. Leave it on its `/board` address.
2. Windows 2 to 5 are the phones: open `/jeopardy/ABCD` (use the room code from the TV) and join as the emcee and
   as three players. Each browser remembers its own seat, so use one normal window plus private/incognito windows
   (or different browsers). Resize them small to see what a phone gets.

## Run the checks

```bash
dotnet run --project tests/BuzzerGames.Core.Checks   # the rules of the game, no browser needed
dotnet run --project tests/BuzzerGames.Web.Checks    # draws every screen and checks what it shows
```

Both print a pass/fail line per check and exit with a non-zero code if anything fails.

## Deploy to Railway

1. In Railway: **New Project → Deploy from GitHub repo**, and pick this repo. Railway finds the `Dockerfile` by itself.
2. Open the service's **Settings → Networking → Generate Domain** to get a public address.
3. Optional: set the health check path to `/healthz`.
4. Keep it at **one replica**. Games live in the server's memory, so a second copy of the server wouldn't know about
   the first copy's games.

Things to know:

- A redeploy or restart wipes any game in progress. Don't push changes during the party.
- Phones keep their seat in the browser, so locking the screen or refreshing doesn't lose it.
- The QR code is drawn in the browser from the page's own address, so it just works on whatever domain you end up with.

## Where things live

```
src/BuzzerGames.Core/          The game itself: plain C#, no web code
  Jeopardy/JeopardyGame.cs       every rule: lobby, buzzing, judging, Daily Doubles, Final Jeopardy
  Jeopardy/GameData.cs           the shape of a game's questions
  Jeopardy/IGameDataSource.cs    "where do questions come from?" (swap this to change them)
  Jeopardy/DummyGameDataSource.cs  placeholder questions for testing
  Jeopardy/Snapshots.cs          frozen pictures of the game that pages draw from
  Jeopardy/GameRoomManager.cs    all running games, found by room code
  PressYourLuck/                 the Press Your Luck engine, board dealing, questions, room manager
  Data/PressYourLuck/            board recipes (counts, values, prizes)
  Password/                      the Password Plus engine, puzzle dealing, room manager
  Data/Password/                 the puzzle bank (puzzles.json) and the bonus words (bonus-words.txt)
  Match/                         the Match Game engine, question dealing, room manager
  Floor/                         The Floor: engine (FloorGame), floor shape, topic folder store, room manager
  Data/Floor/                    the built-in text topics (acronyms, book titles, movie quotes)
  Data/Match/                    the starter names and Super Match blanks (match-game.json); questions are added on the questions page

src/BuzzerGames.Web/           The website
  Program.cs                     startup and wiring
  Games/GameCatalog.cs           the "pick a game" list
  Components/Pages/              Home, JeopardyHome, JeopardyRoom (the one page every screen goes through)
  Components/Jeopardy/           LobbyView, BoardView (TV), EmceeView, PlayerView, ScoreStrip
  Components/PressYourLuck/      the Press Your Luck screens (TV, emcee, player, lobby)
  Components/Password/           the Password Plus screens (TV, emcee, player, lobby)
  Components/Match/              the Match Game screens (TV desks and Super board, emcee, celebrity phone, lobby)
  wwwroot/app.css, js/bg.js      styling, and the small JavaScript bits (saved seat, QR code)
  wwwroot/js/pyl.js              the flashing Big Board and its sounds
  Wheel/                         Wheel of Fortune: engine, wheel layout and spin physics, board layout, puzzle store
  Data/Wheel/                    the starter puzzles (wheel-starter.json)
  Pyramid/                       $100,000 Pyramid: engine, topic store
  Data/Pyramid/                  the starter topics (pyramid-starter.json)
  Feud/                          Family Feud: engine, question bank
  Data/Feud/                     the ProtoQA starter questions (feud-starter.json)
  Components/Floor/              the Floor screens (TV, emcee, player, lobby, the floor map, topic picker)
  FloorServices.cs               Floor setup: the data folder, the topics passcode, the picture and upload addresses
  wwwroot/js/floor.js            the Floor clocks and the picture uploader

tests/                         Checks that play real games and verify the rules and the screens
Dockerfile                     How Railway builds and runs it
```

## What's next

- Swap the dummy questions for a real dataset (the engine only knows about `IGameDataSource`).
- Postgres, to remember which games have been played so none repeat.
- The next game show.

### The wheel's lettering

Wedge labels are stacked one character under another (like the show) and use the font named by `--wf-wheel-font` in `wwwroot/app.css`. It
asks for **Oldgate Lane Outline** first and falls back to the board font (Oswald) if the font file isn't there. To use it, put the file at
`src/BuzzerGames.Web/wwwroot/fonts/OldgateLaneOutline.ttf` (that exact name). Check the font's license before publishing the repo.

## How a Catch 21 game works

Catch 21 is a game show (`/catch-21`): an emcee phone, three player phones and the TV. The 2019 rules, with the family's changes.

- **Questions.** Multiple choice (A, B, C), shown on the TV. The emcee reads it and then opens the buzzers. Buzz, then pick; the answer is judged automatically. A wrong player is locked out of that question and the choice is crossed off, so after two misses the third player has the only answer left.
- **Cards.** A right answer lets you freeze, or turn over the next card and keep it or give it to an opponent who isn't frozen. After keeping one you may freeze. Over 21 busts; 21 wins at once. A freeze must beat every frozen hand. The last player still drawing turns cards until they beat the freeze or bust. Aces are 1 or 11.
- **Match.** Hands 1 and 2 have all three players. Two different winners meet in hand 3. If one player wins both, the other two play a high card playoff (aces high) to see who meets them.
- **Bonus.** Three hands. The winner has one power chip per hand won, plus one for making the final. Before each card, stop (once a hand is 21) or turn it over; then place it, or spend a chip to throw it away (no stopping until the next card is placed). One 21 pays $2,500, two $5,000, three $25,000; any bust loses it all.
- **Questions page.** `/catch-21/questions` (admin passcode): add, edit, delete, or paste `Question | Right | Wrong | Wrong` lines. The built-ins are in `Core/Data/Catch21/questions.txt`; your changes are saved in `catch21/bank.json` in the data folder. Questions don't repeat until reset.

## How a Yahtzee game works

Yahtzee is in **Board Games**. One to six players, each on their own phone; the TV (`/yahtzee/{code}/board`) is optional and just shows the dice and the score cards.

- **Rolling.** On your turn shake the phone (it rattles like dice in a cup), then stop, and the dice are thrown. You can also grab the dice (in the cup, or the loose ones on the tray) and slide up, or tap "Just roll". iPhones ask for permission once ("Turn on shake to roll"). The thresholds are at the top of `wwwroot/js/yahtzee.js` (`CONFIG`).
- **Fair dice.** The server rolls. The screens only animate 3D dice landing on the numbers the server chose.
- **Turn.** Up to three rolls: tap dice to hold them, roll the rest, then tap a box and confirm.
- **Rules.** Standard: 35 bonus for 63+ in the upper section, 50 for a Yahtzee, 100 for each extra Yahtzee, and the Joker rules.
- **Code.** `Core/Yahtzee/` (scoring, game), `Components/Yahtzee/` and `wwwroot/js/yahtzee.js` (dice, sounds, shake).

**Triple Yahtzee.** Chosen on the Yahtzee home page (or in the lobby): each player has three columns, white (×1), blue (×2) and red (×3), and each roll goes in any open box of any column. Every column is its own game for the 35 upper bonus, the Yahtzee box, Jokers and 100-point extra Yahtzees; the column total is then multiplied. 39 rounds.

## How a Green Team Wins game works

Green Team Wins is in **Board Games** (`/greenteam`). Three or more players (no upper limit that matters), each on their own phone; the TV (`/greenteam/{code}/board`) shows the question, who has answered, and then every answer at once.

- **Cards.** Fifteen per game: five multiple choice, five this-or-that, five fill-in-the-blank, shuffled. Everybody answers with what they think MOST players will answer. A fill-in must be one word (no spaces); capitals and punctuation are ignored when matching. The built-in cards are in `Core/GreenTeam/GreenTeamBank.cs`.
- **Question cards page.** `/greenteam/questions` (admin passcode, same as The Floor's; link on the start page): add a card one at a time (multiple choice = question plus exactly three answers, this or that = two things, fill-in = a word or two with `____`, like Match Game's Super Match) or paste a list (`mc | question | a | b | c`, `tt | this | that`, `fi | Super ____`), remove any card (each kind keeps at least five), and bring back removed built-ins. Your cards and removals live in `greenteam/bank.json` in the data folder (`GREENTEAM_DATA_DIR`, else `FLOOR_DATA_DIR`, so on Railway it sits on the Volume and survives deploys).
- **No repeats.** Every card that has been dealt is remembered (`greenteam/used.json`), in every game and room and across restarts, and stays out until you press **Reset** on the questions page. A kind that runs out of fresh cards borrows used ones, only as many as it needs. The page shows how many fresh cards each kind has left.
- **Teams.** Everyone starts Orange. In the majority and Orange: join Green, +1. In the majority and Green: stay Green, +2. Not in the majority: Orange, no points. A tie for most common is a Green Team win: Green players stay Green and score 2, Orange players stay Orange with nothing. A perfect game is 1 + 14 x 2 = 29.
- **Flow.** Each phone turns the colour of its team. When everyone has answered, every phone shows "Show answers" (if a phone has died, an answered player can show them without waiting); then "Next question".
