using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using NetTopologySuite.Operation.Overlay;
using NetTopologySuite.Operation.OverlayNG;
using NetTopologySuite.Triangulate.Polygon;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Graphics;
using Stride.Rendering;
using Buffer = Stride.Graphics.Buffer;

namespace SimEngine.Game.Ui.Stride;

/// <summary>Physical land owns the silhouette. The texture only supplies surface colour.</summary>
internal sealed class GlobeLand : IDisposable
{
    private readonly List<Buffer> _vertices = [];
    private readonly List<Texture> _textures = [];
    private readonly ModelComponent _surface;
    private readonly ModelComponent _land;
    public MaterialInstance SurfaceMaterial => _land.Model.Materials[0];

    public GlobeLand(GraphicsDevice device, Entity globe, string path, float radius, PopulationSurface? population = null)
        : this(device, globe, new GeoJsonReader().Read<Geometry>(File.ReadAllText(path)), radius, null, population) { }

    internal GlobeLand(GraphicsDevice device, Entity globe, Geometry geometry, float radius, Color? fill,
        PopulationSurface? population = null)
    {
        _surface = globe.Get<ModelComponent>();
        var sphere = new BoundingSphere(Vector3.Zero, radius);
        var box = BoundingBox.FromSphere(sphere);
        var model = new Model { BoundingSphere = sphere, BoundingBox = box };
        var pages = Tessellate(geometry, radius, population);
        for (var page = 0; page < pages.Length; page++)
        {
            if (pages[page].Count == 0) continue;
            var buffer = Buffer.New(device, pages[page].ToArray(), BufferFlags.VertexBuffer);
            _vertices.Add(buffer);
            var draw = new MeshDraw
            {
                PrimitiveType = PrimitiveType.TriangleList,
                VertexBuffers = [new VertexBufferBinding(buffer, VertexPositionNormalTexture.Layout, pages[page].Count)],
                DrawCount = pages[page].Count,
            };
            var texture = population?.CreateTexture(device, page) ??
                Texture.New2D(device, 1, 1, PixelFormat.R8G8B8A8_UNorm_SRgb, new[] { fill ?? GlobeSurface.PlainLand });
            _textures.Add(texture);
            model.Add(new MaterialInstance { Material = GlobeSurface.CreateMaterial(device, texture, lit: false, cells: population != null) });
            model.Add(new Mesh { Draw = draw, MaterialIndex = _textures.Count - 1, BoundingSphere = sphere, BoundingBox = box });
        }
        _land = new ModelComponent(model);
        globe.AddChild(new Entity(population != null ? "Population" : fill.HasValue ? "UrbanArea" : "PhysicalLand") { _land });
    }

    public static Texture CreateShadedTexture(GraphicsDevice device)
    {
        const int height = 32 * 180;
        var pixels = new Color[height];
        for (var y = 0; y < height; y++)
            pixels[y] = GlobeSurface.LandTint(MathF.Abs(90 - (y + 0.5f) / 32));
        return Texture.New2D(device, 1, height, PixelFormat.R8G8B8A8_UNorm_SRgb, pixels);
    }

    // Climate and weather maps replace the entire globe material.
    public void Update(bool visible = true) => _land.Enabled = visible && !_surface.Materials.ContainsKey(0);

    private static List<VertexPositionNormalTexture>[] Tessellate(Geometry geometry, float radius, PopulationSurface? population)
    {
        var pages = Enumerable.Range(0, population?.Pages ?? 1).Select(_ => new List<VertexPositionNormalTexture>()).ToArray();
        Split(geometry);
        return pages;

        void Split(Geometry shape)
        {
            if (shape.IsEmpty) return;
            if (shape is GeometryCollection collection)
            {
                foreach (var part in collection.Geometries) Split(part);
                return;
            }
            if (shape is not Polygon polygon) return;

            // Bound each triangle to a one-degree tile so chords cannot cut through
            // the ocean sphere. Clip before triangulation to preserve islands and holes.
            var bounds = polygon.EnvelopeInternal;
            var west = (int)Math.Floor(bounds.MinX);
            var south = (int)Math.Floor(bounds.MinY);
            var width = Math.Ceiling(bounds.MaxX) - west;
            var height = Math.Ceiling(bounds.MaxY) - south;
            if (width > 1 && width >= height)
            {
                var x = west + Math.Floor(width / 2);
                Clip(new Envelope(west, x, south, south + height));
                Clip(new Envelope(x, west + width, south, south + height));
                return;
            }
            if (height > 1)
            {
                var y = south + Math.Floor(height / 2);
                Clip(new Envelope(west, west + width, south, y));
                Clip(new Envelope(west, west + width, y, south + height));
                return;
            }

            var vertices = pages[population?.Page(west, south) ?? 0];
            foreach (var triangle in new PolygonTriangulator(polygon).GetTriangles())
            {
                for (var i = 0; i < 3; i++)
                {
                    var point = triangle.GetCoordinate(i);
                    var normal = GeoProjection.ToUnitSphere((float)point.X, (float)point.Y);
                    var uv = population?.Uv(point.X, point.Y, west, south) ??
                        new Vector2((float)(point.X - west), (float)((90 - point.Y) / 180));
                    vertices.Add(new(normal * radius, normal, uv));
                }
            }

            void Clip(Envelope tile) =>
                Split(OverlayNGRobust.Overlay(polygon, polygon.Factory.ToGeometry(tile), SpatialFunction.Intersection));
        }
    }

    public void Dispose()
    {
        _land.Entity.Transform.Parent = null;
        foreach (var buffer in _vertices) buffer.Dispose();
        foreach (var texture in _textures) texture.Dispose();
    }
}
