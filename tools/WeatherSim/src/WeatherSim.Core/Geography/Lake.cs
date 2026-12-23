namespace WeatherSim.Geography;

/// <summary>
/// A lake big enough to show on the 50 km subcells. Outlines are typed in by hand and approximate; surface heights and
/// mean depths are the usual reference values. The Aral Sea is left out because it has mostly dried up.
/// Lakes trade heat and water with the air like the sea does, but have no currents, and freeze at 0 C instead of -1.8 C.
/// </summary>
public sealed record Lake(string Name, float Surface, float Depth, (float Lat, float Lon)[] Shore)
{
    public bool Contains(float lat, float lon)
    {
        bool inside = false;
        for (int a = 0, b = Shore.Length - 1; a < Shore.Length; b = a++)
        {
            var (p, q) = (Shore[a], Shore[b]);
            if (p.Lat > lat != q.Lat > lat && lon < (q.Lon - p.Lon) * (lat - p.Lat) / (q.Lat - p.Lat) + p.Lon) inside = !inside;
        }
        return inside;
    }

    public static readonly Lake[] Earth =
    [
        new("Caspian Sea", 1, 210, [(47, 49.5f), (47, 52.8f), (45.3f, 53), (44.6f, 51), (43.2f, 51.3f), (42, 52.5f), (41, 52.9f), (39.5f, 53.2f), (37, 54), (36.7f, 51.5f), (37.4f, 49.4f), (39, 49), (40.3f, 50.2f), (41.5f, 48.8f), (43, 47.6f), (44.7f, 47), (46, 48.2f)]),
        new("Lake Superior", 183, 147, [(46.5f, -92), (47.9f, -89.5f), (48.8f, -88), (48.7f, -86.3f), (47.9f, -84.9f), (46.6f, -84.7f), (46.5f, -87.4f), (47.3f, -88)]),
        new("Lake Michigan", 176, 85, [(41.6f, -87.5f), (43, -87.9f), (44.8f, -87.4f), (45.9f, -86), (45.9f, -85), (44.7f, -86.2f), (43, -86.3f), (41.9f, -86.6f)]),
        new("Lake Huron", 176, 59, [(43, -82.4f), (44, -83), (45.2f, -83.4f), (45.9f, -84.4f), (46.2f, -83), (45.9f, -81), (44.8f, -80.1f), (44.6f, -81.3f), (43.5f, -81.7f)]),
        new("Lake Erie", 174, 19, [(41.4f, -83.3f), (42.2f, -83), (42.7f, -81), (42.9f, -78.9f), (42.3f, -79.7f), (41.4f, -82)]),
        new("Lake Ontario", 75, 86, [(43.2f, -79.8f), (43.9f, -79), (44.1f, -76.5f), (43.4f, -76.2f), (43.2f, -78.5f)]),
        new("Lake Victoria", 1134, 40, [(0.3f, 32.2f), (0.4f, 33.6f), (-0.5f, 34.3f), (-1.5f, 33.9f), (-2.5f, 33.2f), (-2.4f, 32.2f), (-1.2f, 31.7f)]),
        new("Lake Tanganyika", 773, 570, [(-3.3f, 29.2f), (-3.5f, 29.6f), (-5.9f, 29.95f), (-8.7f, 31.2f), (-8.7f, 30.7f), (-6, 29.3f)]),
        new("Lake Malawi", 474, 292, [(-9.5f, 33.9f), (-9.6f, 34.3f), (-12, 35), (-14.3f, 35.2f), (-14.2f, 34.6f), (-11.5f, 34.2f)]),
        new("Lake Baikal", 456, 744, [(51.4f, 103.8f), (52.4f, 107), (54.2f, 109.2f), (55.8f, 110), (55.6f, 109.2f), (53.5f, 107.6f), (52, 105.4f), (51.8f, 103.8f)]),
        new("Great Bear Lake", 186, 72, [(65, -123.5f), (66.8f, -123), (67, -119), (65.9f, -117.8f), (65.2f, -120.5f)]),
        new("Great Slave Lake", 156, 60, [(60.9f, -116.5f), (61.7f, -116.5f), (62.9f, -110), (62.1f, -110.5f), (61.1f, -113.8f)]),
        new("Lake Winnipeg", 217, 12, [(50.4f, -96.8f), (51.5f, -97.2f), (53.8f, -99.2f), (53.8f, -97.8f), (52.2f, -96.8f), (50.5f, -96.2f)]),
        new("Lake Ladoga", 5, 51, [(59.9f, 30.9f), (61.3f, 29.9f), (61.7f, 31.5f), (60.9f, 32.9f), (60, 32.2f)]),
        new("Lake Onega", 33, 30, [(60.9f, 35), (62.4f, 34.5f), (62.4f, 35.6f), (61, 36.3f)]),
        new("Lake Balkhash", 342, 12, [(45.2f, 73.6f), (46.8f, 74.2f), (46.9f, 78.9f), (46.3f, 79), (46.2f, 75.2f)]),
    ];
}
