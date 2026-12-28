using Microsoft.Extensions.Logging;

namespace SimEngine.Game.Ui.Console;

internal static partial class WeatherProbe
{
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

    [LoggerMessage(23, LogLevel.Information, "ClimateSkill {Group} bias_c={Bias} rmse_c={Heat} rmse_mm={Water} precipitation_r={Correlation}")]
    private static partial void Skill(ILogger logger, string group, double bias, double heat, double water, double? correlation);
}
