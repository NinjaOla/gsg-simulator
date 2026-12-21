using System.Globalization;
using Microsoft.Extensions.Logging;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Ui.Console;

internal static partial class WeatherProbe
{
    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void TraceDays(ILogger logger, EnvironmentModel model, EnvironmentMap map,
        uint[] ids, ulong seed, DateOnly last, bool globalHeat)
    {
        var simulation = map.Simulation;
        var intervals = map.FourHourTransport ? ids.ToDictionary(id => id, model.TrackMoistureIntervals) : null;
        model.AdvanceTo(last, onDay: current =>
        {
            var date = Iso(current.LastSettledDate);
            if (map.FourHourTransport) DailyTransport(logger, date, seed, current.TransportPasses);
            if (globalHeat) ReportGlobe(logger, current, map, date, seed);
            foreach (var id in ids)
            {
                void Report(string name, WeatherDay d) => DailyWeather(logger, id, seed, date, name,
                    d.TemperatureC10 / 10d, d.RainMm10 / 10d, d.SnowfallMm10 / 10d, d.EvaporationMm10 / 10d,
                    d.SoilMm10 / 10d, d.SnowpackMm10 / 10d, d.RunoffMm10 / 10d);
                if (simulation.ClimateBaseline) Report("baseline", current.Weather(id));
                if (!simulation.PhysicsFirst) continue;
                var day = current.HasComparison ? current.ComparisonWeather(id) : current.Weather(id);
                Report("physics", day);
                var b = current.PhysicsBudget(id);
                if (intervals != null)
                {
                    var rows = intervals[id].Span;
                    for (int j = 0; j < rows.Length; j++)
                    {
                        var r = rows[j];
                        Interval(logger, id, date, seed, j + 1, r.Passes, r.OpeningAirC10 / 10d, r.AirC10 / 10d,
                            r.CapacityMm10 / 10d, r.AvailableMm10 / 10, r.RidgeMm10 / 10, r.SaturationMm10 / 10, r.ConvergencePermille,
                            r.AboveHours, r.ExcessExportMm10 / 10, r.LowLevelMm10 / 10, r.ReturnMm10 / 10, r.MixingMm10 / 10);
                    }
                    var observation = current.Inspect(id).Observation;
                    RainRoll(logger, id, date, seed, Math.Clamp((int)Math.Round(rows[^1].ConvergencePermille), -100, 200),
                        observation.WetChanceE6, observation.RollE6);
                }
                int residual = b.OpeningMm10 + b.PrevailingMm10 + b.OnshoreMm10 + b.PressureMixMm10 + day.EvaporationMm10
                    - day.RainMm10 - day.SnowfallMm10 - b.VentilationMm10 - b.OverflowMm10 - b.ClosingMm10;
                DailyMoisture(logger, id, seed, date, b.OpeningMm10 / 10d, b.PrevailingMm10 / 10d, b.OnshoreMm10 / 10d,
                    b.PressureMixMm10 / 10d, b.UpliftMm10 / 10d, b.VentilationMm10 / 10d, b.OverflowMm10 / 10d,
                    b.ClosingMm10 / 10d, residual / 10d, b.PressureHpa10 / 10d, b.EastMs10 / 10d, b.NorthMs10 / 10d);
                if (current.Heat(id) is not { Budget: { } h } heat) continue;
                if (heat.Ice is { } ice)
                    DailyIce(logger, id, seed, date, heat.WaterC10!.Value / 10d, ice.TemperatureC,
                        ice.ThicknessM, ice.MassKgM2, ice.ColdJm2, ice.EnergyJm2, ice.Coverage * 100, ice.FloeThicknessM);
                DailyHeat(logger, id, seed, date, heat.SurfaceC10 / 10d, h.OpeningJm2, h.ClosingJm2, h.IncidentWm2,
                    h.AbsorbedWm2, h.OutgoingWm2, h.SurfaceSourceWm2 + h.AirSourceWm2, h.ExchangeWm2,
                    h.TransportJm2, h.LatentJm2, h.Albedo, h.ResidualJm2);
                var w = heat.Water;
                DailyWater(logger, id, seed, date, w.OpeningLandMm10 / 10d, w.LandPrecipitationMm10 / 10d,
                    w.LandEvaporationMm10 / 10d, w.ClosingLandMm10 / 10d, w.LandResidualMm10 / 10d,
                    w.MarinePrecipitationMm10 / 10d, w.MarineEvaporationMm10 / 10d);
            }
        });
    }

    [LoggerMessage(19, LogLevel.Information, "DailyTransport {Date} seed={Seed} interval_hours=4 passes={Passes}")]
    private static partial void DailyTransport(ILogger logger, string date, ulong seed, int passes);

