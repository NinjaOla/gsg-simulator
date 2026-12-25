namespace WeatherSim.Maps;

public readonly record struct MapColor(byte R, byte G, byte B, byte A = 255)
{
    internal static MapColor Hex(string h, float alpha = 1) => new(Convert.ToByte(h[1..3], 16), Convert.ToByte(h[3..5], 16), Convert.ToByte(h[5..7], 16), (byte)MathF.Round(alpha * 255));
    /// <summary>This colour on top of an opaque one.</summary>
    public MapColor Over(MapColor below)
    {
        int a = A; byte Mix(byte t, byte b) => (byte)((t * a + b * (255 - a) + 127) / 255);
        return new(Mix(R, below.R), Mix(G, below.G), Mix(B, below.B));
    }
}

/// <summary>
/// The maps the viewer can show, with their colours: the same names, ramps and ticks as LAYERS in the browser's app.js. Change both.
/// A ramp is a list of (value, colour, opacity); amounts run light to dark, temperature turns around freezing.
/// </summary>
public sealed class MapLayer
{
    public required string Id { get; init; }
    public required string Group { get; init; }
    public required string Name { get; init; }
    public string Title { get => field ?? (Unit == "" ? Name : $"{Name}, {Unit}"); init; }
    public string Unit { get; init; } = "";
    public int Digits { get; init; } = 1;
    /// <summary>From the value in a frame to the number shown.</summary>
    public float Factor { get; init; } = 1;
    /// <summary>A map of the sea, the ground or the climate. It changes slowly, so night, pressure lines and storms are not drawn on it.</summary>
    public bool Slow { get; init; }
    public (float Value, string Color, float Opacity)[] Ramp { get; init; } = [];
    public float[] Ticks { get; init; } = [];
    /// <summary>Named colours instead of a scale.</summary>
    public (string Color, string Text)[] Keys { get; init; } = [];
    Func<float, float> Warp { get; init; } = x => x;

    const int Steps = 1024;
    MapColor[] Table => field ??= Build();
    float Low => Warp(Ramp[0].Value);
    float High => Warp(Ramp[^1].Value);

    MapColor[] Build()
    {
        var table = new MapColor[Steps];
        for (int k = 0; k < Steps; k++)
        {
            float v = Low + (High - Low) * k / (Steps - 1); int i = 0;
            while (i < Ramp.Length - 2 && v > Warp(Ramp[i + 1].Value)) i++;
            var (a, b) = (Ramp[i], Ramp[i + 1]); float t = Math.Clamp((v - Warp(a.Value)) / (Warp(b.Value) - Warp(a.Value)), 0, 1);
            MapColor p = MapColor.Hex(a.Color), q = MapColor.Hex(b.Color); byte Mix(byte x, byte y) => (byte)(x + (y - x) * t);
            table[k] = new(Mix(p.R, q.R), Mix(p.G, q.G), Mix(p.B, q.B), (byte)(255 * (a.Opacity + (b.Opacity - a.Opacity) * t)));
        }
        return table;
    }

    /// <summary>Where a value sits on the scale, 0 to 1.</summary>
    public float Position(float value) => Math.Clamp((Warp(value) - Low) / (High - Low), 0, 1);
    public MapColor Color(float value) => Table[(int)MathF.Round(Position(value) * (Steps - 1))];
    /// <summary>The colour at a point of the scale, 0 to 1, as drawn in a legend.</summary>
    public MapColor Scale(float position) => Table[(int)MathF.Round(Math.Clamp(position, 0, 1) * (Steps - 1))].Over(new(235, 235, 235));
    public string TickText(float tick) => ((Id == "rain" ? MathF.Abs(tick) : tick) * Factor).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    static float Root(float x) => MathF.Sign(x) * MathF.Sqrt(MathF.Abs(x));

