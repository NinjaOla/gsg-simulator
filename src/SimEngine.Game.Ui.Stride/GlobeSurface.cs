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

    public static Texture CreateTexture(GraphicsDevice device, GeoJsonProvinceIndex index)
    {
        var pixels = new Color[Width * Height];
        for (var y = 0; y < Height; y++)
        {
            var polar = MathF.Abs(2f * y / Height - 1f);
            var water = Color.Lerp(new Color(20, 91, 137), new Color(13, 45, 83), polar);
            pixels.AsSpan(y * Width, Width).Fill(water);
        }

        var rows = new List<float>[Height];
        var touched = new List<int>();
        foreach (var polygon in index.Polygons)
        {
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
                for (var i = 1; i < crossings.Count; i += 2)
                {
                    var start = (int)MathF.Ceiling(crossings[i - 1] - 0.5f);
                    var end = (int)MathF.Ceiling(crossings[i] - 0.5f);
                    for (var x = start; x < end; x++)
                    {
                        // Stride's sphere starts U at Greenwich, increasing eastward.
                        pixels[y * Width + (x % Width + Width) % Width] = land;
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
