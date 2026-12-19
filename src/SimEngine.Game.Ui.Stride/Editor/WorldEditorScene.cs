using System.Text.Json;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;
using SimEngine.Game.Weather;
using SimEngine.WorldEditor;
using Stride.CommunityToolkit.Engine;
using Stride.CommunityToolkit.Games;
using Stride.CommunityToolkit.Rendering.Compositing;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Games;
using Stride.Graphics;
using Stride.Input;
using Stride.Rendering.Compositing;
using Stride.Rendering.ProceduralModels;
using Stride.UI;
using Stride.UI.Controls;

namespace SimEngine.Game.Ui.Stride;

internal sealed partial class WorldEditorScene : IDisposable
{
    private readonly global::Stride.Engine.Game _game = new();
    private readonly UIPage _page = new();
    private readonly Stack<WorldProject> _undo = [];
    private readonly Stack<WorldProject> _redo = [];
    private readonly List<Geometry> _stroke = [];
    private readonly HashSet<int> _cells = [];
    private readonly List<Coordinate> _vertices = [];
    private bool _polygon;
    private readonly TextBlock _message = new();
    private readonly TextBlock _inspect = new();
    private readonly List<EditText> _fields = [];
    private Atlas _atlas = null!;
    private CameraComponent _camera = null!;
    private ModelComponent _globe = null!;
    private GlobeOrbitCameraController _orbit = null!;
    private SpriteFont _font = null!;
    private WorldProject _world = WorldProject.Create("isles");
    private WorldProject? _backedUp;
    private TimeSpan _backupDue;
    private string _path = "isles.world.json";
    private int _state, _country, _scenario, _normal, _layer, _month, _wind;
    private float _brush = 5;
    private bool _flat, _refresh = true, _dirty = true, _erase, _mask;
    private Vector3? _last;
    private PaintTool _tool;
    private EnvironmentModel? _preview;
    private Scenario Current => _world.Scenarios[_scenario];
    private EnvironmentProfile Profile => Current.Environment ?? throw new InvalidDataException("Create a grid first.");

    public static void Run(string[] args)
    {
        using var editor = new WorldEditorScene();
        if (args.Length > 1) throw new ArgumentException("Use --editor [project.world.json].", nameof(args));
        if (args.Length == 1) editor._path = args[0];
        if (File.Exists(editor._path)) editor._world = WorldProject.Load(editor._path);
        editor._backedUp = editor._world;
        editor._game.Run(start: editor.Start, update: editor.Update);
        editor.Recover();
    }

    public void Dispose()
    {
        _atlas?.Dispose();
        _game.Dispose();
    }

    private void Start(Scene scene)
    {
        _game.Window.Title = "World editor";
        _game.Window.AllowUserResizing = true;
        _game.SceneSystem.GraphicsCompositor = GraphicsCompositorHelper.CreateDefault(enablePostEffects: false,
            clearColor: new Color4(0.015f, 0.032f, 0.062f, 1)).AddUIStage();
        var camera = _game.Add3DCamera();
        _camera = camera.Get<CameraComponent>();
        _camera.NearClipPlane = 0.01f;
        _orbit = new() { Camera = _camera, Targets = [new(Vector3.Zero, 4.5f, null)] };
        camera.Add(_orbit);
        _atlas = new Atlas(_game.GraphicsDevice);
        var sphere = new SphereProceduralModel { Radius = 4.5f, Tessellation = 160 };
        sphere.MaterialInstance.Material = GlobeSurface.CreateMaterial(_game.GraphicsDevice, _atlas.Texture);
        _globe = new ModelComponent(sphere.Generate(_game.Services));
        scene.Entities.Add(new Entity("World") { _globe });
        _font = _game.Content.Load<SpriteFont>("StrideDefaultFont");
        _inspect.Font = _message.Font = _font;
        _inspect.TextSize = _message.TextSize = 16;
        _inspect.TextColor = Color.White;
        _message.TextColor = Gold;
        _message.Text = "Start with Land. Drag to paint; right drag to orbit; wheel to zoom.";
        scene.Entities.Add(new Entity("Editor") { new UIComponent
        {
            IsFullScreen = true, Page = _page, Resolution = new Vector3(1280, 720, 1000),
        } });
#if DEBUG
        scene.Entities.Add(new Entity("UiTreeDumper") { new UiTreeDumper() });
#endif
    }

