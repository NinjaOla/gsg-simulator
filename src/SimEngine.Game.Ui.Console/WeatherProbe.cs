using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Ui.Console;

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
        if (!bool.TryParse(config["GlobalHeat"] ?? "false", out var globalHeat) || globalHeat && !calibrate && !from.HasValue)
            throw new InvalidDataException("WeatherProbe__GlobalHeat requires true/false; enable with a daily window or four-hour calibration.");
        if (from.HasValue != through.HasValue || calibrate && from.HasValue)
            throw new InvalidDataException("Set DailyFrom and DailyThrough together for --weather-probe only.");
        if (from <= start || through < from || through == DateOnly.MaxValue ||
            from == null && start > new DateOnly(2023, 12, 31))
            throw new InvalidDataException("Start must precede the first report day; DailyThrough must be >= DailyFrom and before 9999-12-31.");
        var path = config["Profile"];
        var profile = EnvironmentProfile.Read(path ?? Path.Combine(AppContext.BaseDirectory, "Worlds", "packs", "earth",
            "worlds", "world_admin1", "environment", "world_admin1.json"));
        var flow = config["AirFlow"]?.Trim().ToLowerInvariant() ?? "control";
        if (flow is not ("control" or "directional" or "moving" or "faces" or "four-hour" or "saturation" or "moist-ascent"))
            throw new InvalidDataException("WeatherProbe__AirFlow requires control, directional, moving, faces, four-hour, saturation or moist-ascent.");
        var ice = config["SeaIce"]?.Trim().ToLowerInvariant();
        if (flow != "control" && ice != "partial")
            throw new InvalidDataException("The air flow experiment requires WeatherProbe__SeaIce=partial.");
        var map = ice switch
        {
            null or "false" => new EnvironmentMap(profile),
            "true" => EnvironmentMap.ForSeaIceExperiment(profile),
            "partial" when flow == "faces" => EnvironmentMap.ForFaceExperiment(profile),
            "partial" when flow == "four-hour" => EnvironmentMap.ForFourHourExperiment(profile),
            "partial" when flow == "saturation" => EnvironmentMap.ForSaturationExperiment(profile),
            "partial" when flow == "moist-ascent" => EnvironmentMap.ForMoistAscentExperiment(profile),
            "partial" when flow != "control" => EnvironmentMap.ForAirExperiment(profile, flow == "moving"),
            "partial" => EnvironmentMap.ForSeaIceExperiment(profile, partialCover: true),
            _ => throw new InvalidDataException("WeatherProbe__SeaIce requires false, true or partial."),
        };
        if (globalHeat && map.Planet == null)
            throw new InvalidDataException("Global heat reporting requires a planetary profile.");
        ProbeRun(logger, map.WorldId, seed, Iso(start), Iso(from ?? new DateOnly(calibrate ? 2025 : 2024, 1, 1)),
            Iso(through ?? new DateOnly(calibrate ? 2034 : 2024, 12, 31)), map.SeaIceExperiment, map.PartialIceCover, flow);
        if (calibrate)
        {
            if (globalHeat && (!map.FourHourTransport || !map.HasNormals))
                throw new InvalidDataException("Global heat calibration requires four-hour transport and reference normals.");
            Measure(logger, map, seed, start, globalHeat);
            if (map.Simulation.ClimateBaseline && map.Simulation.PhysicsFirst)
                Measure(logger, new EnvironmentMap(profile with { Simulation = profile.Simulation with { ClimateBaseline = false } }), seed, start);
            return;
        }
        var selection = config["Cells"] ?? (path == null ? "137038,137039,137040,137041,136041,134005" : string.Join(',', map.Stations.Take(16)));
        if (string.IsNullOrWhiteSpace(selection)) throw new InvalidDataException("Select report cells with WeatherProbe__Cells.");
        var ids = selection.Split(',', StringSplitOptions.TrimEntries).Select(text =>
            uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id :
                throw new InvalidDataException($"Invalid WeatherProbe__Cells ID: {text}.")).Distinct().ToArray();
        if (ids.Length is < 1 or > 16 || ids.Any(id => !map.WeatherCells.Contains(id)))
            throw new InvalidDataException("WeatherProbe__Cells requires 1-16 existing cell IDs.");

        var model = new EnvironmentModel(map, start, seed, detailedHeat: true);
        model.AdvanceTo(from?.AddDays(-1) ?? new DateOnly(2023, 12, 31));
        if (map.Simulation.PhysicsFirst) model.EnableMoistureTracking();
        if (through is { } last)
        {
            TraceDays(logger, model, map, ids, seed, last, globalHeat);
            return;
        }
        var annual = new Dictionary<(uint Cell, string Model), Month>();
        var timer = Stopwatch.StartNew();
        for (var month = 1; month <= 12; month++)
        {
            var end = new DateOnly(2024, month, DateTime.DaysInMonth(2024, month));
            var totals = new Dictionary<(uint Cell, string Model), Month>();
            model.AdvanceTo(end, onDay: current =>
            {
                foreach (var id in ids)
                {
                    if (map.Simulation.ClimateBaseline) Add(id, "baseline", current.Weather(id));
                    if (map.Simulation.PhysicsFirst)
                        Add(id, "physics", current.HasComparison ? current.ComparisonWeather(id) : current.Weather(id),
                            current.PhysicsBudget(id));
                    if (current.Heat(id) is { Budget: { } budget } heat)
                        totals[(id, "physics")].ObserveHeat(heat, budget);
                }
            });
            foreach (var ((cell, name), sum) in totals)
            {
                var region = map.Region(cell);
                var period = end.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
                var closing = name == "physics" && model.HasComparison ? model.ComparisonWeather(cell) : model.Weather(cell);
                if (model.Heat(cell) is { } heat)
                {
                    WriteHeat(logger, cell, period, sum.Surface / (10d * end.Day), heat.SurfaceC10 / 10d,
                        sum.Sun / end.Day, sum.Absorbed / end.Day, sum.Outgoing / end.Day, sum.External / end.Day,
                        sum.Transport / (86400 * end.Day), sum.Latent / (86400 * end.Day), sum.MaxResidual);
                    var water = sum.Water;
                    WriteWater(logger, cell, period, water.OpeningLandMm10 / 10d, water.LandPrecipitationMm10 / 10d,
                        water.LandEvaporationMm10 / 10d, water.RunoffMm10 / 10d, water.ClosingLandMm10 / 10d,
                        water.LandResidualMm10 / 10d, water.MarinePrecipitationMm10 / 10d, water.MarineEvaporationMm10 / 10d);
                }
                Write(logger, cell, name, period,
                    region.Surface.ToString(), sum.Rain / 10d, sum.Snow / 10d, sum.WetDays, sum.Evaporation / 10d,
                    sum.Soil / 10d, region.Months.IsEmpty ? null : region.Months[month - 1].PrecipitationMm10 / 10d,
                    sum.Temperature / (10d * end.Day), region.Months.IsEmpty ? null : region.Months[month - 1].TemperatureC10 / 10d,
                    closing.TemperatureC10 / 10d, (closing.RainMm10 + closing.SnowfallMm10) / 10d, map.HasNormals);
                if (sum.Opening is { } opening)
                {
                    var residual = opening + sum.Prevailing + sum.Onshore + sum.PressureMix + sum.Evaporation - sum.Rain - sum.Snow
                        - sum.Ventilation - sum.Overflow - sum.Closing;
                    var scale = 10d * end.Day;
                    WriteAir(logger, cell, period, sum.Pressure / scale, sum.East / scale, sum.North / scale,
                        sum.PressureMix / 10d);
                    WriteBudget(logger, cell, period, opening / 10d, sum.Prevailing / 10d, sum.Onshore / 10d,
                        sum.Ventilation / 10d, sum.Overflow / 10d, sum.Closing / 10d, residual / 10d, sum.Uplift / 10d);
                }
            }

            void Add(uint cell, string name, WeatherDay day, MoistureBudget? budget = null)
            {
                if (!totals.TryGetValue((cell, name), out var sum)) totals[(cell, name)] = sum = new Month();
                sum.Observe(day, budget);
                if (!annual.TryGetValue((cell, name), out var year)) annual[(cell, name)] = year = new Month();
                year.Observe(day);
            }
        }
        timer.Stop();
        foreach (var ((id, name), year) in annual)
            Annual(logger, id, name, year.Temperature / 3660d, (year.Rain + year.Snow) / 10d, timer.Elapsed.TotalSeconds);
    }

    internal sealed class Month
    {
        public int Surface { get; private set; }
        public double Sun { get; private set; }
        public double Absorbed { get; private set; }
        public double Outgoing { get; private set; }
        public double External { get; private set; }
        public double Transport { get; private set; }
        public double Latent { get; private set; }
        public double MaxResidual { get; private set; }
        public SurfaceWaterBudget Water { get; private set; }
        private bool _hasWater;

        internal void ObserveHeat(ThermalReading heat, HeatBudget budget)
        {
            var day = heat.Water;
            Water = new(_hasWater ? Water.OpeningLandMm10 : day.OpeningLandMm10,
                Water.LandPrecipitationMm10 + day.LandPrecipitationMm10, Water.LandEvaporationMm10 + day.LandEvaporationMm10,
                Water.RunoffMm10 + day.RunoffMm10, day.ClosingLandMm10, Water.MarinePrecipitationMm10 + day.MarinePrecipitationMm10,
                Water.MarineEvaporationMm10 + day.MarineEvaporationMm10);
            _hasWater = true;
            Surface += heat.SurfaceC10;
            Sun += budget.IncidentWm2;
            Absorbed += budget.AbsorbedWm2;
            Outgoing += budget.OutgoingWm2;
            External += budget.SurfaceSourceWm2 + budget.AirSourceWm2;
            Transport += budget.TransportJm2;
            Latent += budget.LatentJm2;
            MaxResidual = Math.Max(MaxResidual, Math.Abs(budget.ResidualJm2));
        }

        public int Temperature { get; private set; }
        public int Rain { get; private set; }
        public int Snow { get; private set; }
        public int WetDays { get; private set; }
        public int Evaporation { get; private set; }
        public int Soil { get; private set; }

        public int? Opening { get; private set; }
        public int Prevailing { get; private set; }
        public int Onshore { get; private set; }
        public int Ventilation { get; private set; }
        public int Overflow { get; private set; }
        public int Closing { get; private set; }
        public int Uplift { get; private set; }
        public int PressureMix { get; private set; }
        public int Pressure { get; private set; }
        public int East { get; private set; }
        public int North { get; private set; }

        internal void Observe(WeatherDay day, MoistureBudget? budget = null)
        {
            Temperature += day.TemperatureC10;
            Rain += day.RainMm10;
            Snow += day.SnowfallMm10;
            if (day.Wet) WetDays++;
            Evaporation += day.EvaporationMm10;
            Soil = day.SoilMm10;
            if (budget is not { } b) return;
            Opening ??= b.OpeningMm10;
            Prevailing += b.PrevailingMm10;
            Onshore += b.OnshoreMm10;
            Ventilation += b.VentilationMm10;
            Overflow += b.OverflowMm10;
            Closing = b.ClosingMm10;
            Uplift += b.UpliftMm10;
            PressureMix += b.PressureMixMm10;
            Pressure += b.PressureHpa10;
            East += b.EastMs10;
            North += b.NorthMs10;
        }
    }

    [LoggerMessage(1, LogLevel.Information, "WeatherCell {CellId} {Model} {Month} {Surface} rain_mm={RainMm} snow_mm={SnowMm} wet_days={WetDays} evaporation_mm={EvaporationMm} end_soil_mm={SoilMm} normal_mm={NormalMm} air_c={AirC} normal_c={NormalC} end_air_c={EndAirC} end_precip_mm={EndPrecipMm} reference={HasReference}")]
    private static partial void Write(ILogger logger, uint cellId, string model, string month, string surface,
        double rainMm, double snowMm, int wetDays, double evaporationMm, double soilMm, double? normalMm, double airC, double? normalC,
        double endAirC, double endPrecipMm, bool hasReference);

    [LoggerMessage(4, LogLevel.Information, "WeatherYear {CellId} {Model} 2024 air_c={AirC} precipitation_mm={Mm} elapsed_s={Seconds}")]
    private static partial void Annual(ILogger logger, uint cellId, string model, double airC, double mm, double seconds);

    [LoggerMessage(8, LogLevel.Information, "PhysicsHeat {CellId} {Month} surface_c={SurfaceC} end_surface_c={EndSurfaceC} sun_wm2={Sun} absorbed_wm2={Absorbed} outgoing_wm2={Outgoing} external_wm2={External} transport_wm2={Transport} latent_wm2={Latent} max_residual_jm2={MaxResidual}")]
    private static partial void WriteHeat(ILogger logger, uint cellId, string month, double surfaceC, double endSurfaceC,
        double sun, double absorbed, double outgoing, double external, double transport, double latent, double maxResidual);

    [LoggerMessage(9, LogLevel.Information, "PhysicsWater {CellId} {Month} land_open_mm={LandOpen} land_precip_mm={LandPrecip} land_evap_mm={LandEvap} runoff_mm={Runoff} land_close_mm={LandClose} land_residual_mm={LandResidual} marine_precip_mm={MarinePrecip} marine_evap_mm={MarineEvap}")]
    private static partial void WriteWater(ILogger logger, uint cellId, string month, double landOpen, double landPrecip,
        double landEvap, double runoff, double landClose, double landResidual, double marinePrecip, double marineEvap);

    [LoggerMessage(2, LogLevel.Information, "PhysicsMoisture {CellId} {Month} opening_mm={OpeningMm} prevailing_mm={PrevailingMm} onshore_mm={OnshoreMm} ventilation_mm={VentilationMm} overflow_mm={OverflowMm} closing_mm={ClosingMm} residual_mm={ResidualMm} uplift_mm={UpliftMm}")]
    private static partial void WriteBudget(ILogger logger, uint cellId, string month, double openingMm,
        double prevailingMm, double onshoreMm, double ventilationMm, double overflowMm, double closingMm, double residualMm,
        double upliftMm);

    [LoggerMessage(3, LogLevel.Information, "PhysicsAir {CellId} {Month} pressure_hpa={PressureHpa} east_ms={EastMs} north_ms={NorthMs} mixing_mm={PressureMixMm}")]
    private static partial void WriteAir(ILogger logger, uint cellId, string month, double pressureHpa, double eastMs,
        double northMs, double pressureMixMm);
}
