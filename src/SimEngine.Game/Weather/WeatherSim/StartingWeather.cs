using WeatherSim;
using WeatherSim.Grid;
using WeatherSim.Layers;

namespace SimEngine.Game.Weather;

/// <summary>Makes <c>start.state</c>, the weather that games on a planet begin with.</summary>
public static class StartingWeather
{
    /// <param name="Done">0 to 1.</param>
    /// <param name="AirC">Average near the ground, over the whole planet.</param>
    public readonly record struct Progress(int Year, int Part, double Done, float AirC);

    /// <summary>Simulates some years with the planet's values and terrain, and saves the last moment.</summary>
    /// <param name="end">The date of the saved weather.</param>
    /// <param name="years">Years of the planet. From still air it takes 5 or more; 0 saves still air.</param>
    /// <param name="from">An older starting weather to go on from, or null for still air. It is not used if it does not fit the terrain.</param>
    /// <param name="log">Told where it starts from, and which graphics card is used.</param>
    public static void Make(SimulatedWeatherFiles files, string file, DateTime end, int years, string? from = null, bool gpu = false,
        Action<string>? log = null, Action<Progress>? progress = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentOutOfRangeException.ThrowIfNegative(years);
        int yearDays = files.YearDays, parts = years * YearPart.Count;
        DateTime Until(int part) => yearDays == YearPart.Earth ? end.AddMonths(part - parts) : end.AddDays((long)(part - parts) * yearDays / YearPart.Count);
        var begin = Until(0);
        var options = files.Options(1, begin) with { UseGpu = gpu };
        var sim = new Simulation(options);
        try
        {
            if (from == null) log?.Invoke("Starting from still air. Use 5 years or more.");
            else
            {
                try
                {
                    sim.World.Load(from);
                    log?.Invoke($"Starting from {from}");
                }
                catch (InvalidDataException)
                {
                    log?.Invoke("The terrain or lakes changed, so this starts from still air. Use 5 years or more.");
                    sim = new Simulation(options);
                }
            }
            sim.World.SetDate(begin);
            if (gpu)
            {
                sim.ChooseDevice();
                log?.Invoke(sim.GpuNote);
            }
            for (var month = 1; month <= parts; month++)
            {
                // Real currents take decades to form, so they get extra passes until the last year.
                OceanLayer.SpinUpFactor = month <= (years - 1) * YearPart.Count ? 8 : 1;
                var next = Until(month);
                while (sim.World.Clock.Now < next)
                {
                    token.ThrowIfCancellationRequested();
                    sim.Run(Math.Min(48, (int)(next - sim.World.Clock.Now).TotalHours));
                }
                progress?.Invoke(new((month - 1) / YearPart.Count + 1, (month - 1) % YearPart.Count + 1, month / (double)parts,
                    SphereGrid.GlobalMean(c => sim.World.AirT[c]) - Physics.Freezing));
            }
            sim.World.Save(file);
        }
        finally
        {
            // For the whole program, so a cancelled run must not leave it on.
            OceanLayer.SpinUpFactor = 1;
            sim.Dispose();
        }
    }

    /// <summary>Whether a game can begin with this file on the planet's terrain.</summary>
    public static bool Fits(SimulatedWeatherFiles files, string file)
    {
        ArgumentNullException.ThrowIfNull(files);
        try
        {
            new Simulation(files.Options(1, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc))).World.Load(file);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
        {
            return false;
        }
    }
}
