using Stride.CommunityToolkit.Engine;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Graphics;
using Stride.Rendering;
using WeatherSim.Maps;

namespace SimEngine.Game.Ui.Stride;

/// <summary>Short moving lines over the globe that drift with the wind or, on maps of the sea, with the currents.</summary>
internal sealed class FlowStreaks : IDisposable
{
    private const int Count = 2200;
    private const int Tail = 8;
    private const int LifeSteps = 32;
    private const float Step = 0.05f;
    // Degrees per second for 1 m/s, as in the browser.
    private const float AirSpeed = 1.55f;
    private const float SeaSpeed = 112f;

    private readonly bool[] _land;
    private readonly float _radius;
    private readonly System.Random _random = new(5);
    private readonly Vector2[] _place = new Vector2[Count];
    private readonly int[] _age = new int[Count];
    private readonly Vector3[] _trail = new Vector3[Count * Tail];
    private readonly Vector3[] _vertices = new Vector3[Count * (Tail - 1) * 2];
    private readonly global::Stride.Graphics.Buffer _buffer;
    private readonly ModelComponent _model;
    private readonly Material _dark;
    private readonly Material _light;
    private float _time;

    public Entity Entity { get; }

    public FlowStreaks(global::Stride.Engine.Game game, float globeRadius, bool[] land)
    {
        _land = land;
        _radius = globeRadius + 0.014f;
        _dark = game.CreateFlatMaterial(new Color(20, 41, 61));
        _light = game.CreateFlatMaterial(new Color(255, 255, 255));
        _buffer = global::Stride.Graphics.Buffer.New<Vector3>(game.GraphicsDevice, _vertices.Length, BufferFlags.VertexBuffer);
        var draw = new MeshDraw
        {
            PrimitiveType = PrimitiveType.LineList,
            VertexBuffers = [new VertexBufferBinding(_buffer, new VertexDeclaration(VertexElement.Position<Vector3>()), _vertices.Length)],
            DrawCount = _vertices.Length,
        };
        var around = new BoundingSphere(Vector3.Zero, _radius);
        var model = new Model
        {
            new MaterialInstance { Material = _dark },
            new Mesh { Draw = draw, MaterialIndex = 0, BoundingSphere = around, BoundingBox = BoundingBox.FromSphere(around) },
        };
        model.BoundingSphere = around;
        model.BoundingBox = BoundingBox.FromSphere(around);
        _model = new ModelComponent(model) { Enabled = false };
        Entity = new Entity("WeatherFlow") { _model };
        Reset();
    }

    /// <summary>Starts all streaks again, for another map.</summary>
    public void Reset() => Array.Fill(_age, LifeSteps);

    public void Hide() => _model.Enabled = false;

    /// <param name="eye">From the centre of the globe to the camera, in globe radii.</param>
    /// <param name="halfWidth">Half the width of the view at a distance of 1.</param>
    public void Update(CommandList commands, MapFrame frame, Vector3 eye, float halfWidth, float zoom, float seconds)
    {
        _model.Enabled = true;
        _model.Materials[0] = frame.Layer.Id == "sun" ? _light : _dark;
        _time = Math.Min(_time + seconds, 4 * Step);
        if (_time < Step) return;

        var sea = frame.Head.Flow == "sea";
        var degrees = Step * (sea ? SeaSpeed : AirSpeed) / MathF.Sqrt(Math.Max(1, zoom));
        var distance = eye.Length();
        // The part of the globe in view: up to the horizon, or less when close.
        var cap = Math.Min(MathF.Acos(Math.Clamp(1 / distance, -1, 1)), (distance - 1) * halfWidth * 1.3f);
        while (_time >= Step)
        {
            _time -= Step;
            for (var i = 0; i < Count; i++) Move(i, frame, sea, degrees, eye / distance, cap);
        }

        var v = 0;
        for (var i = 0; i < Count; i++)
        {
            for (var k = 1; k < Tail; k++)
            {
                _vertices[v++] = _trail[i * Tail + k - 1];
                _vertices[v++] = _trail[i * Tail + k];
            }
        }
        _buffer.SetData(commands, _vertices);
    }

    private void Move(int i, MapFrame frame, bool sea, float degrees, Vector3 middle, float cap)
    {
        if (++_age[i] > LifeSteps)
        {
            Start(i, middle, cap);
            return;
        }
        var (lon, lat) = _place[i];
        var (east, north) = frame.FlowAt(lat, lon);
        if (MathF.Abs(lat) > 87 || sea && (_land[frame.SubcellY(lat) * frame.SX + frame.SubcellX(lon)] || east == 0 && north == 0))
        {
            Start(i, middle, cap);
            _age[i] = LifeSteps;
            return;
        }
        lon += east * degrees / MathF.Max(0.1f, MathF.Cos(MathUtil.DegreesToRadians(lat)));
        lat += north * degrees;
        _place[i] = new(lon, lat);
        var trail = _trail.AsSpan(i * Tail, Tail);
        trail[1..].CopyTo(trail);
        trail[^1] = GeoProjection.ToUnitSphere(lon, lat) * _radius;
    }

    private void Start(int i, Vector3 middle, float cap)
    {
        var up = MathF.Abs(middle.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        var side = Vector3.Normalize(Vector3.Cross(up, middle));
        var cos = 1 - _random.NextSingle() * (1 - MathF.Cos(cap));
        var sin = MathF.Sqrt(Math.Max(0, 1 - cos * cos));
        var (y, x) = MathF.SinCos(_random.NextSingle() * MathF.Tau);
        var point = middle * cos + (side * x + Vector3.Cross(middle, side) * y) * sin;
        var (lon, lat) = GeoProjection.ToLonLat(point);
        _place[i] = new(lon, lat);
        _age[i] = _random.Next(LifeSteps * 2 / 3);
        _trail.AsSpan(i * Tail, Tail).Fill(point * _radius);
    }

    public void Dispose() => _buffer.Dispose();
}
