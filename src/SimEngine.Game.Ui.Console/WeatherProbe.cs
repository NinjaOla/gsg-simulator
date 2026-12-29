using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Ui.Console;

/// <summary>Runs the regional weather without a game and logs what it does. See .github/skills/verify-weather-cells.</summary>
internal static partial class WeatherProbe
{
    internal static void Run(ILogger logger, IConfiguration config, bool calibrate)
    {
        DateOnly? Date(string key) => config[key] is not { } text ? null :
            DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date : throw new InvalidDataException($"WeatherProbe__{key} requires yyyy-MM-dd.");
        if (!ulong.TryParse(config["Seed"] ?? "42", NumberStyles.None, CultureInfo.InvariantCulture, out var seed))
            throw new InvalidDataException("WeatherProbe__Seed requires an unsigned integer.");
        var start = Date("Start") ?? new DateOnly(2023, 12, 31);
        var from = Date("DailyFrom");
        var through = Date("DailyThrough");
        if (from.HasValue != through.HasValue || calibrate && from.HasValue)
            throw new InvalidDataException("Set DailyFrom and DailyThrough together for --weather-probe only.");
        if (from <= start || through < from || through == DateOnly.MaxValue ||
            from == null && start > new DateOnly(2023, 12, 31))
            throw new InvalidDataException("Start must precede the first report day; DailyThrough must be >= DailyFrom and before 9999-12-31.");
        var path = config["Profile"];
        var map = new EnvironmentMap(path != null ? EnvironmentProfile.Read(path) : WorldCatalog.Find("earth-old")!.ReadEnvironment()!);
        ProbeRun(logger, map.WorldId, seed, Iso(start), Iso(from ?? new DateOnly(calibrate ? 2025 : 2024, 1, 1)),
            Iso(through ?? new DateOnly(calibrate ? 2034 : 2024, 12, 31)));
        if (calibrate)
        {
            Measure(logger, map, seed, start);
            return;
        }
        var selection = config["Cells"] ?? (path == null ? "137038,137039,137040,137041,136041,134005" : string.Join(',', map.Stations.Take(16)));
        if (string.IsNullOrWhiteSpace(selection)) throw new InvalidDataException("Select report cells with WeatherProbe__Cells.");
        var ids = selection.Split(',', StringSplitOptions.TrimEntries).Select(text =>
            uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id :
                throw new InvalidDataException($"Invalid WeatherProbe__Cells ID: {text}.")).Distinct().ToArray();
        if (ids.Length is < 1 or > 16 || ids.Any(id => !map.WeatherCells.Contains(id)))
            throw new InvalidDataException("WeatherProbe__Cells requires 1-16 existing cell IDs.");

        var model = new EnvironmentModel(map, start, seed);
        model.AdvanceTo(from?.AddDays(-1) ?? new DateOnly(2023, 12, 31));
        if (through is { } last)
        {
            TraceDays(logger, model, ids, seed, last);
            return;
        }
        var annual = ids.ToDictionary(id => id, _ => new Month());
        var timer = Stopwatch.StartNew();
        for (var month = 1; month <= 12; month++)
        {
            var end = new DateOnly(2024, month, DateTime.DaysInMonth(2024, month));
            var totals = ids.ToDictionary(id => id, _ => new Month());
            model.AdvanceTo(end, onDay: current =>
            {
                foreach (var id in ids)
                {
                    totals[id].Observe(current.Weather(id));
                    annual[id].Observe(current.Weather(id));
                }
            });
            foreach (var (cell, sum) in totals)
            {
                var region = map.Region(cell);
                var normal = region.Months[month - 1];
                var closing = model.Weather(cell);
                Write(logger, cell, end.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    region.Surface.ToString(), sum.Rain / 10d, sum.Snow / 10d, sum.WetDays, sum.Evaporation / 10d,
                    sum.Soil / 10d, normal.PrecipitationMm10 / 10d, sum.Temperature / (10d * end.Day), normal.TemperatureC10 / 10d,
                    closing.TemperatureC10 / 10d, (closing.RainMm10 + closing.SnowfallMm10) / 10d);
            }
        }
        timer.Stop();
        foreach (var (id, year) in annual)
            Annual(logger, id, year.Temperature / 3660d, (year.Rain + year.Snow) / 10d, timer.Elapsed.TotalSeconds);
    }

    internal sealed class Month
    {
        public int Temperature { get; private set; }
        public int Rain { get; private set; }
        public int Snow { get; private set; }
        public int WetDays { get; private set; }
        public int Evaporation { get; private set; }
        public int Soil { get; private set; }

        internal void Observe(WeatherDay day)
        {
            Temperature += day.TemperatureC10;
            Rain += day.RainMm10;
            Snow += day.SnowfallMm10;
            if (day.Wet) WetDays++;
            Evaporation += day.EvaporationMm10;
            Soil = day.SoilMm10;
        }
    }

    [LoggerMessage(1, LogLevel.Information, "WeatherCell {CellId} {Month} {Surface} rain_mm={RainMm} snow_mm={SnowMm} wet_days={WetDays} evaporation_mm={EvaporationMm} end_soil_mm={SoilMm} normal_mm={NormalMm} air_c={AirC} normal_c={NormalC} end_air_c={EndAirC} end_precip_mm={EndPrecipMm}")]
    private static partial void Write(ILogger logger, uint cellId, string month, string surface,
        double rainMm, double snowMm, int wetDays, double evaporationMm, double soilMm, double normalMm, double airC, double normalC,
        double endAirC, double endPrecipMm);

    [LoggerMessage(4, LogLevel.Information, "WeatherYear {CellId} 2024 air_c={AirC} precipitation_mm={Mm} elapsed_s={Seconds}")]
    private static partial void Annual(ILogger logger, uint cellId, double airC, double mm, double seconds);
}
