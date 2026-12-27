#:project ../src/SimEngine.Game/SimEngine.Game.csproj
#:property PublishAot=false

// Simulates some years with the values, terrain and lakes of a game, and saves the weather of the last year
// as starting weather: 01, 04, 07 and 10.state. Put them in bodies/<body>/climate/start of the pack.
//
// dotnet run tools/StartWeather.cs -- earth --add ice-age --years 3 --out my-pack/bodies/earth/climate/start
//   --add ID    an add-on, can be repeated     --cold   start from still air, not from the weather the game has now
//   --years N   1 to 100, default 3            --gpu    calculate on a graphics card
using System.Globalization;
using SimEngine.Game.Worlds;
using WeatherSim;
using WeatherSim.Grid;
using WeatherSim.Layers;

string? game = null, output = null;
var addOns = new List<string>();
int years = 3;
bool cold = false, gpu = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--add" when i + 1 < args.Length: addOns.Add(args[++i]); break;
        case "--out" when i + 1 < args.Length: output = args[++i]; break;
        case "--years" when i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out years) && years is >= 1 and <= 100: i++; break;
        case "--cold": cold = true; break;
        case "--gpu": gpu = true; break;
        case var id when game == null && !id.StartsWith('-'): game = id; break;
        default: return Fail($"Cannot use '{args[i]}'.");
    }
}
if (game == null || output == null) return Fail("Use: dotnet run tools/StartWeather.cs -- GAME --out FOLDER [--add ID] [--years N] [--cold] [--gpu]");
if (WorldCatalog.Find(game, addOns) is not { } asset) return Fail($"There is no game '{game}' with these add-ons. {string.Join(" ", WorldCatalog.Problems)}");
if (asset.SimulatedWeather is not { } files) return Fail($"{asset.DisplayName} has no simulated weather.");

var january = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
var sim = new Simulation(files.Settings.Options(files.Planet, 1, january) with { UseGpu = gpu });
if (!cold && files.Starts.TryGetValue(1, out var start))
{
    try
    {
        sim.World.Load(start);
        Console.WriteLine($"Starting from {start}");
    }
    catch (InvalidDataException)
    {
        Console.WriteLine("The terrain or lakes changed, so this starts from still air. Use 5 years or more.");
        sim = new Simulation(files.Settings.Options(files.Planet, 1, january) with { UseGpu = gpu });
    }
}
else Console.WriteLine("Starting from still air. Use 5 years or more.");
sim.World.SetDate(january);
if (gpu) { sim.ChooseDevice(); Console.WriteLine(sim.GpuNote); }

Directory.CreateDirectory(output);
var clock = System.Diagnostics.Stopwatch.StartNew();
for (var month = 1; month <= years * 12; month++)
{
    // Real currents take decades to form, so they get extra passes until the last year.
    OceanLayer.SpinUpFactor = month <= (years - 1) * 12 ? 8 : 1;
    var next = january.AddMonths(month);
    sim.Run((int)(next - sim.World.Clock.Now).TotalHours);
    var world = sim.World;
    var share = month / (years * 12.0);
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Year {(month - 1) / 12 + 1}, month {(month - 1) % 12 + 1,2}: air {SphereGrid.GlobalMean(c => world.AirT[c]) - 273.15f:F1} C, about {clock.Elapsed.TotalMinutes * (1 - share) / share:F0} minutes left"));
    if (month <= (years - 1) * 12 || next.Month % 3 != 1) continue;
    var file = Path.Combine(output, $"{next.Month:D2}.state");
    world.Save(file);
    Console.WriteLine($"Saved {file}");
}
return 0;

static int Fail(string text)
{
    Console.Error.WriteLine(text);
    return 1;
}
