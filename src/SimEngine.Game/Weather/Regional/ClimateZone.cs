using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using WeatherSim.Geography;

namespace SimEngine.Game.Weather;

/// <summary>
/// A kind of climate, such as a hot desert: average temperature and rain for the twelve parts of the year, north of the equator.
/// South of it they are shifted by half a year. Cells without averages of their own get those of their zone.
/// A zone with only one of the two changes only that, so that two zones can be combined.
/// </summary>
public sealed record ClimateZone
{
    /// <summary>On the map, such as <c>#E39550</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Color { get; init; }
    /// <summary>A zone of the sea has <see cref="ThermalSurface.Ocean"/>. All others are for land.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), JsonConverter(typeof(SurfaceName))] public ThermalSurface? Surface { get; init; }
    /// <summary>Rain comes in longer wet and dry spells.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Monsoon { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public decimal[]? TemperatureC { get; init; }
    /// <summary>Rain and snow in a month of about 30 days.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public decimal[]? RainMm { get; init; }
    /// <summary>Outlines of [latitude, longitude] where the zone replaces the averages of the cells.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public float[][][]? Areas { get; init; }

    [JsonIgnore] internal bool IsWhole => TemperatureC != null && RainMm != null;

    internal sealed class SurfaceName() : JsonStringEnumConverter<ThermalSurface>(JsonNamingPolicy.CamelCase, false);

    /// <summary>The field with a mistake and what it must be, or null.</summary>
    internal (string Field, string Problem)? Invalid() =>
        Color != null && !(Color.Length == 7 && Color[0] == '#' && Color.Skip(1).All(char.IsAsciiHexDigit)) ? ("color", "must look like #E39550.") :
        TemperatureC is { } t && !(t.Length == 12 && t.All(v => v is >= -100 and <= 60)) ? ("temperatureC", "must be 12 values from -100 to 60.") :
        RainMm is { } r && !(r.Length == 12 && r.All(v => v is >= 0 and <= 10_000)) ? ("rainMm", "must be 12 values from 0 to 10000.") :
        Areas?.Any(a => a is not { Length: >= 3 } || a.Any(p => p is not [>= -90 and <= 90, >= -180 and <= 180])) == true
            ? ("areas", "must be outlines of 3 or more points [latitude, longitude].") : null;

    /// <summary>This zone with the fields that a higher pack sets.</summary>
    internal ClimateZone With(ClimateZone changes) => new()
    {
        Color = changes.Color ?? Color, Surface = changes.Surface ?? Surface, Monsoon = changes.Monsoon ?? Monsoon,
        TemperatureC = changes.TemperatureC ?? TemperatureC, RainMm = changes.RainMm ?? RainMm, Areas = changes.Areas ?? Areas,
    };

    internal bool Covers(ClimateCell cell)
    {
        if (Areas == null || !Fits(cell)) return false;
        foreach (var area in Areas)
            if (Outline.Contains([.. area.Select(p => (p[0], p[1]))], cell.LatitudeE6 / 1e6f, cell.LongitudeE6 / 1e6f)) return true;
        return false;
    }

    internal bool Fits(ClimateCell cell) => Surface == ThermalSurface.Ocean == (cell.Surface == ThermalSurface.Ocean);

    /// <summary>The averages of a cell in this zone. What the zone does not set stays as it was.</summary>
    internal ImmutableArray<MonthlyNormal> Over(ImmutableArray<MonthlyNormal> before, bool south) =>
        [.. Enumerable.Range(0, 12).Select(month =>
        {
            var m = south ? (month + 6) % 12 : month;
            return new MonthlyNormal(TemperatureC is { } t ? Tenths(t[m]) : before[month].TemperatureC10, RainMm is { } r ? Tenths(r[m]) : before[month].PrecipitationMm10);
        })];

    /// <summary>How unlike the zone these averages are. Rain counts by its square root: 10 mm more matter in a desert, not in a rainforest.</summary>
    internal double Distance(ImmutableArray<MonthlyNormal> months, bool south)
    {
        var sum = 0.0;
        for (var month = 0; month < 12; month++)
        {
            var m = south ? (month + 6) % 12 : month;
            var warmer = months[month].TemperatureC10 / 10.0 - (double)TemperatureC![m];
            var wetter = 2 * (Math.Sqrt(months[month].PrecipitationMm10 / 10.0) - Math.Sqrt((double)RainMm![m]));
            sum += warmer * warmer + wetter * wetter;
        }
        return sum;
    }

    internal static int Tenths(decimal value) => (int)Math.Round(value * 10, MidpointRounding.AwayFromZero);
}
