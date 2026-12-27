using WeatherSim;

namespace SimEngine.Game.Weather;

/// <summary>Illustrative daily precipitation between stations. Never feeds the water balance.</summary>
public readonly struct EarthRainfall(DateOnly date, int gulfHurricaneDay, int yearDays = YearPart.Earth)
{
    private readonly float _season = MathF.Tau * ((float)YearPart.Season(date.ToDateTime(default), yearDays) - 104) / 365.25f;
    private readonly float _wave = MathF.Tau * (date.DayNumber % 97) / 97;
    private readonly float _front = MathF.Tau * (date.DayNumber % 149) / 149;

    public float Sample(float longitude, float latitude, ThermalSurface surface)
    {
        static float Falloff(float distance, float width) => Math.Max(0, 1 - Math.Abs(distance) / width);

        if (longitude < 0)
            longitude += 360;
        var lon = longitude * (MathF.PI / 180);
        var lat = latitude * (MathF.PI / 180);
        var summer = MathF.Sin(_season);
        var asia = Falloff(longitude - 105, 45) * Falloff(latitude - 10, 30);
        var ocean = surface == ThermalSurface.Ocean;
        // Land responds first. The rain belt follows it farther poleward over monsoon Asia.
        var heating = ocean ? MathF.Sin(_season - 0.45f) : summer;
        var belt = 3 + (7 + 9 * asia) * heating + 2 * MathF.Sin(4 * lon + _front);
        var tropical = Falloff(latitude - belt, 16);
        var temperate = Falloff(Math.Abs(latitude) - 48, 24);

        // Westward tropical waves; the seasonal displacement reverses their drift over Asia.
        var drift = 2 * _wave + 16 * asia * MathF.Cos(_season);
        var cells = MathF.Sin(13 * lon + drift + 2 * MathF.Sin(21 * lat + _front))
            + 0.6f * MathF.Cos(31 * lon - 27 * lat + 2 * drift)
            + 0.4f * MathF.Sin(57 * lon + 61 * lat + 17 * _front);
        var fronts = MathF.Cos(9 * lon - 14 * _front + 24 * lat + 2 * MathF.Sin(5 * lon - _wave));
        var rain = Math.Max(0, cells + 1.25f * tropical - 1.1f) * (4 + 12 * tropical)
            + Math.Max(0, fronts + 0.35f * cells - 0.55f) * 22 * temperate;
        if (surface == ThermalSurface.Desert)
            rain *= 0.12f;

        if (gulfHurricaneDay > 0)
        {
            var x = (longitude - 268) * 0.9f;
            var y = latitude - 26;
            var radius = MathF.Sqrt(x * x + y * y);
            var spiral = MathF.Cos(2 * MathF.Atan2(y, x) + 2 * radius - gulfHurricaneDay);
            rain += 48 * Falloff(radius - 1, 1) + (17 + 15 * spiral) * Falloff(radius, 6);
        }
        return rain;
    }
}
