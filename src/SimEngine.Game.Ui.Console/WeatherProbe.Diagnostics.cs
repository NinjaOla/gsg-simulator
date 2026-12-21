using Microsoft.Extensions.Logging;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Ui.Console;

internal static partial class WeatherProbe
{
    private static readonly string[] Seasons = ["DJF", "DJF", "MAM", "MAM", "MAM", "JJA", "JJA", "JJA", "SON", "SON", "SON", "DJF"];

    private static bool RainCell(EnvironmentMap map, uint id) => map.WorldId == "earth-planetary" &&
        id is 137038 or 137039 or 137040 or 137041 or 136041 or 134005 or 132045 or 131045;

    internal struct ClimateErrors
    {
        private double _area, _bias, _heat, _water, _heat2, _water2, _x, _y, _xx, _xy, _yy;

        internal void Add(double area, double delta, double rain, double normal)
        {
            _area += area;
            _bias += area * delta;
            _heat += area * Math.Abs(delta);
            _heat2 += area * delta * delta;
            _water += area * Math.Abs(rain - normal);
            _water2 += area * (rain - normal) * (rain - normal);
            _x += area * rain;
            _y += area * normal;
            _xx += area * rain * rain;
            _xy += area * rain * normal;
            _yy += area * normal * normal;
        }

        internal readonly void Report(ILogger logger, string group)
        {
            Error(logger, group, _heat / _area, _water / _area);
            double x = _xx - _x * _x / _area, y = _yy - _y * _y / _area;
            Skill(logger, group, _bias / _area, Math.Sqrt(_heat2 / _area), Math.Sqrt(_water2 / _area),
                x > 0 && y > 0 ? (_xy - _x * _y / _area) / Math.Sqrt(x * y) : null);
        }
    }

    private sealed class ClimateDiagnostics
    {
        private readonly EnvironmentModel _model;
        private readonly ClimateCell[] _cells;
        private readonly Dictionary<int, Totals> _zones = [];
        private readonly Dictionary<uint, ReadOnlyMemory<MoistureInterval>> _traces = [];
        private readonly Dictionary<(uint Cell, int Month), Totals> _controls = [];
        private readonly double[] _ice;
        private readonly int[] _days = new int[12];
        private readonly Totals _global = new();

        private sealed class Totals
        {
            internal HeatTotals Heat;
            internal double Pressure, East, North, Rain, Evaporation, Column, Humidity, Dry, Moist, Exchange;
            internal double Low, Upper, Mixing, Convergence;

            internal void Add(double area, HeatBudget heat, WeatherDay day, MoistureBudget air)
            {
                Heat.Add(area, heat);
                Pressure += area * air.ReducedPressureHpa10 / 10;
                East += area * air.EastMs10 / 10;
                North += area * air.NorthMs10 / 10;
                Rain += area * (day.RainMm10 + day.SnowfallMm10) / 10;
                Evaporation += area * day.EvaporationMm10 / 10;
                Column += area * air.ClosingMm10 / 10;
                double ratio = (double)air.ClosingMm10 / air.CapacityMm10;
                Humidity += area * ratio;
                if (ratio < 0.6) Dry += area;
                if (ratio >= 0.75) Moist += area;
                Exchange += area * heat.ExchangeWm2;
            }
        }

        internal ClimateDiagnostics(EnvironmentMap map, EnvironmentModel model)
        {
            _model = model;
            model.EnableMoistureTracking();
            _cells = [.. map.WeatherCells.Select(map.Cell)];
            _ice = new double[12 * _cells.Length];
            foreach (var cell in _cells)
            {
                _zones.TryAdd(cell.LatitudeE6, new Totals());
                if (!RainCell(map, cell.CellId)) continue;
                _traces.Add(cell.CellId, model.TrackMoistureIntervals(cell.CellId));
                for (int m = 1; m <= 12; m++) _controls.Add((cell.CellId, m), new Totals());
            }
        }