    [LoggerMessage(21, LogLevel.Information, "IntervalMoisture {CellId} {Date} seed={Seed} interval={Number} passes={Passes} opening_c={Opening} air_c={Air} capacity_mm={Capacity} available_mm={Available} ridge_mm={Ridge} saturation_mm={Held} convergence_permille={Convergence} above_h={Hours} excess_export_mm={Export} low_mm={Low} return_mm={Upper} mixing_mm={Mixing}")]
    private static partial void Interval(ILogger logger, uint cellId, string date, ulong seed, int number, int passes,
        double opening, double air, double capacity, double available, double ridge, double held, double convergence, double hours, double export,
        double low, double upper, double mixing);

    [LoggerMessage(22, LogLevel.Information, "DailyRainRoll {CellId} {Date} seed={Seed} convergence_lift={Lift} chance_e6={Chance} roll_e6={Roll}")]
    private static partial void RainRoll(ILogger logger, uint cellId, string date, ulong seed, int lift, int chance, int roll);

    private struct HeatTotals
    {
        internal double Area, Sun, Reflected, Absorbed, Outgoing, Transport, Storage, MaxResidual, Latent, External;

        internal void Add(double weight, in HeatBudget h)
        {
            Area += weight;
            Sun += weight * h.IncidentWm2;
            Reflected += weight * h.SurfaceReflectedWm2;
            Absorbed += weight * h.AbsorbedWm2;
            Outgoing += weight * h.OutgoingWm2;
            Latent += weight * h.LatentJm2;
            External += weight * (h.AirSourceWm2 + h.SurfaceSourceWm2);
            Transport += weight * h.TransportJm2;
            Storage += weight * (h.ClosingJm2 - h.OpeningJm2);
            MaxResidual = Math.Max(MaxResidual, Math.Abs(h.ResidualJm2));
        }

        internal readonly void ReportCap(ILogger logger, string date, ulong seed, string hemisphere)
        {
            if (Area == 0) return;
            // Internal face transfers cancel, leaving net sensible import into the cap.
            double scale = 86400 * Area;
            DailyPolarHeat(logger, date, seed, hemisphere, Area, Sun / Area, Reflected / Area, Absorbed / Area,
                Outgoing / Area, Transport / scale, Latent / scale, External / Area, Storage / scale, MaxResidual);
        }
    }

    private static void ReportGlobe(ILogger logger, EnvironmentModel model, EnvironmentMap map, string date, ulong seed)
    {
        double northArea = 0, southArea = 0, north = 0, south = 0;
        HeatTotals globe = default, arctic = default, antarctic = default;
        foreach (var id in map.WeatherCells)
        {
            var cell = map.Cell(id);
            var h = model.Heat(id)!.Value.Budget!.Value;
            double weight = cell.AreaM2;
            double n = cell.LatitudeE6 switch { > 0 => weight, < 0 => 0, _ => weight / 2 };
            northArea += n;
            southArea += weight - n;
            north += h.IncidentWm2 * n;
            south += h.IncidentWm2 * (weight - n);
            globe.Add(weight, h);
            if (cell.LatitudeE6 >= 60_000_000) arctic.Add(weight, h);
            if (cell.LatitudeE6 <= -60_000_000) antarctic.Add(weight, h);
        }
        double area = globe.Area;
        DailyGlobe(logger, date, seed, (north + south) / area, map.Planet!.SolarIrradiance / 4,
            northArea == 0 ? null : north / northArea, southArea == 0 ? null : south / southArea,
            globe.Absorbed / area, globe.Outgoing / area, globe.Transport / area, globe.Storage / (86400 * area), globe.MaxResidual,
            globe.Latent / (86400 * area), globe.External / area, arctic.Transport / 86400, antarctic.Transport / 86400);
        arctic.ReportCap(logger, date, seed, "north");
        antarctic.ReportCap(logger, date, seed, "south");
    }

    [LoggerMessage(18, LogLevel.Information, "DailyPolarHeat {Date} seed={Seed} cap={Cap} area_m2={AreaM2} sun_wm2={Sun} reflected_wm2={SurfaceReflected} absorbed_wm2={Absorbed} outgoing_wm2={Outgoing} import_wm2={SensibleImport} latent_wm2={Latent} external_wm2={External} storage_wm2={Storage} max_residual_jm2={MaxResidual}")]
    private static partial void DailyPolarHeat(ILogger logger, string date, ulong seed, string cap, double areaM2,
        double sun, double surfaceReflected, double absorbed, double outgoing, double sensibleImport, double latent,
        double external, double storage, double maxResidual);

