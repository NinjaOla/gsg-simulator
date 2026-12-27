using static WeatherSim.Grid.SphereGrid;

namespace WeatherSim.Geography;

/// <summary>
/// A stretch of plate edge or a volcanic area with its own chances. Edit quake-zones.csv to change them.
/// Percentages are per day: of a quake of magnitude 6 or more at sea, and of an eruption of size 2 or more.
/// </summary>
public sealed record QuakeZone(string Name, bool RingOfFire, double QuakePercent, float LargestQuake, double EruptionPercent, int LargestEruption, float South, float North, float West, float East)
{
    public bool Contains(float lat, float lon) => lat >= South && lat <= North && (lon >= West && lon <= East || lon + 360 <= East || lon - 360 >= West);

    public IReadOnlyList<PlateEdge> Edges { get; internal set; } = [];
    public IReadOnlyList<Volcano> Volcanoes { get; internal set; } = [];
}

/// <summary>A piece of plate edge, about 45 km long (Bird 2003). Speed is how fast the plates move against each other, mm a year.</summary>
public sealed record PlateEdge(float Lat1, float Lon1, float Lat2, float Lon2, string Kind, float Speed)
{
    public QuakeZone? Zone { get; internal init; }
    /// <summary>One plate is pushed under or against the other. Only this lifts enough water for a real tsunami.</summary>
    public bool Collides => Kind is "SUB" or "OCB" or "CCB";
    public bool Slides => Kind is "OTF" or "CTF";
    /// <summary>Largest quake this kind of edge can hold: spreading ridges are too warm and thin for big ones.</summary>
    public float Largest => Collides ? 10 : Slides ? 8 : 7;
    /// <summary>Its share of the quakes in its zone, before normalising.</summary>
    public double Weight => (Kind switch { "SUB" => 3, "OCB" => 2, "CCB" => 1, "OTF" or "CTF" => 0.5, _ => 0.1 }) * Math.Max(2, Speed) * Math.Max(1, Globe.Distance(Lat1, Lon1, Lat2, Lon2) / 1000);
}

/// <summary>A volcano. Weight follows how often it has erupted since 1800.</summary>
public sealed record Volcano(string Name, QuakeZone Zone, float Lat, float Lon, float Weight);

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