        internal void Observe(int i, int month, ThermalReading thermal)
        {
            var cell = _cells[i];
            uint id = cell.CellId;
            if (i == 0) _days[month - 1]++;
            _ice[12 * i + month - 1] += thermal.Ice?.Coverage ?? 0;
            var heat = thermal.Budget!.Value;
            var day = _model.Weather(id);
            var air = _model.PhysicsBudget(id);
            _global.Add(cell.AreaM2, heat, day, air);
            _zones[cell.LatitudeE6].Add(cell.AreaM2, heat, day, air);
            if (!_traces.TryGetValue(id, out var trace)) return;
            var control = _controls[(id, month)];
            control.Add(1, heat, day, air);
            control.Convergence += trace.Span[^1].ConvergencePermille;
            foreach (var row in trace.Span)
            {
                control.Low += row.LowLevelMm10 / 10;
                control.Upper += row.ReturnMm10 / 10;
                control.Mixing += row.MixingMm10 / 10;
            }
        }

        internal string Surface(int i, int month)
        {
            var physical = _cells[i].Physical!;
            if (physical.LandFractionE6 >= 500_000) return physical.ElevationM >= 1500 ? "high-land" : "low-land";
            return _ice[12 * i + month] >= 0.5 * _days[month] ? "sea-ice" : "open-water";
        }

        internal void Report(ILogger logger, int days)
        {
            var h = _global.Heat;
            double area = h.Area, imbalance = (h.Absorbed - h.Outgoing) / area;
            ClimateBudget(logger, h.Absorbed / area, h.Outgoing / area, imbalance, h.Storage / (86400 * area),
                _global.Exchange / area, h.Latent / (86400 * area), h.MaxResidual, _global.Column / area,
                _global.Humidity / area, _global.Dry / area, _global.Moist / area, _global.Rain / area, _global.Evaporation / area);
            // Integrate from the south pole. Remove the global imbalance so both poles close.
            double north = 0;
            var latitudes = _zones.Keys.Order().ToArray();
            for (int i = 0; i < latitudes.Length; i++)
            {
                int latitude = latitudes[i];
                var z = _zones[latitude];
                area = z.Heat.Area;
                north += (z.Heat.Absorbed - z.Heat.Outgoing - imbalance * area) / (days * 1e15);
                double edge = i + 1 == latitudes.Length ? 90 : (latitude + latitudes[i + 1]) / 2e6;
                ClimateZone(logger, latitude / 1e6, z.Pressure / area, z.East / area, z.North / area,
                    (z.Rain - z.Evaporation) / area, z.Humidity / area, edge, north);
            }
            foreach (var ((cell, month), c) in _controls)
            {
                double n = c.Heat.Area;
                ClimateFlow(logger, cell, month, c.Rain / n, c.Evaporation / n, c.Low / n, c.Upper / n, c.Mixing / n,
                    c.Convergence / n, c.Column / n, c.Humidity / n, c.East / n, c.North / n);
            }
        }
    }

    [LoggerMessage(23, LogLevel.Information, "ClimateSkill {Group} bias_c={Bias} rmse_c={Heat} rmse_mm={Water} precipitation_r={Correlation}")]
    private static partial void Skill(ILogger logger, string group, double bias, double heat, double water, double? correlation);

    [LoggerMessage(24, LogLevel.Information, "ClimateBudget absorbed_wm2={Absorbed} outgoing_wm2={Outgoing} net_wm2={Net} storage_wm2={Storage} exchange_wm2={Exchange} latent_wm2={Latent} max_residual_jm2={Residual} column_mm={Column} crh={Humidity} below_60={Dry} at_least_75={Moist} p_mm_day={Rain} e_mm_day={Evaporation}")]
    private static partial void ClimateBudget(ILogger logger, double absorbed, double outgoing, double net, double storage,
        double exchange, double latent, double residual, double column, double humidity, double dry, double moist, double rain, double evaporation);

    [LoggerMessage(25, LogLevel.Information, "ClimateZone lat={Latitude} slp_hpa={Pressure} east_ms={East} north_ms={North} p_minus_e_mm_day={Water} crh={Humidity} edge_deg={Edge} north_pw={Transport}")]
    private static partial void ClimateZone(ILogger logger, double latitude, double pressure, double east, double north,
        double water, double humidity, double edge, double transport);

    [LoggerMessage(26, LogLevel.Information, "ClimateFlow {Cell} month={Month} p_mm_day={Rain} e_mm_day={Evaporation} low_mm_day={Low} return_mm_day={Upper} mixing_mm_day={Mixing} convergence_permille={Convergence} column_mm={Column} crh={Humidity} east_ms={East} north_ms={North}")]
    private static partial void ClimateFlow(ILogger logger, uint cell, int month, double rain, double evaporation, double low,
        double upper, double mixing, double convergence, double column, double humidity, double east, double north);
}