    private void Edit(WorldProject value)
    {
        _undo.Push(_world);
        _redo.Clear();
        SetWorld(value);
    }

    private void Recover()
    {
        if (ReferenceEquals(_world, _backedUp)) return;
        _world.Save(_path + ".autosave");
        _backedUp = _world;
    }

    private void SetWorld(WorldProject value)
    {
        _world = value;
        _state = Math.Min(_state, _world.States.Length - 1);
        _scenario = Math.Min(_scenario, _world.Scenarios.Length - 1);
        _country = Math.Min(_country, Current.Countries.Length - 1);
        _normal = Math.Min(_normal, (Current.Environment?.Normals.Length ?? 1) - 1);
        _layer = Math.Max(0, Math.Min(_layer, (Current.Environment?.Layers.Length ?? 0) - 1));
        _preview = null;
        _dirty = _refresh = true;
    }

    private void Change(EnvironmentProfile profile) =>
        Edit(_world.SetScenario(_scenario, Current with { Environment = profile }));

    private void History(Stack<WorldProject> from, Stack<WorldProject> to)
    {
        if (!from.TryPop(out var previous)) return;
        to.Push(_world);
        SetWorld(previous);
    }

    private void Perform(Action action)
    {
        try
        {
            _message.Text = "";
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or ArgumentException or FormatException or OverflowException or TopologyException)
        {
            _message.Text = ex.Message;
            Console.Error.WriteLine(ex.Message);
        }
    }

