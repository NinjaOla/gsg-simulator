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
    internal static readonly Color PlainLand = new(83, 117, 103);

    internal readonly record struct BackdropPixel(Color Tint, ThermalSurface Surface);

    public static Texture CreateTexture(GraphicsDevice device, GeoJsonProvinceIndex index, out BackdropPixel[] backdrop,
        EnvironmentMap? climate = null, bool oceanOnly = false, bool shaded = false)
    {
        const int stride = Width / WeatherOverlay.Width;
        backdrop = new BackdropPixel[WeatherOverlay.Width * WeatherOverlay.Height];
        // With a separate land mesh, only the weather backdrop needs rasterized
        // land. The open ocean colour varies with latitude alone.
        var textureWidth = oceanOnly && climate == null ? 1 : Width;
        var pixels = new Color[textureWidth * Height];
        var oceanTints = climate?.WeatherCells.Select(id =>
            ClimateTint(climate.Cell(id).ClimateAt(false, climate.Region(id).Months.AsSpan()), climate.ClimateZones)).ToArray();
        for (var y = 0; y < Height; y++)
        {
            var polar = MathF.Abs(2f * y / Height - 1f);
            var water = Color.Lerp(new Color(20, 91, 137), new Color(13, 45, 83), polar);
            pixels.AsSpan(y * textureWidth, textureWidth).Fill(water);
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
                ? ClimateTint(regionName, climate.ClimateZones) : (Color?)null;
            AddRing(polygon.Exterior);
            foreach (var hole in polygon.Holes)
            {
                AddRing(hole);
            }

            // Pair crossings across all rings so lakes remain open regardless of winding.
            foreach (var y in touched)
            {
                var crossings = rows[y];
                if (oceanOnly && y % stride != stride / 2)
                {
                    crossings.Clear();
                    continue;
                }
                crossings.Sort();
                var latitude = MathF.Abs(90f - (y + 0.5f) * 180f / Height);
                var land = LandTint(latitude);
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
                        if (!oceanOnly)
                            pixels[y * Width + wrapped] = tint ?? (shaded || climate != null ? land : PlainLand);
                        if (y % stride == stride / 2 && wrapped % stride == stride / 2)
                            backdrop[y / stride * WeatherOverlay.Width + wrapped / stride] = new(land, surface);
                    }
                }

                crossings.Clear();
            }

            touched.Clear();
        }

        return Texture.New2D(device, textureWidth, Height, PixelFormat.R8G8B8A8_UNorm_SRgb, pixels);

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

    internal static Color LandTint(float latitude)
    {
        var land = Color.Lerp(new Color(65, 137, 99), new Color(187, 179, 121),
            Math.Clamp(1f - MathF.Abs(latitude - 28f) / 23f, 0f, 1f));
        return Color.Lerp(land, new Color(210, 227, 222), Math.Clamp((latitude - 55f) / 22f, 0f, 1f));
    }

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

    internal static Color ParseColor(string hex)
    {
        var rgb = Convert.FromHexString(hex.AsSpan(1));
        return new Color(rgb[0], rgb[1], rgb[2]);
    }

    internal static Color ClimateTint(string region, IReadOnlyDictionary<string, ClimateZone>? zones) =>
        zones?.GetValueOrDefault(region)?.Color is { } color ? ParseColor(color) : region switch
        {
            // The only names on a planet without climate zones.
            "Ocean" => new(25, 77, 133),
            "Coast" => new(96, 150, 128),
            "Land" => new(78, 170, 105),
            _ => CustomTint(region),
        };

    private static Color CustomTint(string region)
    {
        // Unlike string.GetHashCode, keep user-defined classes the same color across launches.
        var hash = 0u;
        foreach (var ch in region) hash = unchecked(hash * 31 + ch);
        return new Color(80 + (int)(hash % 150), 90 + (int)(hash / 151 % 140), 95 + (int)(hash / 21101 % 135));
    }

    public static Material CreateMaterial(GraphicsDevice device, Texture texture, bool lit = true, bool cells = false)
    {
        var map = new ComputeTextureColor(texture);
        if (cells)
        {
            map.Filtering = TextureFilter.Point;
            map.AddressModeU = map.AddressModeV = TextureAddressMode.Clamp;
        }
        var descriptor = new MaterialDescriptor
        {
            Attributes =
            {
                Emissive = new MaterialEmissiveMapFeature { EmissiveMap = map },
            },
        };
        if (lit)
        {
            descriptor.Attributes.Diffuse = new MaterialDiffuseMapFeature(new ComputeTextureColor(texture));
            descriptor.Attributes.DiffuseModel = new MaterialDiffuseLambertModelFeature();
        }
        return Material.New(device, descriptor);
    }
}

// Change the base material, leaving the component's override slot for weather.
internal sealed class LandShading(GraphicsDevice device, MaterialInstance surface, Func<Texture> createTexture) : IDisposable
{
    private readonly Material _plain = surface.Material;
    private Texture? _texture;
    private Material? _shaded;

    public void Update(bool shaded)
    {
        if (shaded)
            _shaded ??= GlobeSurface.CreateMaterial(device, _texture = createTexture());
        surface.Material = shaded ? _shaded! : _plain;
    }

    public void Dispose() => _texture?.Dispose();
}
