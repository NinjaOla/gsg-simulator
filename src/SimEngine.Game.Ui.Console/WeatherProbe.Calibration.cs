using System.Diagnostics;
using Microsoft.Extensions.Logging;
using SimEngine.Contracts;
using SimEngine.Contracts.Wire;
using SimEngine.Game.Weather;
using SimEngine.Server;

namespace SimEngine.Game.Ui.Console;

internal static partial class WeatherProbe
{
    private static void Measure(ILogger logger, EnvironmentMap map, ulong seed, DateOnly start, bool diagnose = false)
    {
        var model = new EnvironmentModel(map, start, seed, detailedHeat: diagnose);
        model.AdvanceTo(new(2024, 12, 31));
        var diagnostics = diagnose ? new ClimateDiagnostics(map, model) : null;
        var cells = map.WeatherCells;
        if (cells.IsEmpty) throw new InvalidDataException("Calibration requires a global grid.");
        var heat = new double[cells.Length * 12];
        var precipitation = new double[heat.Length];
        var samples = new List<double>(3660);
        long bytes = 0;
        var dryJuly = 0;
        long extremeDays = 0;
        double maxSquared = -1;
        uint peakCell = 0;
        DateOnly peakDate = default;
        AirReading peak = default;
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
                if (model.HasComparison || !map.HasNormals && map.Planet == null) continue;
                for (var i = 0; i < cells.Length; i++)
                {
                    if (map.Planet != null)
                    {
                        var thermal = model.Heat(cells[i])!.Value;
                        diagnostics?.Observe(i, month, thermal);
                        var air = thermal.Air;
                        double squared = (double)air.EastMs10 * air.EastMs10 + (double)air.NorthMs10 * air.NorthMs10;
                        if (squared >= 500 * 500) extremeDays++;
                        if (squared > maxSquared) (maxSquared, peak, peakCell, peakDate) = (squared, air, cells[i], date);
                    }
                    if (!map.HasNormals) continue;
                    var reading = model.Weather(cells[i]);
                    var index = i * 12 + month - 1;
                    heat[index] += reading.TemperatureC10 / (days * 100d);
                    precipitation[index] += (reading.RainMm10 + reading.SnowfallMm10) / 100d;
                    if (cells[i] == 137038 && reading.Wet) dry = false;
                }
            }
            if (month == 7 && dry) dryJuly++;
        }
        if (diagnostics == null) ReportCost(logger, map, model, start, seed, samples, bytes);
        else diagnostics.Report(logger, samples.Count);
        if (maxSquared >= 0)
            Wind(logger, peakCell, peakDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                Math.Sqrt(maxSquared) / 10, peak.EastMs10 / 10d, peak.NorthMs10 / 10d, extremeDays, (long)cells.Length * samples.Count);
        if (!map.HasNormals || model.HasComparison) return;
        ReportErrors(logger, map, heat, precipitation, diagnostics);
        if (map.WorldId is "world_admin1" or "earth-planetary" && cells.Contains(137038) && cells.IndexOf(131045) is >= 0 and var himalaya)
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
        var mode = map.MoistAscent ? "moist-ascent" : map.TransportSaturation ? "saturation" : map.FourHourTransport ? "four-hour" : map.SphericalFaces ? "spherical-faces" :
            map.MovingPressure ? "moving-pressure" : map.DirectionalHeat ? "directional-heat" :
            map.PartialIceCover ? "partial-ice" : map.SeaIceExperiment ? "sea-ice" :
            model.HasComparison ? "dual" : map.Simulation.PhysicsFirst ? "physics" : "baseline";
        Cost(logger, map.WorldId, mode,
            samples[samples.Count / 2], samples[(int)Math.Ceiling(samples.Count * .95) - 1],
            1000 / samples.Average(), bytes / samples.Count, stream.Length,
            Length(WeatherProjection.Project(model)) - Length(null), process.PeakWorkingSet64, seed);
    }

    private static void ReportErrors(ILogger logger, EnvironmentMap map, double[] heat, double[] precipitation, ClimateDiagnostics? diagnostics)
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
            if (RainCell(map, cells[i]))
                RainControl(logger, cells[i], precipitation[12 * i], precipitation[12 * i + 6],
                    normals[0].PrecipitationMm10 / 10d, normals[6].PrecipitationMm10 / 10d);

            if (diagnostics != null)
                for (int m = 0; m < 12; m++)
                {
                    string season = Seasons[m];
                    Add($"latitude-{band}-{season}", m, m + 1);
                    if (band == 2)
                    {
                        string cap = cell.LatitudeE6 > 0 ? "north" : "south";
                        Add($"{cap}-{season}", m, m + 1);
                        Add($"{cap}-{season}-{diagnostics.Surface(i, m)}", m, m + 1);
                    }
                }

            void Add(string group, int first = 0, int end = 12)
            {
                var sum = groups.GetValueOrDefault(group);
                for (var m = first; m < end; m++)
                    sum.Add(cell.AreaM2, heat[12 * i + m] - normals[m].TemperatureC10 / 10d,
                        precipitation[12 * i + m], normals[m].PrecipitationMm10 / 10d);
                groups[group] = sum;
            }
        }
        foreach (var (group, sum) in groups) sum.Report(logger, group);
    }

    [LoggerMessage(5, LogLevel.Information, "Settlement {World} {Mode} median_ms={Median} p95_ms={P95} days_s={Rate} bytes_day={Allocated} initial_save_bytes={Save} weather_bytes={Wire} peak_bytes={Peak} seed={Seed}")]
    private static partial void Cost(ILogger logger, string world, string mode, double median, double p95, double rate,
        long allocated, long save, int wire, long peak, ulong seed);

    [LoggerMessage(6, LogLevel.Information, "ClimateMAE {Group} air_c={Heat} precipitation_mm={Water}")]
    private static partial void Error(ILogger logger, string group, double heat, double water);

    [LoggerMessage(7, LogLevel.Information, "EarthControls 131045_january_c={January} 137038_dry_julys={Dry}")]
    private static partial void Controls(ILogger logger, double january, int dry);

    [LoggerMessage(20, LogLevel.Information, "ClimateRain {Cell} jan_mm={January} jul_mm={July} normal_jan_mm={NormalJanuary} normal_jul_mm={NormalJuly}")]
    private static partial void RainControl(ILogger logger, uint cell, double january, double july, double normalJanuary, double normalJuly);

    [LoggerMessage(10, LogLevel.Information, "ClimateWind cell={Cell} date={Date} peak_m_s={Peak} east_m_s={East} north_m_s={North} days_at_least_50_m_s={Extreme} cell_days={Total}")]
    private static partial void Wind(ILogger logger, uint cell, string date, double peak, double east, double north, long extreme, long total);
}