    [LoggerMessage(16, LogLevel.Information, "DailyGlobe {Date} seed={Seed} sun_wm2={Sun} expected_wm2={Expected} north_wm2={North} south_wm2={South} absorbed_wm2={Absorbed} outgoing_wm2={Outgoing} transport_jm2={TransportJm2} storage_wm2={Storage} max_residual_jm2={MaxResidual} latent_wm2={Latent} external_wm2={External} north_import_w={NorthImportW} south_import_w={SouthImportW}")]
    private static partial void DailyGlobe(ILogger logger, string date, ulong seed, double sun, double expected,
        double? north, double? south, double absorbed, double outgoing, double transportJm2, double storage,
        double maxResidual, double latent, double external, double northImportW, double southImportW);

    [LoggerMessage(17, LogLevel.Information, "DailyIce {CellId} {Date} seed={Seed} water_c={WaterC} ice_c={IceC} thickness_m={ThicknessM} mass_kgm2={MassKgM2} cold_jm2={ColdJm2} ice_jm2={EnergyJm2} cover_pct={CoverPercent} floe_m={FloeThicknessM}")]
    private static partial void DailyIce(ILogger logger, uint cellId, ulong seed, string date, double waterC,
        double? iceC, double thicknessM, double massKgM2, double coldJm2, double energyJm2, double coverPercent, double floeThicknessM);

    [LoggerMessage(11, LogLevel.Information, "WeatherProbeRun {World} seed={Seed} start={Start} from={From} through={Through} sea_ice={SeaIce} partial_cover={PartialCover} air_flow={AirFlow}")]
    private static partial void ProbeRun(ILogger logger, string world, ulong seed, string start, string from, string through, bool seaIce, bool partialCover, string airFlow);

    [LoggerMessage(12, LogLevel.Information, "DailyWeather {CellId} {Date} seed={Seed} model={Model} air_c={AirC} rain_mm={RainMm} snow_mm={SnowMm} evaporation_mm={EvaporationMm} soil_mm={SoilMm} snowpack_mm={SnowpackMm} runoff_mm={RunoffMm}")]
    private static partial void DailyWeather(ILogger logger, uint cellId, ulong seed, string date, string model,
        double airC, double rainMm, double snowMm, double evaporationMm, double soilMm, double snowpackMm, double runoffMm);

    [LoggerMessage(13, LogLevel.Information, "DailyMoisture {CellId} {Date} seed={Seed} opening_mm={OpeningMm} prevailing_mm={PrevailingMm} onshore_mm={OnshoreMm} mixing_mm={PressureMixMm} uplift_mm={UpliftMm} ventilation_mm={VentilationMm} overflow_mm={OverflowMm} closing_mm={ClosingMm} residual_mm={ResidualMm} pressure_hpa={PressureHpa} east_ms={EastMs} north_ms={NorthMs}")]
    private static partial void DailyMoisture(ILogger logger, uint cellId, ulong seed, string date, double openingMm,
        double prevailingMm, double onshoreMm, double pressureMixMm, double upliftMm, double ventilationMm,
        double overflowMm, double closingMm, double residualMm, double pressureHpa, double eastMs, double northMs);

    [LoggerMessage(14, LogLevel.Information, "DailyHeat {CellId} {Date} seed={Seed} surface_c={SurfaceC} opening_jm2={OpeningJm2} closing_jm2={ClosingJm2} sun_wm2={Sun} absorbed_wm2={Absorbed} outgoing_wm2={Outgoing} external_wm2={External} exchange_wm2={Exchange} transport_jm2={TransportJm2} latent_jm2={LatentJm2} albedo={Albedo} residual_jm2={ResidualJm2}")]
    private static partial void DailyHeat(ILogger logger, uint cellId, ulong seed, string date, double surfaceC,
        double openingJm2, double closingJm2, double sun, double absorbed, double outgoing, double external,
        double exchange, double transportJm2, double latentJm2, double albedo, double residualJm2);

    [LoggerMessage(15, LogLevel.Information, "DailyWater {CellId} {Date} seed={Seed} land_open_mm={LandOpen} land_precip_mm={LandPrecip} land_evap_mm={LandEvap} land_close_mm={LandClose} land_residual_mm={LandResidual} marine_precip_mm={MarinePrecip} marine_evap_mm={MarineEvap}")]
    private static partial void DailyWater(ILogger logger, uint cellId, ulong seed, string date, double landOpen,
        double landPrecip, double landEvap, double landClose, double landResidual, double marinePrecip, double marineEvap);
}
