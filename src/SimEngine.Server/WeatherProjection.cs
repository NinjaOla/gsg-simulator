using SimEngine.Contracts;
using SimEngine.Game.Weather;

namespace SimEngine.Server;

public static class WeatherProjection
{
    public static WeatherSummary Project(IEnvironmentView model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new(model.LastSettledDate, [.. model.Stations.Select(id => Project(model.Inspect(id)))]);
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
                s.Contribution.VariabilityE6, s.Contribution.EvaporationE6, s.Contribution.StormRiskE6, s.Saturated))]);
    }
}