    private void Update(Scene scene, GameTime time)
    {
        if (time.Total >= _backupDue)
        {
            _backupDue = time.Total.Add(TimeSpan.FromMinutes(1));
            if (!ReferenceEquals(_world, _backedUp)) Perform(Recover);
        }
        if (_refresh)
        {
            _refresh = false;
            _dirty = true;
            Layout();
        }
        var input = _game.Input;
        if (input.IsKeyPressed(Keys.Escape)) { _stroke.Clear(); _cells.Clear(); _vertices.Clear(); _last = null; _dirty = true; }
        if (_fields.All(f => !f.IsSelectionActive) && input.IsKeyDown(Keys.LeftCtrl))
        {
            if (input.IsKeyPressed(Keys.Z)) History(_undo, _redo);
            if (input.IsKeyPressed(Keys.Y)) History(_redo, _undo);
            if (input.IsKeyPressed(Keys.S)) Perform(Save);
        }
        var upload = _dirty;
        if (_dirty)
        {
            _atlas.Redraw(_world, Current, _tool, _state, _layer, _preview, _flat);
            _atlas.Outline(_vertices, _flat);
            _dirty = false;
        }
        if (Pick(input.MousePosition) is { } location)
        {
            var (lon, lat) = location;
            var state = _atlas.StateAt(lon, lat);
            var cell = _atlas.CellAt(lon, lat);
            var name = state < 0 ? "Ocean" : _world.States[state].Name;
            _inspect.Text = $"{lon:F1} / {lat:F1}    {name}";
            if (state >= 0)
                _inspect.Text += $"   {Current.Countries.FirstOrDefault(n => n.Owns.Contains(_world.States[state].Id))?.Tag ?? "Unowned"}";
            if (cell >= 0)
            {
                var c = Profile.Cells[cell];
                _inspect.Text += $"    #{c.CellId}   {c.Region}   wind from {c.Upwind}";
                if (_preview != null)
                {
                    var report = _preview.Inspect(c.CellId);
                    _inspect.Text += $"\n{report.Date:yyyy-MM-dd}   {report.Day.TemperatureC10 / 10m:F1} C" +
                        $"   {report.Day.RainMm10 / 10m:F1} mm rain   effects {report.Applied.ShiftMC / 1000m:F2} C";
                }
            }
            if (input.IsMouseButtonPressed(MouseButton.Left))
            {
                foreach (var field in _fields) field.IsSelectionActive = false;
                if (input.IsKeyDown(Keys.LeftShift))
                {
                    if (state >= 0) _state = state;
                    if (cell >= 0)
                    {
                        var series = Profile.Cells[cell].Normal;
                        for (var i = 0; i < Profile.Normals.Length; i++)
                            if (Profile.Normals[i].Id == series) { _normal = i; break; }
                    }
                    _refresh = true;
                }
                else if (_tool == PaintTool.Countries && state >= 0)
                    Edit(_world.Assign(_scenario, _world.States[state].Id, _erase ? -1 : _country, false));
                else if (_tool == PaintTool.Stations && cell >= 0)
                {
                    var id = Profile.Cells[cell].CellId;
                    Change(Profile with { Stations = Profile.Stations.Contains(id) ? Profile.Stations.Remove(id) : Profile.Stations.Add(id) });
                }
                else if (_tool is PaintTool.Land or PaintTool.Ocean or PaintTool.States ||
                    (cell >= 0 && _tool is PaintTool.Climate or PaintTool.Weather or PaintTool.Effects))
                {
                    if (_polygon)
                    {
                        _vertices.Add(new(lon, lat));
                        _dirty = true;
                    }
                    else
                    {
                        _last = GeoProjection.ToUnitSphere(lon, lat);
                        Stamp(_last.Value);
                        upload = true;
                    }
                }
            }
            else if (_last is { } last && input.IsMouseButtonDown(MouseButton.Left))
            {
                var next = GeoProjection.ToUnitSphere(lon, lat);
                var distance = Vector3.Distance(last, next) * 180 / MathF.PI;
                if (distance > _brush * 0.35f)
                {
                    var steps = Math.Min(128, (int)Math.Ceiling(distance / _brush));
                    for (var i = 1; i <= steps; i++) Stamp(Vector3.Lerp(last, next, (float)i / steps));
                    _last = next;
                    upload = true;
                }
            }
        }
        if (_last != null && !input.IsMouseButtonDown(MouseButton.Left))
        {
            Perform(CommitStroke);
            _stroke.Clear();
            _cells.Clear();
            _last = null;
            _dirty = true;
        }
        if (upload) _atlas.Upload(_game.GraphicsContext.CommandList);
    }

    private (float Lon, float Lat)? Pick(Vector2 position)
    {
        var x = position.X * 1280;
        var y = position.Y * 720;
        if (x is < 230 or > 1010 || y is < 42 or > 635) return null;
        if (_flat)
            return x is >= 270 and <= 1010 && y is >= 175 and <= 545
                ? ((x - 640) * 360 / 740, (360 - y) * 180 / 370) : null;
        return GlobePickScript.TryIntersectSphere(_camera.GetPickRay(position), Vector3.Zero, 4.5f, out var hit) &&
            float.IsFinite(hit.LengthSquared()) && hit.LengthSquared() > 0
            ? GeoProjection.ToLonLat(hit) : null;
    }

    private void Stamp(Vector3 point)
    {
        var (lon, lat) = GeoProjection.ToLonLat(point);
        var shape = ClimateGrid.Brush(lon, lat, _brush);
        _atlas.Highlight(shape, _flat);
        if (_tool < PaintTool.Climate) _stroke.Add(shape);
        else
        {
            _cells.Add(_atlas.CellAt(lon, lat));
            var threshold = MathF.Cos(MathUtil.DegreesToRadians(_brush));
            for (var i = 0; i < Profile.Cells.Length; i++)
            {
                var c = Profile.Cells[i];
                var center = GeoProjection.ToUnitSphere(c.LongitudeE6 / 1e6f, c.LatitudeE6 / 1e6f);
                if (Vector3.Dot(center, point) >= threshold) _cells.Add(i);
            }
        }
    }

