using System.Text.Json;
using SimEngine.Game.Packs;
using Stride.CommunityToolkit.Engine;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Graphics;
using Stride.Rendering;
using Buffer = Stride.Graphics.Buffer;

namespace SimEngine.Game.Ui.Stride;

/// <summary>Map symbols only. The land mask, not the ribbon width, determines the banks.</summary>
internal sealed class GlobeLines : IDisposable
{
    private readonly record struct Style(string Name, Color Color, float Lift, float Width, float MinZoom);
    private readonly List<Layer> _layers = [];
    private readonly ModelComponent _surface;
    public bool Visible { get; set; } = true;

    public GlobeLines(global::Stride.Engine.Game game, Entity globe, IReadOnlyList<GeoJsonFeature> features, float radius, bool roads)
    {
        _surface = globe.Get<ModelComponent>();
        var groups = new Dictionary<Style, List<(Vector3, Vector3)>>();
        foreach (var (path, feature) in features)
        {
            var geometry = feature.GetProperty("geometry");
            var properties = feature.GetProperty("properties");
            var points = geometry.GetProperty("coordinates");
            if (geometry.GetProperty("type").GetString() != "LineString" || points.GetArrayLength() < 2)
                throw new InvalidDataException($"{path}: expected a LineString with at least two points.");

            // Keep the downstream path connected in the data without painting over open water.
            if (!roads && properties.TryGetProperty("waterPolygon", out var water) && water.GetBoolean())
                continue;

            var style = roads ? properties.GetProperty("structure").GetString() switch
            {
                "normal" => new Style("Roads", new Color(248, 185, 82), 0.0007f, 2, 6),
                "bridge" => new Style("Bridges", new Color(255, 247, 208), 0.001f, 3, 6),
                "tunnel" => new Style("Tunnels", new Color(89, 62, 73), 0.0009f, 2, 6),
                "ferry" => new Style("CarFerries", new Color(99, 218, 233), 0.0008f, 2, 6),
                _ => throw new InvalidDataException($"{path}: unknown road structure."),
            } : new Style("Rivers", new Color(18, 94, 190), 0.0004f, 3, 4);
            if (!groups.TryGetValue(style, out var segments))
                groups.Add(style, segments = []);
            var start = Project(points[0]);
            foreach (var point in points.EnumerateArray().Skip(1))
            {
                var end = Project(point);
                if (start != end) segments.Add((start, end));
                start = end;
            }
        }

        foreach (var (style, segments) in groups)
            if (segments.Count > 0) _layers.Add(new Layer(game, globe, radius + style.Lift, segments, style));

        static Vector3 Project(JsonElement point) => GeoProjection.ToUnitSphere(point[0].GetSingle(), point[1].GetSingle());
    }

    public void Update(CommandList commands, GlobeOrbitCameraController orbit)
    {
        var visible = Visible && !orbit.InOverview && orbit.Target.IsHome && !_surface.Materials.ContainsKey(0);
        foreach (var layer in _layers)
            layer.Update(commands, visible ? orbit.Zoom : 0, orbit.UnitsPerPixel);
    }

    public void Dispose()
    {
        foreach (var layer in _layers) layer.Dispose();
    }

    private sealed class Layer : IDisposable
    {
        private readonly ModelComponent _model;
        private readonly Buffer _buffer;
        private readonly Vector3[] _vertices;
        private readonly List<(Vector3 Start, Vector3 End)> _segments;
        private readonly float _radius;
        private readonly Style _style;
        private float _pixel;

        public Layer(global::Stride.Engine.Game game, Entity globe, float radius,
            List<(Vector3, Vector3)> segments, Style style)
        {
            _radius = radius;
            _segments = segments;
            _style = style;
            _vertices = new Vector3[segments.Count * 6];
            _buffer = Buffer.New<Vector3>(game.GraphicsDevice, _vertices.Length, BufferFlags.VertexBuffer);
            var draw = new MeshDraw
            {
                PrimitiveType = PrimitiveType.TriangleList,
                VertexBuffers = [new VertexBufferBinding(_buffer, new VertexDeclaration(VertexElement.Position<Vector3>()), _vertices.Length)],
                DrawCount = _vertices.Length,
            };
            var sphere = new BoundingSphere(Vector3.Zero, radius);
            var box = BoundingBox.FromSphere(sphere);
            var model = new Model { BoundingSphere = sphere, BoundingBox = box };
            model.Add(new MaterialInstance { Material = game.CreateFlatMaterial(style.Color) });
            model.Add(new Mesh { Draw = draw, BoundingSphere = sphere, BoundingBox = box });
            _model = new ModelComponent(model) { Enabled = false };
            globe.AddChild(new Entity(style.Name) { _model });
        }

        public void Update(CommandList commands, float zoom, float pixel)
        {
            _model.Enabled = zoom >= _style.MinZoom && pixel > 0;
            if (!_model.Enabled || pixel == _pixel) return;
            _pixel = pixel;
            var index = 0;
            foreach (var (start, end) in _segments)
            {
                var along = Vector3.Normalize(end - start);
                var side = Vector3.Normalize(Vector3.Cross(start, along)) * (_style.Width * 0.5f * pixel);
                // Extend adjacent segments slightly to cover the outside of bends.
                var a = start * _radius - along * pixel;
                var b = end * _radius + along * pixel;
                _vertices[index++] = a - side;
                _vertices[index++] = a + side;
                _vertices[index++] = b - side;
                _vertices[index++] = b - side;
                _vertices[index++] = a + side;
                _vertices[index++] = b + side;
            }
            _buffer.SetData(commands, _vertices);
        }

        public void Dispose() => _buffer.Dispose();
    }
}
