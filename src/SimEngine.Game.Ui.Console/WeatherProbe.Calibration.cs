using System.Diagnostics;
using Microsoft.Extensions.Logging;
using SimEngine.Contracts;
using SimEngine.Contracts.Wire;
using SimEngine.Game.Weather;
using SimEngine.Server;

namespace SimEngine.Game.Ui.Console;

internal static partial class WeatherProbe
{
    private static void Measure(ILogger logger, EnvironmentMap map, ulong seed, DateOnly start)
    {
        var model = new EnvironmentModel(map, start, seed);
        model.AdvanceTo(new(2024, 12, 31));
        var cells = map.WeatherCells;
        if (cells.IsEmpty) throw new InvalidDataException("Calibration requires a global grid.");
        var heat = new double[cells.Length * 12];
        var precipitation = new double[heat.Length];
        var samples = new List<double>(3660);
        long bytes = 0;
        var dryJuly = 0;
        for (var year = 2025; year <= 2034; year++)
        for (var month = 1; month <= 12; month++)
        {
            var days = DateTime.DaysInMonth(year, month);
            var dry = true;
            for (var day = 1; day <= days; day++)
            {
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var timestamp = Stopwatch.GetTimestamp();
                var date = new DateOnly(year, month, day);
                model.AdvanceTo(date);
                samples.Add(Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds);
                bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
                for (var i = 0; i < cells.Length; i++)
                {
                    var reading = model.Weather(cells[i]);
                    var index = i * 12 + month - 1;
                    heat[index] += reading.TemperatureC10 / (days * 100d);
                    precipitation[index] += (reading.RainMm10 + reading.SnowfallMm10) / 100d;
                    if (cells[i] == 137038 && reading.Wet) dry = false;
                }
            }
            if (month == 7 && dry) dryJuly++;
        }
        ReportCost(logger, map, model, start, seed, samples, bytes);
        ReportErrors(logger, map, heat, precipitation);
        if (map.WorldId == "earth-old" && cells.Contains(137038) && cells.IndexOf(131045) is >= 0 and var himalaya)
            Controls(logger, heat[himalaya * 12], dryJuly);
    }

    private static void ReportCost(ILogger logger, EnvironmentMap map, EnvironmentModel model, DateOnly start, ulong seed,
        List<double> samples, long bytes)
    {
        samples.Sort();
        var engine = new SimulationEngine(new SimulationEngineOptions
        {
            StartDate = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            Seed = seed, StateSectionCodecs = [new EnvironmentCodec(map)],
        }, [new EnvironmentSystem(map)]);
        using var stream = new MemoryStream();
        engine.Save(stream);
        static int Length(WeatherSummary? weather) => WireCodec.Encode(
            new ServerMessages.StreamUpdatePush(new SessionStreamUpdate { Weather = weather })).Length;
        using var process = Process.GetCurrentProcess();
        Cost(logger, map.WorldId,
            samples[samples.Count / 2], samples[(int)Math.Ceiling(samples.Count * .95) - 1],
            1000 / samples.Average(), bytes / samples.Count, stream.Length,
            Length(WeatherProjection.Project(model)) - Length(null), process.PeakWorkingSet64, seed);
    }

    private static void ReportErrors(ILogger logger, EnvironmentMap map, double[] heat, double[] precipitation)
    {
        var cells = map.WeatherCells;
        var groups = new Dictionary<string, ClimateErrors>();
        for (var i = 0; i < cells.Length; i++)
        {
            var cell = map.Cell(cells[i]);
            var normals = map.Region(cell.CellId).Months;
            var band = Math.Min(2, Math.Abs(cell.LatitudeE6) / 30_000_000);
            Add("global");
            Add(cell.Surface == ThermalSurface.Ocean ? "ocean" : "land");
            Add($"latitude-{band}");
            if (band >= 2) Add(cell.LatitudeE6 > 0 ? "north-cap" : "south-cap");
            void Add(string group)
            {
                var sum = groups.GetValueOrDefault(group);
                for (var m = 0; m < 12; m++)
                    sum.Add(cell.AreaM2, heat[12 * i + m] - normals[m].TemperatureC10 / 10d,
                        precipitation[12 * i + m], normals[m].PrecipitationMm10 / 10d);
                groups[group] = sum;
            }
        }
        foreach (var (group, sum) in groups) sum.Report(logger, group);
    }

    [LoggerMessage(5, LogLevel.Information, "Settlement {World} median_ms={Median} p95_ms={P95} days_s={Rate} bytes_day={Allocated} initial_save_bytes={Save} weather_bytes={Wire} peak_bytes={Peak} seed={Seed}")]
    private static partial void Cost(ILogger logger, string world, double median, double p95, double rate,
        long allocated, long save, int wire, long peak, ulong seed);

    [LoggerMessage(6, LogLevel.Information, "ClimateMAE {Group} air_c={Heat} precipitation_mm={Water}")]
    private static partial void Error(ILogger logger, string group, double heat, double water);

    [LoggerMessage(7, LogLevel.Information, "EarthControls 131045_january_c={January} 137038_dry_julys={Dry}")]
    private static partial void Controls(ILogger logger, double january, int dry);
}
