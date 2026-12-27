using SimEngine.Contracts;
using SimEngine.Game.Weather;

namespace SimEngine.Server;

public static class WeatherProjection
{
    public static WeatherSummary Project(IEnvironmentView model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var cells = model.WeatherCells;
        WeatherGrid? Grid(Func<uint, WeatherDay> read)
        {
            if (cells.IsEmpty) return null;
            var grid = new WeatherGrid(new int[cells.Length], new int[cells.Length], new int[cells.Length]);
            if (model.ThermalEpoch is { } epoch)
            {
                var flows = model.CrossingFlows;
                var air = new AtmosphereGrid(new int[cells.Length], new int[cells.Length], new int[cells.Length],
                    new int[cells.Length], new int[cells.Length], new int[flows.Length], new int[flows.Length]);
                for (var i = 0; i < flows.Length; i++)
                {
                    air.CrossingPermille[i] = flows[i].FromAToBPermille;
                    air.CrossingUpliftMm10[i] = flows[i].UpliftMm10;
                }
                grid = grid with { Thermal = new(epoch, new int[cells.Length]) { Atmosphere = air } };
            }
            for (var i = 0; i < cells.Length; i++)
            {
                var day = read(cells[i]);
                grid.TemperatureC10[i] = day.TemperatureC10;
                grid.PrecipitationMm10[i] = day.RainMm10 + day.SnowfallMm10;
                grid.SoilMm10[i] = day.SoilMm10;
                if (grid.Thermal?.Atmosphere is { } air)
                {
                    var heat = model.Heat(cells[i])
                        ?? throw new InvalidDataException($"Missing surface temperature at cell {cells[i]}.");
                    grid.Thermal.SurfaceC10[i] = heat.SurfaceC10;
                    air.EastMs10[i] = heat.Air.EastMs10;
                    air.NorthMs10[i] = heat.Air.NorthMs10;
                    air.PressureHpa10[i] = heat.Air.PressureHpa10;
                    air.SnowpackMm10[i] = day.SnowpackMm10;
                    air.UpliftMm10[i] = heat.Air.UpliftMm10;
                }
            }
            return grid;
        }
        return new(model.LastSettledDate, [.. model.Stations.Select(id => Project(model.Inspect(id)))])
        {
            Storms = [.. model.Storms.Select(s => new StormReading(s.Layer, s.Day, s.LatitudeE6, s.LongitudeE6))],
            Grid = Grid(model.Weather),
            PhysicsComparison = model.HasComparison ? Grid(model.ComparisonWeather) : null,
        };
    }

    private static StationReading Project(ClimateReport report)
    {
        var day = report.Day;
        var observation = report.Observation;
        var applied = report.Applied;
        return new(report.CellId, day.TemperatureC10, day.AnomalyC10, report.ReferenceDepartureC10,
            day.RainMm10, day.SnowfallMm10, day.SnowpackMm10, day.SoilMm10, day.RunoffMm10,
            day.EvaporationMm10, day.Hazards.ToString(), observation.BaseChanceE6, observation.WetChanceE6,
            observation.RollE6, applied.ShiftMC, applied.IntensityE6, applied.VariabilityE6, applied.EvaporationE6,
            [.. report.Sources.Select(s => new ClimateEffect(s.Id, s.Effective, s.Input, s.Unit,
                s.Contribution.MeanTemperatureMC, s.Contribution.WetChanceE6, s.Contribution.WetIntensityE6,
                s.Contribution.VariabilityE6, s.Contribution.EvaporationE6, s.Contribution.StormRiskE6, s.Saturated)
            {
                RainSpellE6 = s.Contribution.RainSpellE6,
                Heat = s.Thermal is { } d ? new(d.Albedo, d.Capacity, d.Transmission, d.SurfaceWm2, d.AirWm2, d.Evaporation) : null,
            })])
        {
            Water = report.Heat is { Water: var water } ? new(water.OpeningLandMm10, water.LandPrecipitationMm10,
                water.LandEvaporationMm10, water.ClosingLandMm10, water.MarinePrecipitationMm10, water.MarineEvaporationMm10) : null,
            Heat = report.Heat is { Budget: { } b } heat ? new(heat.LandC10, heat.WaterC10, b.IncidentWm2,
                b.AbsorbedWm2, b.OutgoingWm2, b.ExchangeWm2, b.SurfaceSourceWm2, b.AirSourceWm2,
                b.LatentJm2 / 86400, (b.ClosingJm2 - b.OpeningJm2) / 86400, b.ResidualJm2,
                b.Albedo, b.Transmission, b.CapacityJm2K, b.EvaporationFactor, b.Saturated)
                { TransportWm2 = b.TransportJm2 / 86400 } : null,
        };
    }
}
