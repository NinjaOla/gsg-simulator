using System.Globalization;
using Microsoft.Extensions.Logging;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Ui.Console;

internal static partial class WeatherProbe
{
    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void TraceDays(ILogger logger, EnvironmentModel model, uint[] ids, ulong seed, DateOnly last) =>
        model.AdvanceTo(last, onDay: current =>
        {
            foreach (var id in ids)
            {
                var d = current.Weather(id);
                DailyWeather(logger, id, seed, Iso(current.LastSettledDate),
                    d.TemperatureC10 / 10d, d.RainMm10 / 10d, d.SnowfallMm10 / 10d, d.EvaporationMm10 / 10d,
                    d.SoilMm10 / 10d, d.SnowpackMm10 / 10d, d.RunoffMm10 / 10d);
            }
        });

    [LoggerMessage(11, LogLevel.Information, "WeatherProbeRun {World} seed={Seed} start={Start} from={From} through={Through}")]
    private static partial void ProbeRun(ILogger logger, string world, ulong seed, string start, string from, string through);

    [LoggerMessage(12, LogLevel.Information, "DailyWeather {CellId} {Date} seed={Seed} air_c={AirC} rain_mm={RainMm} snow_mm={SnowMm} evaporation_mm={EvaporationMm} soil_mm={SoilMm} snowpack_mm={SnowpackMm} runoff_mm={RunoffMm}")]
    private static partial void DailyWeather(ILogger logger, uint cellId, ulong seed, string date,
        double airC, double rainMm, double snowMm, double evaporationMm, double soilMm, double snowpackMm, double runoffMm);
}