    public static readonly MapLayer[] All =
    [
        new() { Id = "temperature", Group = "Air", Name = "Temperature", Unit = "°C", Ticks = [-40, -20, 0, 20, 40],
            Ramp = [(-60, "#221a4d", 1), (-40, "#1d4a8f", 1), (-20, "#5f97cc", 1), (-5, "#c3d9e9", 1), (0, "#eeeeee", 1), (8, "#f3cfb1", 1), (18, "#e39464", 1), (28, "#c24f35", 1), (45, "#6e1722", 1)] },
        new() { Id = "rain", Group = "Air", Name = "Rain and snow", Title = "Snow (violet) and rain (blue), mm per hour", Unit = "mm/h", Ticks = [-4, -1, 0, 1, 4, 10], Warp = Root,
            Ramp = [(-4, "#3d2a78", 1), (-1, "#7a62b8", 1), (-0.2f, "#b9abdc", 1), (-0.03f, "#e6e0f3", 0), (0, "#ffffff", 0), (0.03f, "#cfe1f1", 0), (0.3f, "#86b4dd", 1), (1.2f, "#3a7abd", 1), (4, "#164a8f", 1), (10, "#08234f", 1)] },
        new() { Id = "pressure", Group = "Air", Name = "Pressure", Title = "Sea-level pressure, hPa", Unit = "hPa", Digits = 0, Ticks = [970, 990, 1010, 1030, 1050],
            Ramp = [(970, "#1d4a8f", 1), (990, "#6fa3d3", 1), (1005, "#cbdde9", 1), (1012, "#eeeeee", 1), (1020, "#f1cdb2", 1), (1032, "#d9805a", 1), (1050, "#8f2f27", 1)] },
        new() { Id = "wind", Group = "Air", Name = "Wind", Title = "Wind in the lowest kilometre, m/s", Unit = "m/s", Ticks = [0, 5, 10, 20, 30],
            Ramp = [(0, "#f1f5f4", 1), (5, "#c0ddd6", 1), (10, "#7dbbb0", 1), (18, "#2f8a80", 1), (30, "#0c4a48", 1)] },
        new() { Id = "hurricane", Group = "Air", Name = "Hurricanes", Title = "Strongest wind, m/s. Dashed: where hurricanes can form", Unit = "m/s", Digits = 0, Ticks = [0, 17, 33, 50, 70],
            Ramp = [(0, "#f3f5f6", 1), (10, "#d3e0e6", 1), (17, "#a9c4d4", 1), (25, "#f0c987", 1), (33, "#e08a3c", 1), (50, "#b8382a", 1), (70, "#5c1238", 1)] },
        new() { Id = "cloud", Group = "Air", Name = "Cloud cover", Unit = "%", Factor = 100, Digits = 0, Ticks = [0, 0.5f, 1],
            Ramp = [(0, "#8fa3b2", 0), (0.2f, "#9fb0bd", 0.25f), (0.6f, "#d5dce1", 0.85f), (1, "#ffffff", 1)] },
        new() { Id = "sun", Group = "Sun", Name = "Sunlight at ground", Title = "Sunlight reaching the ground, W/m²", Unit = "W/m²", Digits = 0, Ticks = [0, 250, 500, 750, 1000],
            Ramp = [(0, "#26323d", 1), (150, "#6b6138", 1), (400, "#b8962f", 1), (700, "#ecc84a", 1), (1050, "#fff6c9", 1)] },
        new() { Id = "sea", Group = "Sea", Name = "Sea temperature", Unit = "°C", Slow = true, Ticks = [-2, 5, 14, 23, 32],
            Ramp = [(-2, "#1d4a8f", 1), (4, "#5f97cc", 1), (10, "#c3d9e9", 1), (14, "#eeeeee", 1), (19, "#f3cfb1", 1), (25, "#dd7f55", 1), (32, "#8a2424", 1)] },
        new() { Id = "current", Group = "Sea", Name = "Currents", Title = "Surface current, m/s", Unit = "m/s", Digits = 2, Slow = true, Ticks = [0, 0.2f, 0.4f, 0.6f, 0.8f],
            Ramp = [(0, "#eff4f3", 1), (0.08f, "#bcdcd5", 1), (0.2f, "#6fb3a8", 1), (0.4f, "#23817a", 1), (0.8f, "#083f40", 1)] },
        new() { Id = "ice", Group = "Land and ice", Name = "Snow and sea ice", Title = "Snow (mm of water) and sea ice", Unit = "mm", Digits = 0, Slow = true, Ticks = [0, 100, 200, 300],
            Ramp = [(0, "#7f8fd0", 0), (3, "#c9d0ee", 0.6f), (60, "#8d97d2", 1), (300, "#4a4f9c", 1)] },
        new() { Id = "height", Group = "Land and ice", Name = "Terrain", Title = "Height of the ground, m", Unit = "m", Digits = 0, Slow = true, Ticks = [0, 1000, 2500, 4000, 5500],
            Ramp = [(0, "#dfe8d6", 1), (300, "#bccb9f", 1), (1000, "#a59a66", 1), (2500, "#7d5d42", 1), (5500, "#3c2723", 1)] },
        new() { Id = "quake", Group = "Below ground", Name = "Quakes and tsunamis", Title = "Tsunami height, m: open sea and coasts (dots)", Unit = "m", Slow = true, Ticks = [0, 1, 3, 10, 30], Warp = Root,
            Ramp = [(0, "#ffffff", 0), (0.02f, "#e3eef0", 0.5f), (0.3f, "#a9d0cf", 1), (1, "#e9c46a", 1), (3, "#e07b39", 1), (10, "#b02a2a", 1), (30, "#4a0d2e", 1)] },
        new() { Id = "ash", Group = "Below ground", Name = "Volcanic ash", Title = "Sunlight taken away by ash, %", Unit = "%", Digits = 0, Ticks = [0, 20, 40, 60, 80, 100],
            Ramp = [(0, "#8a7f78", 0), (2, "#b5aaa2", 0.5f), (15, "#8a7f78", 1), (40, "#5a504b", 1), (100, "#1e1816", 1)] },
        new() { Id = "monsoon", Group = "Findings", Name = "Monsoons", Slow = true, Keys = [("#a8322d", "Monsoon: wet summer and the wind turns round"), ("#d99a2b", "Wet summer, dry winter only")],
            Ramp = [(0, "#ffffff", 0), (0.9f, "#ffffff", 0), (1, "#d99a2b", 1), (1.9f, "#d99a2b", 1), (2, "#a8322d", 1)] },
    ];

    public static MapLayer? Find(string id) => Array.Find(All, l => l.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    /// <summary>By id, or by the start of the id or name. Null if none or more than one fits.</summary>
    public static MapLayer? Search(string text)
    {
        if (Find(text) is { } exact) return exact;
        var some = All.Where(l => text != "" && (l.Id.StartsWith(text, StringComparison.OrdinalIgnoreCase) || l.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase))).ToList();
        return some.Count == 1 ? some[0] : null;
    }
}
