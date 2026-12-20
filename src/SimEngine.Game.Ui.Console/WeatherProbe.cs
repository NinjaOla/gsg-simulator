using Microsoft.Extensions.Logging;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Ui.Console;

internal static partial class WeatherProbe
{
    internal static void Run(ILogger logger, string selection)
    {
        var map = EnvironmentProfile.Load(Path.Combine(AppContext.BaseDirectory, "Worlds", "packs", "earth",
            "worlds", "world_admin1", "environment", "world_admin1.json"));
        var ids = selection.Split(',', StringSplitOptions.TrimEntries).Select(uint.Parse).Distinct().ToArray();
        if (ids.Length is < 1 or > 16 || ids.Any(id => !map.WeatherCells.Contains(id)))
            throw new InvalidDataException("WeatherProbe__Cells requires 1-16 existing Earth cell IDs.");

        var model = new EnvironmentModel(map, new DateOnly(2023, 12, 31), 42);
        if (map.Simulation.PhysicsFirst) model.EnableMoistureTracking();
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
                }
            });
            foreach (var ((cell, name), sum) in totals)
            {
                var region = map.Region(cell);
                var period = end.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
                Write(logger, cell, name, period,
                    region.Surface.ToString(), sum.Rain / 10d, sum.Snow / 10d, sum.WetDays, sum.Evaporation / 10d,
                    sum.Soil / 10d, region.Months[month - 1].PrecipitationMm10 / 10d);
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
            }
        }
    }

    internal sealed class Month
    {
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

    [LoggerMessage(1, LogLevel.Information, "WeatherCell {CellId} {Model} {Month} {Surface} rain_mm={RainMm} snow_mm={SnowMm} wet_days={WetDays} evaporation_mm={EvaporationMm} end_soil_mm={SoilMm} normal_mm={NormalMm}")]
    private static partial void Write(ILogger logger, uint cellId, string model, string month, string surface,
        double rainMm, double snowMm, int wetDays, double evaporationMm, double soilMm, double normalMm);

    [LoggerMessage(2, LogLevel.Information, "PhysicsMoisture {CellId} {Month} opening_mm={OpeningMm} prevailing_mm={PrevailingMm} onshore_mm={OnshoreMm} ventilation_mm={VentilationMm} overflow_mm={OverflowMm} closing_mm={ClosingMm} residual_mm={ResidualMm} uplift_mm={UpliftMm}")]
    private static partial void WriteBudget(ILogger logger, uint cellId, string month, double openingMm,
        double prevailingMm, double onshoreMm, double ventilationMm, double overflowMm, double closingMm, double residualMm,
        double upliftMm);

    [LoggerMessage(3, LogLevel.Information, "PhysicsAir {CellId} {Month} pressure_hpa={PressureHpa} east_ms={EastMs} north_ms={NorthMs} mixing_mm={PressureMixMm}")]
    private static partial void WriteAir(ILogger logger, uint cellId, string month, double pressureHpa, double eastMs,
        double northMs, double pressureMixMm);
}
