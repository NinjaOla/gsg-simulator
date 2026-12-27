using static System.FormattableString;

namespace WeatherSim.Maps;

/// <summary>A <see cref="PlaceReport"/> in words, the same as in the browser.</summary>
public static class PlaceText
{
    static readonly string[] Winds = ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"];

    /// <summary>Where a wind with these parts comes from.</summary>
    public static string From(float east, float north) => Winds[(int)MathF.Round((MathF.Atan2(-east, -north) * 180 / MathF.PI + 360) % 360 / 45) % 8];
    public static string Position(float lat, float lon) => Invariant($"{MathF.Abs(lat):F0}° {(lat >= 0 ? "N" : "S")}, {MathF.Abs(lon):F0}° {(lon >= 0 ? "E" : "W")}");

    public static string Subtitle(this PlaceReport p) =>
        Invariant($"{(p.Land ? "Land" : "Ocean")} cell {p.Index}{(p.Range is { } range ? ", " + range : "")}{(p.Ground is { } ground ? ", " + ground : "")}{(p.Land ? Invariant($", {p.Height:F0} m") : "")}");

    /// <summary>Name and value of everything worth knowing here now.</summary>
    public static List<(string Name, string Value)> Now(this PlaceReport p)
    {
        float wind = MathF.Sqrt(p.WindE * p.WindE + p.WindN * p.WindN), current = MathF.Sqrt(p.CurrentE * p.CurrentE + p.CurrentN * p.CurrentN);
        var rows = new List<(string, string)>();
        if (p.Tsunami > 0) rows.Add(("Tsunami", Invariant($"{p.Tsunami:F1} m {(p.TsunamiHours > 1 ? Invariant($"in {p.TsunamiHours:F0} h") : p.TsunamiHours > 0 ? "within the hour" : "has arrived")}")));
        rows.Add(("Air", Invariant($"{p.AirT:F1} °C")));
        rows.Add(p.Land || p.SeaT is null ? ("Ground", Invariant($"{p.GroundT:F1} °C")) : ("Sea surface", Invariant($"{p.SeaT:F1} °C")));
        rows.Add(("Wind", Invariant($"{wind:F1} m/s from the {From(p.WindE, p.WindN)}")));
        rows.Add(("Pressure", Invariant($"{p.Pressure:F0} hPa")));
        rows.Add(("Rain and snow", Invariant($"{p.Rain + p.Snow:F2} mm/h")));
        rows.Add(("Humidity", Invariant($"{p.Humidity * 100:F0}%")));
        rows.Add(("Cloud", Invariant($"{p.Cloud * 100:F0}%")));
        rows.Add(("Sunlight", Invariant($"{p.Sun:F0} W/m²")));
        rows.Add(("Day length", Invariant($"{(int)p.DayLength} h {(int)(p.DayLength % 1 * 60)} min")));
        if (p.Ash > 0.01f) rows.Add(("Volcanic ash", Invariant($"{100 * (1 - MathF.Exp(-0.35f * p.Ash)):F0}% of the sun")));
        if (current > 0.001f) rows.Add(("Current", Invariant($"{current:F2} m/s toward the {From(-p.CurrentE, -p.CurrentN)}")));
        if (p.Zone is { } zone) rows.Add(("Quake zone", zone));
        return rows;
    }

    /// <summary>One line on the last twelve months.</summary>
    public static string Year(this PlaceReport p) => !p.HasYear ? "Still recording the first year." :
        Invariant($"{p.MonthlyRain.Sum() * 365 / 12:F0} mm in twelve months.") + (p.Monsoon == 2 ? Invariant($" Monsoon: the wind turns {p.WindTurn:F0}° between January and July.") : p.Monsoon == 1 ? " Wet summer, dry winter." : "");
}
