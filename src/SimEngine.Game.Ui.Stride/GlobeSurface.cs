using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Rendering;
using Stride.Rendering.Materials;
using Stride.Rendering.Materials.ComputeColors;

namespace SimEngine.Game.Ui.Stride;

internal static class GlobeSurface
{
    private const int Width = 4096;
    private const int Height = Width / 2;

    internal readonly record struct BackdropPixel(Color Tint, ThermalSurface Surface);

    public static Texture CreateTexture(GraphicsDevice device, GeoJsonProvinceIndex index, out BackdropPixel[] backdrop,
        EnvironmentMap? climate = null)
    {
        const int stride = Width / WeatherOverlay.Width;
        backdrop = new BackdropPixel[WeatherOverlay.Width * WeatherOverlay.Height];
        var pixels = new Color[Width * Height];
        if (climate is { Planetary: true })
        {
            var edges = climate.Crossings.Select(e => (Math.Min(e.A, e.B), Math.Max(e.A, e.B))).ToHashSet();
            var above = new uint[Width / stride];
            for (var y = 0; y < Height; y += stride)
            {
                var lat = 90 - (y + stride / 2d) * 180 / Height;
                uint At(int x) => climate.WeatherCells[climate.WeatherCellIndex((x + stride / 2d) * 360 / Width, lat)];
                var left = At(Width - stride);
                for (var x = 0; x < Width; x += stride)
                {
                    var id = At(x);
                    var top = above[x / stride];
                    var tint = PhysicalTint(climate.Cell(id).Physical!);
                    if (left != id && edges.Contains((Math.Min(left, id), Math.Max(left, id))) ||
                        y > 0 && top != id && edges.Contains((Math.Min(top, id), Math.Max(top, id)))) tint = Color.Gold;
                    else if (left != id || y > 0 && top != id) tint = Color.Lerp(tint, Color.Black, 0.22f);
                    for (var row = 0; row < stride; row++) pixels.AsSpan((y + row) * Width + x, stride).Fill(tint);
                    above[x / stride] = left = id;
                }
            }
            return Texture.New2D(device, Width, Height, PixelFormat.R8G8B8A8_UNorm_SRgb, pixels);
        }
        // Draw the water beneath every v1 cell, then clip land colours to province polygons.
        var oceanTints = climate?.WeatherCells.Select(id =>
            ClimateTint(climate.Cell(id).ClimateAt(false, climate.Region(id).Months.AsSpan()))).ToArray();
        for (var y = 0; y < Height; y++)
        {
            var polar = MathF.Abs(2f * y / Height - 1f);
            var water = Color.Lerp(new Color(20, 91, 137), new Color(13, 45, 83), polar);
            pixels.AsSpan(y * Width, Width).Fill(water);
            if (climate != null)
            {
                var lat = 90 - (y + 0.5) * 180 / Height;
                for (var x = 0; x < Width; x += stride)
                {
                    var cell = climate.WeatherCellIndex((x + stride / 2.0) * 360 / Width, lat);
                    pixels.AsSpan(y * Width + x, stride).Fill(oceanTints![cell]);
                }
            }
            if (y % stride == stride / 2)
                backdrop.AsSpan(y / stride * WeatherOverlay.Width, WeatherOverlay.Width).Fill(new(water, ThermalSurface.Ocean));
        }

        var rows = new List<float>[Height];
        var touched = new List<int>();
        foreach (var (id, polygon) in index.Polygons)
        {
            var tint = climate != null && climate.ProvinceRegions.TryGetValue(uint.Parse(id, System.Globalization.CultureInfo.InvariantCulture), out var regionName)
                ? ClimateTint(regionName) : (Color?)null;
            AddRing(polygon.Exterior);
            foreach (var hole in polygon.Holes)
            {
                AddRing(hole);
            }

            // Pair crossings across all rings so lakes remain open regardless of winding.
            foreach (var y in touched)
            {
                var crossings = rows[y];
                crossings.Sort();
                var latitude = MathF.Abs(90f - (y + 0.5f) * 180f / Height);
                var land = Color.Lerp(new Color(65, 137, 99), new Color(187, 179, 121),
                    Math.Clamp(1f - MathF.Abs(latitude - 28f) / 23f, 0f, 1f));
                land = Color.Lerp(land, new Color(210, 227, 222), Math.Clamp((latitude - 55f) / 22f, 0f, 1f));
                // The preview has a land mask, not actual land-cover data. Mirror the illustrative latitude bands.
                var surface = latitude switch
                {
                    >= 18 and <= 35 => ThermalSurface.Desert,
                    < 12 or (>= 50 and < 65) => ThermalSurface.Forest,
                    _ => ThermalSurface.Grassland,
                };
                for (var i = 1; i < crossings.Count; i += 2)
                {
                    var start = (int)MathF.Ceiling(crossings[i - 1] - 0.5f);
                    var end = (int)MathF.Ceiling(crossings[i] - 0.5f);
                    for (var x = start; x < end; x++)
                    {
                        // Stride's sphere starts U at Greenwich, increasing eastward.
                        var wrapped = (x % Width + Width) % Width;
                        pixels[y * Width + wrapped] = tint ?? land;
                        if (y % stride == stride / 2 && wrapped % stride == stride / 2)
                            backdrop[y / stride * WeatherOverlay.Width + wrapped / stride] = new(land, surface);
                    }
                }

                crossings.Clear();
            }

            touched.Clear();
        }

        return Texture.New2D(device, Width, Height, PixelFormat.R8G8B8A8_UNorm_SRgb, pixels);

        void AddRing(Vector2[] ring)
        {
            var previous = ring[^1];
            foreach (var point in ring)
            {
                var a = (90f - previous.Y) * Height / 180f;
                var b = (90f - point.Y) * Height / 180f;
                var first = Math.Max(0, (int)MathF.Ceiling(Math.Min(a, b) - 0.5f));
                var last = Math.Min(Height, (int)MathF.Ceiling(Math.Max(a, b) - 0.5f));
                for (var y = first; y < last; y++)
                {
                    var row = rows[y] ??= [];
                    if (row.Count == 0)
                    {
                        touched.Add(y);
                    }

                    var t = (y + 0.5f - a) / (b - a);
                    row.Add((previous.X + t * (point.X - previous.X)) * Width / 360f);
                }

                previous = point;
            }
        }
    }

