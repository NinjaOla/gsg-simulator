namespace WeatherSim.Geography;

/// <summary>
/// A named mountain range: a spine drawn across the map plus a half-width. It claims every subcell near the spine
/// that is high enough. Actual heights come from elevation data; the range decides which cells act as a wall.
/// Switch one off and those cells are lowered to <see cref="PlainsHeight"/>.
/// </summary>
public sealed record MountainRange(string Name, float HalfWidthKm, float MinElevation, params (float Lat, float Lon)[] Spine)
{
    public const float PlainsHeight = 250f;

    /// <summary>1 = standing, 0 = flattened. Moves gradually when toggled so the air can adjust.</summary>
    public float Standing { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public int CellCount { get; set; }
    /// <summary>
    /// Optional ridge line with typical crest heights (m), for steep, thin ranges that even the ridge data flattens. Approximate.
    /// </summary>
    public (float Lat, float Lon, float Height)[] Ridge { get; init; } = [];

    /// <summary>Crest height if the point lies on the ridge line, otherwise 0.</summary>
    public float RidgeAt(float lat, float lon)
    {
        float best = 0;
        for (int i = 0; i + 1 < Ridge.Length; i++)
        {
            var (a, b) = (Ridge[i], Ridge[i + 1]);
            if (DistanceKm(lat, lon, (a.Lat, a.Lon), (b.Lat, b.Lon)) > 30) continue;
            float t = Math.Clamp((lat - a.Lat) / (b.Lat - a.Lat), 0, 1);
            best = MathF.Max(best, a.Height + (b.Height - a.Height) * t);
        }
        return best;
    }

    public bool Contains(float lat, float lon)
    {
        for (int i = 0; i + 1 < Spine.Length; i++)
            if (DistanceKm(lat, lon, Spine[i], Spine[i + 1]) <= HalfWidthKm) return true;
        return false;
    }

    /// <summary>From the spine, in km on a planet of Earth's size.</summary>
    public float DistanceKm(float lat, float lon)
    {
        float nearest = float.MaxValue;
        for (int i = 0; i + 1 < Spine.Length; i++) nearest = MathF.Min(nearest, DistanceKm(lat, lon, Spine[i], Spine[i + 1]));
        return nearest;
    }

    static float DistanceKm(float lat, float lon, (float Lat, float Lon) a, (float Lat, float Lon) b)
    {
        // Flat-map distance around the point; accurate enough at mountain-range scale.
        float k = 111.2f, c = k * MathF.Cos(lat * MathF.PI / 180);
        float ax = Wrap(a.Lon - lon) * c, ay = (a.Lat - lat) * k, bx = ax + Wrap(b.Lon - a.Lon) * c, by = (b.Lat - lat) * k;
        float dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
        float t = len2 == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / len2, 0, 1);
        float px = ax + t * dx, py = ay + t * dy;
        return MathF.Sqrt(px * px + py * py);
    }

    static float Wrap(float d) => d > 180 ? d - 360 : d < -180 ? d + 360 : d;
}