    private void FinishPolygon()
    {
        var shape = ClimateGrid.Outline(_vertices);
        if (_tool < PaintTool.Climate)
            Edit(_world.Paint(shape, _tool == PaintTool.Ocean ? null : _world.States[_state].Id, _tool == PaintTool.States));
        else
        {
            _cells.Clear();
            var region = NetTopologySuite.Geometries.Prepared.PreparedGeometryFactory.Prepare(shape);
            for (var i = 0; i < Profile.Cells.Length; i++)
            {
                var c = Profile.Cells[i];
                if (region.Covers(new NetTopologySuite.Geometries.Point(c.LongitudeE6 / 1e6, c.LatitudeE6 / 1e6)))
                    _cells.Add(i);
            }
            if (_cells.Count == 0) throw new InvalidDataException("Include at least one cell center.");
            try { CommitStroke(); }
            finally { _cells.Clear(); }
        }
        _vertices.Clear();
    }

    private void CommitStroke()
    {
        if (_stroke.Count > 0)
        {
            Edit(_world.Paint(UnaryUnionOp.Union(_stroke), _tool == PaintTool.Ocean ? null : _world.States[_state].Id,
                _tool == PaintTool.States));
            return;
        }
        if (_tool == PaintTool.Effects)
        {
            var rule = Profile.Layers.ElementAtOrDefault(_layer) ?? throw new InvalidDataException("Add a layer first.");
            if (_mask || rule is not DecayingField field)
            {
                var ids = rule.CellIds?.ToHashSet() ?? [];
                foreach (var i in _cells)
                {
                    var cell = Profile.Cells[i];
                    if (rule.Region != null && cell.Region != rule.Region)
                        throw new InvalidDataException($"Paint inside {rule.Region} or clear the layer's region.");
                    if (_erase) ids.Remove(cell.CellId);
                    else ids.Add(cell.CellId);
                }
                if (ids.Count == 0) throw new InvalidDataException("Use Clear mask to return to the full scope.");
                Change(Profile with { Layers = Profile.Layers.SetItem(_layer, rule with { CellIds = [.. ids.Order()] }) });
                return;
            }
            var deposits = field.Initial.ToDictionary(d => d.CellId);
            foreach (var i in _cells)
            {
                var id = Profile.Cells[i].CellId;
                if (!_erase && field.CellIds is { } mask && !mask.Contains(id))
                    throw new InvalidDataException("Paint deposits within the layer mask.");
                if (_erase) deposits.Remove(id);
                else deposits[id] = new(id, field.CapacityUnitsPerCell);
            }
            Change(Profile with { Layers = Profile.Layers.SetItem(_layer, field with
                { Initial = [.. deposits.Values.OrderBy(d => d.CellId)] }) });
            return;
        }
        var cells = Profile.Cells.ToBuilder();
        var preset = Profile.Normals[_normal].Id;
        var region = Profile.Cells.FirstOrDefault(sample => sample.Normal == preset)?.Region ?? preset;
        foreach (var i in _cells)
        {
            var c = cells[i];
            var columns = Profile.GridColumns!.Value;
            var wind = i - i % columns + (i % columns + columns + (_wind == 1 ? 1 : -1)) % columns;
            cells[i] = _tool == PaintTool.Climate ? c with
            {
                Normal = preset, Region = region,
                Surface = region switch { "Desert" => ThermalSurface.Desert, "Tropical rainforest" => ThermalSurface.Forest,
                    _ => ThermalSurface.Grassland },
            } : c with { Monsoon = _wind == 2, RidgeBlockPercent = _wind == 3 ? 85 : 0, Upwind = cells[wind].CellId };
        }
        var profile = Profile with { Cells = cells.MoveToImmutable() };
        Edit(_world.SetScenario(_scenario, Current with { Environment = profile }) with
        {
            RebuildGrid = _world.RebuildGrid || _tool == PaintTool.Climate,
        });
    }
}
