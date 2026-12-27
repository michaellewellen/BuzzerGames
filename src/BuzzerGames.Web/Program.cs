using BuzzerGames.Web;
using BuzzerGames.Core.Jeopardy;
using BuzzerGames.Core.CardSharks;
using BuzzerGames.Core.Floor;
using BuzzerGames.Core.Match;
using BuzzerGames.Core.Password;
using BuzzerGames.Core.PressYourLuck;
using BuzzerGames.Web.Components;

var builder = WebApplication.CreateBuilder(args);

// Railway tells the app which port to listen on through the PORT environment variable.
// (On your own computer there is no PORT, so launchSettings.json decides instead.)
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options =>
    {
        // Shows the real error text in the browser's console (F12) instead of the generic "unhandled exception" line.
        // Fine for a private party game; the details are only ever internal error messages.
        options.DetailedErrors = true;
    })
    .AddHubOptions(options =>
    {
        // The default is 32 KB, and a big paste (hundreds of puzzles in the Wheel import box) is more than that. Over the limit the
        // browser's connection is cut and the page silently stops responding. 8 MB is plenty for any paste.
        options.MaximumReceiveMessageSize = 8 * 1024 * 1024;
    });

// Where Jeopardy questions come from. To use a real dataset later, write a class that
// implements IGameDataSource and swap it in on this one line.
builder.Services.AddSingleton<IGameDataSource, JsonGameDataSource>();

// One shared set of running games. Every phone and the big screen talk to this same object.
builder.Services.AddSingleton<GameRoomManager>();

// Press Your Luck draws its questions from the same bank. Its own set of running games lives beside Jeopardy's.
// Its bank lives in the data folder (pyl/bank.json) so questions written on /press-your-luck/questions survive a restart.
builder.Services.AddPressYourLuck();

// Password Plus has its own puzzle bank and its own set of running games.
builder.Services.AddPasswordPlus();

// Match Game has its own question bank and its own set of running games.
builder.Services.AddMatchGame();

// Card Sharks has its own survey bank and its own set of running games.
builder.Services.AddCardSharks();

// The Floor keeps its topics and pictures in a folder (the Railway Volume), so it needs more setup than the others.
builder.Services.AddFloor();

// Wheel of Fortune keeps its puzzles in the same data folder as The Floor (a wheel/ sub-folder) and uses the same admin passcode.
builder.Services.AddWheel();
builder.Services.AddPyramid();

// Family Feud keeps its survey questions in the same data folder (a feud/ sub-folder) and uses the same admin passcode.
builder.Services.AddFeud();

// America Says keeps its puzzles in the same data folder (an americasays/ sub-folder) and uses the same admin passcode.
builder.Services.AddAmericaSays();

// The 1% Club keeps its questions and their pictures in the same data folder, and takes any number of players.
builder.Services.AddOnePercent();

// Pictionary keeps its word bank in the same data folder (a pictionary/ sub-folder).
builder.Services.AddPictionary();

// Taboo keeps its cards in the same data folder (a taboo/ sub-folder).
builder.Services.AddTaboo();

// Telestrations keeps its words in the same data folder (a telestrations/ sub-folder).
builder.Services.AddTelestrations();

// Nertz keeps nothing on disk: just the running games.
builder.Services.AddNertz();

// Wizard keeps nothing on disk either: just the running games.
builder.Services.AddWizard();

builder.Services.AddYahtzee().AddQwixx().AddHearts();

builder.Services.AddGreenTeam();

// Zinger keeps its setups in the same data folder (a zinger/ sub-folder).
builder.Services.AddZinger();

// Catch 21 keeps its question changes in the same data folder (a catch21/ sub-folder).
builder.Services.AddCatch21();

var app = builder.Build();

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// No UseHttpsRedirection here on purpose: Railway ends the HTTPS connection at its edge
// and forwards plain HTTP to us, so redirecting would send phones into a loop.

app.UseAntiforgery();

app.MapStaticAssets();

// Railway (or you, in a browser) can hit this to check the app is alive.
app.MapGet("/healthz", () => Results.Ok("ok"));

app.MapFloor();
app.MapOnePercent();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
