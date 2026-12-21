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
            var grid = new WeatherGrid(new int[cells.Length], new int[cells.Length], new int[cells.Length])
            {
                Thermal = model.ThermalEpoch is { } epoch ? new(epoch, new int[cells.Length]) : null,
            };
            for (var i = 0; i < cells.Length; i++)
            {
                var day = read(cells[i]);
                grid.TemperatureC10[i] = day.TemperatureC10;
                grid.PrecipitationMm10[i] = day.RainMm10 + day.SnowfallMm10;
                grid.SoilMm10[i] = day.SoilMm10;
                if (grid.Thermal != null)
                    grid.Thermal.SurfaceC10[i] = model.Heat(cells[i])?.SurfaceC10
                        ?? throw new InvalidDataException($"Missing surface temperature at cell {cells[i]}.");
            }
            return grid;
        }
        return new(model.LastSettledDate, [.. model.Stations.Select(id => Project(model.Inspect(id)))])
        {
            GulfHurricaneDay = model.GulfHurricaneDay,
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
            observation.MaritimeC10, day.RainMm10, day.SnowfallMm10, day.SnowpackMm10, day.SoilMm10, day.RunoffMm10,
            day.EvaporationMm10, day.Hazards.ToString(), observation.BaseChanceE6, observation.WetChanceE6,
            observation.RollE6, applied.ShiftMC, applied.IntensityE6, applied.VariabilityE6, applied.EvaporationE6,
            [.. report.Sources.Select(s => new ClimateEffect(s.Id, s.Effective, s.Input, s.Unit,
                s.Contribution.MeanTemperatureMC, s.Contribution.WetChanceE6, s.Contribution.WetIntensityE6,
                s.Contribution.VariabilityE6, s.Contribution.EvaporationE6, s.Contribution.StormRiskE6, s.Saturated)
            {
                Heat = s.Thermal is { } d ? new(d.Albedo, d.Capacity, d.Transmission, d.SurfaceWm2, d.AirWm2, d.Evaporation) : null,
            })])
        {
            Heat = report.Heat is { Budget: { } b } heat ? new(heat.LandC10, heat.WaterC10, b.IncidentWm2,
                b.AbsorbedWm2, b.OutgoingWm2, b.ExchangeWm2, b.SurfaceSourceWm2, b.AirSourceWm2,
                b.LatentJm2 / 86400, (b.ClosingJm2 - b.OpeningJm2) / 86400, b.ResidualJm2,
                b.Albedo, b.Transmission, b.CapacityJm2K, b.EvaporationFactor, b.Saturated) : null,
        };
    }
}
