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

    public bool Contains(float lat, float lon)
    {
        for (int i = 0; i + 1 < Spine.Length; i++)
            if (DistanceKm(lat, lon, Spine[i], Spine[i + 1]) <= HalfWidthKm) return true;
        return false;
    }

    static float DistanceKm(float lat, float lon, (float Lat, float Lon) a, (float Lat, float Lon) b)
    {
        // Flat-map distance around the point; accurate enough at mountain-range scale.
        float k = 111.2f, c = k * MathF.Cos(lat * MathF.PI / 180);
        float ax = Wrap(a.Lon - lon) * c, ay = (a.Lat - lat) * k, bx = Wrap(b.Lon - lon) * c, by = (b.Lat - lat) * k;
        float dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
        float t = len2 == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / len2, 0, 1);
        float px = ax + t * dx, py = ay + t * dy;
        return MathF.Sqrt(px * px + py * py);
    }

    static float Wrap(float d) => d > 180 ? d - 360 : d < -180 ? d + 360 : d;

    public static List<MountainRange> Earth() =>
    [
        new("Himalaya and Tibet", 520, 1500, (35, 72), (33, 80), (32, 88), (32, 96), (28, 100)),
        new("Scandinavian Mountains", 170, 250, (58.8f, 7), (61.5f, 8), (64, 13), (67, 16), (69.5f, 20)),
        new("Andes", 330, 700, (10, -73), (4, -76), (-5, -78), (-14, -72), (-20, -67.5f), (-30, -70), (-40, -71.5f), (-52, -73)),
        new("Rocky Mountains", 620, 900, (60, -130), (52, -119), (45, -113), (39, -109), (33, -108)),
        new("Coast Mountains and Alaska Range", 220, 400, (63, -151), (61, -142), (57, -132), (51, -125), (45, -122), (37, -119)),
        new("Sierra Madre", 260, 800, (31, -108), (25, -105), (19, -99), (15.5f, -91)),
        new("Appalachians", 150, 300, (34.5f, -84), (38, -80), (42, -75), (45, -71)),
        new("Greenland Ice Sheet", 620, 600, (62, -45), (70, -42), (78, -42)),
        new("Alps", 170, 500, (44.5f, 7), (46.3f, 9), (47, 13)),
        new("Pyrenees", 90, 400, (43, -1), (42.5f, 2)),
        new("Carpathians and Balkans", 170, 400, (49, 20), (47, 25), (45.5f, 25), (43, 22), (41, 21)),
        new("Atlas", 180, 600, (31, -7), (33, -3), (35, 3), (35.5f, 8)),
        new("Caucasus", 160, 600, (43.5f, 41), (42, 46)),
        new("Zagros and Iranian Plateau", 330, 700, (38, 44), (33, 49), (29, 54), (30, 60), (33, 66)),
        new("Anatolian Plateau", 230, 600, (38.5f, 31), (39, 40)),
        new("Urals", 120, 200, (52, 58), (60, 59.5f), (67, 64)),
        new("Tian Shan and Altai", 330, 900, (41, 72), (43, 84), (48, 90), (51, 98)),
        new("East Siberian Highlands", 380, 400, (56, 120), (62, 138), (66, 145), (65, 170)),
        new("Ethiopian Highlands", 380, 900, (14, 38.5f), (9, 39), (6, 37)),
        new("East African Highlands", 380, 900, (3, 36), (-3, 34), (-10, 34)),
        new("Drakensberg", 260, 900, (-24, 30), (-29, 28.5f), (-32, 26)),
        new("Western Ghats", 110, 300, (21, 74), (15, 75), (9.5f, 77)),
        new("Arakan and Indochina Ranges", 230, 400, (27, 95), (22, 94), (20, 99), (16, 107)),
        new("Yunnan and South China Highlands", 380, 700, (30, 103), (25.5f, 103), (25, 108)),
        new("Japanese Alps", 130, 250, (34, 133), (36, 138), (40, 140.5f), (43.5f, 143)),
        new("New Guinea Highlands", 170, 500, (-4, 137), (-6, 145), (-9, 148)),
        new("Great Dividing Range", 170, 300, (-17, 145), (-25, 149), (-31, 151.5f), (-36.8f, 148)),
        new("Southern Alps", 130, 250, (-45.5f, 167.5f), (-42.5f, 172)),
        new("Brazilian Highlands", 380, 600, (-22, -46), (-18, -43)),
    ];
}
