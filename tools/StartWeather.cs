#:project ../src/SimEngine.Game/SimEngine.Game.csproj
#:property PublishAot=false

// Simulates some years with the values, terrain and lakes of a game, and saves the weather at the end
// as start.state. Put it in bodies/<body>/climate/simulated of the pack. Every game starts from it, whatever its date.
//
// dotnet run tools/StartWeather.cs -- earth-old --add ice-age --years 3 --out my-pack/bodies/earth/climate/simulated
//   --add ID    an add-on, can be repeated     --cold   start from still air, not from the weather the game has now
//   --years N   1 to 100, default 3            --gpu    calculate on a graphics card
//   --date D    yyyy-MM-dd, the day it is made for, default 2000-01-01, when games start
using System.Globalization;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;

string? game = null, output = null;
var addOns = new List<string>();
int years = 3;
var end = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
bool cold = false, gpu = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--add" when i + 1 < args.Length: addOns.Add(args[++i]); break;
        case "--out" when i + 1 < args.Length: output = args[++i]; break;
        case "--years" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out years) && years is >= 1 and <= 100: i++; break;
        case "--date" when i + 1 < args.Length && DateTime.TryParseExact(args[i + 1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out end): i++; break;
        case "--cold": cold = true; break;
        case "--gpu": gpu = true; break;
        case var id when game == null && !id.StartsWith('-'): game = id; break;
        default: return Fail($"Cannot use '{args[i]}'.");
    }
}
if (game == null || output == null) return Fail("Use: dotnet run tools/StartWeather.cs -- GAME --out FOLDER [--add ID] [--years N] [--date D] [--cold] [--gpu]");
if (WorldCatalog.Find(game, addOns) is not { } asset) return Fail($"There is no game '{game}' with these add-ons. {string.Join(" ", WorldCatalog.Problems)}");
if (asset.SimulatedWeather is not { } files) return Fail($"{asset.DisplayName} has no simulated weather.");

Directory.CreateDirectory(output);
var file = Path.Combine(output, "start.state");
var clock = System.Diagnostics.Stopwatch.StartNew();
StartingWeather.Make(files, file, end, years, cold ? null : files.Start, gpu, Console.WriteLine, at => Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
    $"Year {at.Year}, part {at.Part,2} of 12: air {at.AirC:F1} C, about {clock.Elapsed.TotalMinutes * (1 - at.Done) / at.Done:F0} minutes left")));
Console.WriteLine($"Saved {file}");
return 0;

static int Fail(string text)
{
    Console.Error.WriteLine(text);
    return 1;
}
