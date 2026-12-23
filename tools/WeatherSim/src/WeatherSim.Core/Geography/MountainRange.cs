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
        // India. The Palghat gap (10.8 N) is left open; the monsoon really does blow through it.
        new("Western Ghats", 110, 300, (21, 74), (15, 74.6f), (12, 75.8f), (8.5f, 77.2f))
        {
            Ridge = [(21, 73.9f, 900), (19.5f, 73.6f, 1150), (17.5f, 73.8f, 1100), (15.5f, 74.2f, 850), (14, 74.8f, 800), (13.2f, 75.2f, 1300), (12.2f, 75.8f, 1200), (11.3f, 76.5f, 2000), (11.0f, 76.6f, 400)],
        },
        new("Cardamom Hills", 80, 300, (10.5f, 77), (8.4f, 77.3f)) { Ridge = [(10.4f, 77, 1500), (10.0f, 77.1f, 1900), (9.3f, 77.2f, 1200), (8.5f, 77.3f, 900)] },
        new("Eastern Ghats", 110, 300, (20.5f, 84.5f), (18, 82.5f), (15.5f, 79), (13.5f, 78.8f), (11.5f, 78.2f)),
        new("Satpura", 90, 350, (21.6f, 74), (22, 77), (22.3f, 80.5f)),
        new("Vindhya", 80, 350, (22.4f, 74), (23.2f, 78), (24.2f, 81.5f)),
        new("Aravalli", 80, 350, (24.3f, 72.7f), (25.8f, 74), (27.5f, 76)),
        new("Garo and Khasi Hills", 80, 300, (25.5f, 90), (25.5f, 92.5f)) { Ridge = [(25.4f, 90.2f, 900), (25.41f, 91.5f, 1600), (25.42f, 92.5f, 1300)] },
        new("Sulaiman and Kirthar", 170, 500, (25.5f, 66.8f), (28.5f, 67), (30.5f, 69.3f), (33, 69.8f)),
        new("Hindu Kush and Karakoram", 260, 1000, (33.5f, 67), (35.5f, 70.5f), (36, 75)),
        new("Sri Lankan Highlands", 60, 400, (7.4f, 80.8f), (6.7f, 80.8f)),
        // Other ranges that matter for wind and rain
        new("Hejaz, Asir and Yemen", 180, 800, (28, 35.5f), (21, 40.5f), (17.5f, 43), (13.8f, 45)),
        new("Hajar Mountains", 90, 400, (25.5f, 56.2f), (22.8f, 58.7f)),
        new("Madagascar Highlands", 140, 600, (-14.5f, 49), (-19, 47), (-23.5f, 46.8f)),
        new("Barisan Mountains", 90, 400, (5, 96), (0, 100), (-5.3f, 104)),
        new("Borneo Highlands", 170, 400, (6, 116.5f), (3.5f, 115.5f), (0.5f, 113)),
        new("Philippine Cordillera", 90, 400, (18, 121), (16, 120.8f)),
        new("Taiwan", 70, 500, (25, 121.5f), (22.7f, 120.8f)),
        new("Cameroon Highlands", 140, 600, (4, 9.3f), (7, 11), (10, 13.5f)),
        new("Guiana Highlands", 230, 500, (5, -61), (3, -64)),
        new("Apennines", 80, 400, (44.3f, 9.5f), (42.3f, 13.5f), (39.3f, 16.4f)),
        new("Dinaric Alps", 90, 500, (45.4f, 15), (43, 18.5f), (41.5f, 20)),
        new("Scottish Highlands", 80, 300, (57.8f, -5), (56.5f, -4.5f)),
        new("Hoggar and Tibesti", 200, 800, (23.3f, 5.8f), (23, 9), (21, 17.5f)),
        new("Namib and Angolan Escarpment", 130, 900, (-12, 14.5f), (-17, 14), (-23.5f, 16.5f)),
        new("Greater Khingan", 120, 700, (41, 116.5f), (45, 119), (50, 122)),
        new("Iceland", 170, 500, (64.5f, -21), (64.6f, -16)),
        new("Arakan and Indochina Ranges", 230, 400, (27, 95), (22, 94), (20, 99), (16, 107)),
        new("Yunnan and South China Highlands", 380, 700, (30, 103), (25.5f, 103), (25, 108)),
        new("Japanese Alps", 130, 250, (34, 133), (36, 138), (40, 140.5f), (43.5f, 143)),
        new("New Guinea Highlands", 170, 500, (-4, 137), (-6, 145), (-9, 148)),
        new("Great Dividing Range", 170, 300, (-17, 145), (-25, 149), (-31, 151.5f), (-36.8f, 148)),
        new("Southern Alps", 130, 250, (-45.5f, 167.5f), (-42.5f, 172)),
        new("Brazilian Highlands", 380, 600, (-22, -46), (-18, -43)),
    ];
}
