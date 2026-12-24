using System.Globalization;
using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Geography;

/// <summary>
/// A stretch of plate edge or a volcanic area with its own chances. Edit Data/zones.csv to change them.
/// Percentages are per day: of a quake of magnitude 6 or more at sea, and of an eruption of size 2 or more.
/// </summary>
public sealed record QuakeZone(string Name, bool RingOfFire, double QuakePercent, float LargestQuake, double EruptionPercent, int LargestEruption, float South, float North, float West, float East)
{
    public bool Contains(float lat, float lon) => lat >= South && lat <= North && (lon >= West && lon <= East || lon + 360 <= East || lon - 360 >= West);

    /// <summary>In the order of zones.csv. Where areas overlap, the first one counts.</summary>
    public static readonly IReadOnlyList<QuakeZone> Earth = [.. Table.Read("zones.csv").Select(r => new QuakeZone(r[0], r[1] == "yes", Table.Number(r[2]), (float)Table.Number(r[3]),
        Table.Number(r[4]), (int)Table.Number(r[5]), (float)Table.Number(r[6]), (float)Table.Number(r[7]), (float)Table.Number(r[8]), (float)Table.Number(r[9])))];
    public static QuakeZone? At(float lat, float lon) => Earth.FirstOrDefault(z => z.Contains(lat, lon));

    public IReadOnlyList<PlateEdge> Edges => _edges ??= [.. PlateEdge.Earth.Where(e => e.Zone == this)];
    public IReadOnlyList<Volcano> Volcanoes => _volcanoes ??= [.. Volcano.Earth.Where(v => v.Zone == this)];
    IReadOnlyList<PlateEdge>? _edges; IReadOnlyList<Volcano>? _volcanoes;
}

/// <summary>A piece of plate edge, about 45 km long (Bird 2003). Speed is how fast the plates move against each other, mm a year.</summary>
public sealed record PlateEdge(float Lat1, float Lon1, float Lat2, float Lon2, string Kind, float Speed)
{
    public static readonly IReadOnlyList<PlateEdge> Earth = [.. Table.Read("plates.csv").Select(r => new PlateEdge((float)Table.Number(r[0]), (float)Table.Number(r[1]),
        (float)Table.Number(r[2]), (float)Table.Number(r[3]), r[4], (float)Table.Number(r[5])))];

    public QuakeZone? Zone { get; } = QuakeZone.At(0.5f * (Lat1 + Lat2), Lon1);
    /// <summary>One plate is pushed under or against the other. Only this lifts enough water for a real tsunami.</summary>
    public bool Collides => Kind is "SUB" or "OCB" or "CCB";
    public bool Slides => Kind is "OTF" or "CTF";
    /// <summary>Largest quake this kind of edge can hold: spreading ridges are too warm and thin for big ones.</summary>
    public float Largest => Collides ? 10 : Slides ? 8 : 7;
    /// <summary>Its share of the quakes in its zone, before normalising.</summary>
    public double Weight => (Kind switch { "SUB" => 3, "OCB" => 2, "CCB" => 1, "OTF" or "CTF" => 0.5, _ => 0.1 }) * Math.Max(2, Speed) * Math.Max(1, Globe.Distance(Lat1, Lon1, Lat2, Lon2) / 1000);
}

/// <summary>A volcano. Weight follows how often it has erupted since 1800.</summary>
public sealed record Volcano(string Name, QuakeZone Zone, float Lat, float Lon, float Weight)
{
    public static readonly IReadOnlyList<Volcano> Earth = [.. Table.Read("volcanoes.csv").Select(r => new Volcano(r[1], QuakeZone.Earth.First(z => z.Name == r[0]),
        (float)Table.Number(r[2]), (float)Table.Number(r[3]), (float)Table.Number(r[4])))];
    /// <summary>By name, or the start or any part of one. Case does not matter. The name of a zone gives its busiest volcano.</summary>
    public static Volcano? Find(string name) => name.Length == 0 ? null :
        Earth.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Earth.FirstOrDefault(v => v.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase))
        ?? Earth.FirstOrDefault(v => v.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) ?? Earth.FirstOrDefault(v => v.Zone.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
}

public static class Globe
{
    const float Rad = MathF.PI / 180;
    /// <summary>Shortest way over the ground, m.</summary>
    public static float Distance(float lat1, float lon1, float lat2, float lon2)
    {
        float a = MathF.Sin((lat2 - lat1) * Rad / 2), b = MathF.Sin((lon2 - lon1) * Rad / 2);
        return 2 * Physics.EarthRadius * MathF.Asin(MathF.Min(1, MathF.Sqrt(a * a + MathF.Cos(lat1 * Rad) * MathF.Cos(lat2 * Rad) * b * b)));
    }
    /// <summary>Compass direction in which that way starts, radians from north.</summary>
    public static float Bearing(float lat1, float lon1, float lat2, float lon2)
    {
        float d = (lon2 - lon1) * Rad;
        return MathF.Atan2(MathF.Sin(d) * MathF.Cos(lat2 * Rad), MathF.Cos(lat1 * Rad) * MathF.Sin(lat2 * Rad) - MathF.Sin(lat1 * Rad) * MathF.Cos(lat2 * Rad) * MathF.Cos(d));
    }
    public static float Wrap(float lon) => ((lon + 180) % 360 + 360) % 360 - 180;
}

static class Table
{
    public static IEnumerable<string[]> Read(string name)
    {
        using var r = new StreamReader(typeof(Table).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException($"{name} is missing from the build."));
        r.ReadLine();
        while (r.ReadLine() is { } line) if (line.Length > 0) yield return line.Split(',');
    }
    public static double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
