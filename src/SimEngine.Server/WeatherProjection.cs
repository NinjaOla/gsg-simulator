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
            for (var i = 0; i < cells.Length; i++)
            {
                var day = read(cells[i]);
                grid.TemperatureC10[i] = day.TemperatureC10;
                grid.PrecipitationMm10[i] = day.RainMm10 + day.SnowfallMm10;
                grid.SoilMm10[i] = day.SoilMm10;
            }
            return grid;
        }
        return new(model.LastSettledDate, [.. model.Stations.Select(id => Project(model.Inspect(id)))])
        {
            Storms = [.. model.Storms.Select(s => new StormReading(s.Layer, s.Day, s.LatitudeE6, s.LongitudeE6))],
            Grid = Grid(model.Weather),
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
            })]);
    }
}