    internal static Color PhysicalTint(PhysicalSurface surface) =>
        Color.Lerp(new(25, 77, 133), Color.Lerp(new(78, 170, 105), new(230, 174, 110),
            Math.Min(1, surface.ElevationM / 2000f)), surface.LandFractionE6 / 1_000_000f);

    public static Texture CreateRockyTexture(GraphicsDevice device, BodyLook look)
    {
        const int width = 1024;
        const int height = width / 2;
        var pixels = new Color[width * height];
        var random = new System.Random(look.Seed);
        var low = ParseColor(look.Low);
        var high = ParseColor(look.High);
        Color? polarCap = look.PolarCap is { } cap ? ParseColor(cap) : null;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = GeoProjection.ToUnitSphere(x * 360f / width, 90f - y * 180f / height);
                var relief = MathF.Sin(8 * p.X + 3 * MathF.Sin(6 * p.Z)) *
                    MathF.Cos(10 * p.Y + 2 * MathF.Sin(9 * p.X)) + 0.4f * MathF.Sin(34 * (p.Z + p.Y * p.X));
                var color = Color.Lerp(low, high, 0.4f + 0.25f * relief + 0.2f * random.NextSingle());
                if (polarCap is { } ice)
                    color = Color.Lerp(color, ice,
                        Math.Clamp((MathF.Abs(p.Y) + 0.008f * relief - 0.965f) * 36f, 0f, 1f));
                pixels[y * width + x] = color;
            }
        }

        // Wrap crater rims across the texture seam and compensate for polar stretching.
        for (var i = 0; i < look.Craters; i++)
        {
            var cx = random.Next(width);
            var cy = random.Next(24, height - 24);
            var scale = MathF.Sin(MathF.PI * cy / height);
            var radius = 2 + 20 * MathF.Pow(random.NextSingle(), 6);
            var span = (int)MathF.Ceiling(radius / scale);
            for (var dy = -(int)radius; dy <= radius; dy++)
            {
                for (var dx = -span; dx <= span; dx++)
                {
                    var r2 = (dx * dx * scale * scale + dy * dy) / (radius * radius);
                    if (r2 > 1)
                        continue;
                    ref var pixel = ref pixels[(cy + dy) * width + (cx + dx + width) % width];
                    pixel = Color.Lerp(pixel, r2 > 0.75f ? high : low, 0.35f);
                }
            }
        }
        return Texture.New2D(device, width, height, PixelFormat.R8G8B8A8_UNorm_SRgb, pixels);
    }

    private static Color ParseColor(string hex)
    {
        var rgb = Convert.FromHexString(hex.AsSpan(1));
        return new Color(rgb[0], rgb[1], rgb[2]);
    }

    internal static Color ClimateTint(string region) => region switch
    {
        "Polar ocean" => new(115, 168, 206),
        "Temperate ocean" => new(33, 78, 143),
        "Tropical ocean" => new(12, 125, 167),
        "Monsoon ocean" => new(45, 66, 127),
        "Ice cap" => new(237, 246, 255),
        "Tundra" => new(173, 184, 209),
        "Subarctic" => new(104, 145, 163),
        "Continental" => new(158, 181, 124),
        "Oceanic" => new(75, 165, 152),
        "Mediterranean" => new(215, 183, 111),
        "Humid subtropical" => new(131, 191, 91),
        "Dry winter" => new(181, 198, 74),
        "Desert" => new(227, 149, 80),
        "Steppe" => new(226, 204, 135),
        "Tropical savanna" => new(99, 151, 66),
        "Tropical monsoon" => new(38, 146, 91),
        "Tropical rainforest" => new(21, 100, 71),
        _ => CustomTint(region),
    };

    private static Color CustomTint(string region)
    {
        // Unlike string.GetHashCode, keep user-defined classes the same color across launches.
        var hash = 0u;
        foreach (var ch in region) hash = unchecked(hash * 31 + ch);
        return new Color(80 + (int)(hash % 150), 90 + (int)(hash / 151 % 140), 95 + (int)(hash / 21101 % 135));
    }

    public static Material CreateMaterial(GraphicsDevice device, Texture texture) =>
        Material.New(device, new MaterialDescriptor
        {
            Attributes =
            {
                Diffuse = new MaterialDiffuseMapFeature(new ComputeTextureColor(texture)),
                DiffuseModel = new MaterialDiffuseLambertModelFeature(),
                Emissive = new MaterialEmissiveMapFeature { EmissiveMap = new ComputeTextureColor(texture) },
            },
        });
}
