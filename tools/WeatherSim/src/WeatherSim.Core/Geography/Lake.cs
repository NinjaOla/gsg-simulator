namespace WeatherSim.Geography;

/// <summary>
/// A lake big enough to show on the 50 km subcells. Outlines are typed in by hand and approximate.
/// Lakes trade heat and water with the air like the sea does, but have no currents, and freeze at 0 C instead of -1.8 C.
/// </summary>
public sealed record Lake(string Name, float Surface, float Depth, (float Lat, float Lon)[] Shore)
{
    public bool Contains(float lat, float lon) => Outline.Contains(Shore, lat, lon);
}
