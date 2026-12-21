using System.Diagnostics;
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
    private readonly PreviewBuilder _builds = new();
    private PreviewOptions? _options;
    private SpinUpResult? _spinUp;
    private long _buildStart;
    private long _release;
    private int _dragFrames;
    private double _dragMs;
    private int? _buildTiles;
    private Scenario? _requested;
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
    private WorldEdits _edits = new(WorldProject.Create("isles"));
    private WorldProject _world => _edits.Current;
    private WorldProject? _backedUp;
    private TimeSpan _backupDue;
    private string _path = "isles.world.json";
    private int _state, _country, _scenario, _normal, _layer, _month, _wind;
    private float _brush = 5;
    private bool _flat, _refresh = true, _dirty = true, _erase, _mask;
    private Vector3? _last;
    private PaintTool _tool;
    private EnvironmentModel? _preview;
    private EnvironmentProfile? _compiled;
    private bool RangeTool => _world.Planetary && _tool == PaintTool.Weather;
    private bool _unassigned;
    private int _elevation, _material;
    private enum SurfaceBrush { Elevation, Material, Reset }
    private SurfaceBrush _surfaceBrush;
    private bool _physicsView;
    private bool _surfaceView;
    private bool _precipitationView;
    private Scenario Current => _world.Scenarios[_scenario];
    private EnvironmentProfile Profile => Current.Environment ?? throw new InvalidDataException("Create a grid first.");

    public static void Run(string[] args)
    {
        using var editor = new WorldEditorScene();
        if (args.Length > 1) throw new ArgumentException("Use --editor [project.world.json].", nameof(args));
        if (args.Length == 1) editor._path = args[0];
        if (File.Exists(editor._path))
        {
            try
            {
                editor._edits = new(WorldProject.Load(editor._path));
            }
            catch (Exception ex) when (IsEditorError(ex))
            {
                Console.Error.WriteLine(ex);
                editor._message.Text = $"Could not open {Path.GetFileName(editor._path)}. Started a separate blank project. {ex.Message}";
                editor._path = Path.Combine(Path.GetDirectoryName(editor._path) ?? "", $"untitled-{Guid.NewGuid():N}.world.json");
            }
        }
        editor._backedUp = editor._world;
        editor._game.Run(start: editor.Start, update: editor.Update);
        editor.Perform(editor.Recover);
    }

    public void Dispose()
    {
        _builds.Dispose();
        ClearBorders();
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
        _orbit = new()
        {
            Camera = _camera, Targets = [new(Vector3.Zero, 4.5f, null)], ViewportFill = 0.87f,
            InputCaptured = () => _updateDropdown != null || _fields.Any(field => field.IsSelectionActive),
        };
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
        if (string.IsNullOrEmpty(_message.Text)) _message.Text = WorldProject.IsAutosave(_path)
            ? "Opened a recovery backup. Use Save as to keep a separate project."
            : "Start with Land. Drag to paint; right drag to orbit; wheel to zoom.";
        if (_world.Source == "grid4") _orbit.FocusLocation(1, 1);
        ScheduleBuild();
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
        _edits.Apply(value);
        SetWorld();
    }

    private void Recover()
    {
        if (ReferenceEquals(_world, _backedUp)) return;
        _world.Save(WorldProject.IsAutosave(_path) ? _path : _path + ".autosave");
        _backedUp = _world;
    }

    private void SetWorld(bool rebuild = false)
    {
        CancelGesture();
        _heatPanel = HeatPanel.None;
        if (rebuild) _material = 0;
        if (rebuild) _index = null;
        else _index?.Refresh(_world, _edits.LastChange);
        _state = Math.Min(_state, _world.States.Length - 1);
        _scenario = Math.Min(_scenario, _world.Scenarios.Length - 1);
        if (Current.Environment?.Simulation.PhysicsFirst != true)
        {
            _physicsView = false;
            if (_wind >= Winds.Length) _wind = 0;
        }
        if (Current.Environment?.Planet == null) _surfaceView = false;
        _country = Math.Min(_country, Current.Countries.Length - 1);
        _normal = Math.Max(0, Math.Min(_normal, (Current.Environment?.Normals.Length ?? 1) - 1));
        _layer = Math.Max(0, Math.Min(_layer, (Current.Environment?.Layers.Length ?? 0) - 1));
        if (rebuild || _requested?.Id != Current.Id || _requested.StartDate != Current.StartDate ||
            !ReferenceEquals(_requested.Environment, Current.Environment) ||
            _edits.LastChange is { RadiusChanged: true } or { Geometry.IsEmpty: false } ||
            _world.Planetary && (_requested.Overrides != Current.Overrides ||
                _edits.LastChange?.Authored.Contains(new(LayerKind.Land)) == true))
        {
            _preview = null;
            if (Current.Environment == null || _options is { SpinUpCycles: > 0 }) _options = null;
            ScheduleBuild(rebuild);
        }
        _dirty = _refresh = true;
    }

    private void ScheduleBuild(bool rebuild = false)
    {
        _spinUp = null;
        _buildStart = _release == 0 ? Stopwatch.GetTimestamp() : _release;
        _requested = Current;
        _compiled = null;
        _buildTiles = null;
        _builds.Schedule(_world, Current, _options, rebuild, _edits.LastChange);
    }

    private void Change(EnvironmentProfile profile) =>
        Edit(_world.SetScenario(_scenario, Current with { Environment = profile }));

    private void History(bool undo)
    {
        if (undo ? _edits.Undo() : _edits.Redo()) SetWorld();
    }

    private void CancelGesture()
    {
        _stroke.Clear();
        _cells.Clear();
        _vertices.Clear();
        _last = null;
        _selection = null;
        _drag = null;
        _inspect.Text = "";
        _dirty = true;
    }

    private static bool IsEditorError(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or
        JsonException or ArgumentException or FormatException or OverflowException or TopologyException;

    private void Perform(Action action)
    {
        try
        {
            _message.Text = "";
            action();
        }
        catch (Exception ex) when (IsEditorError(ex))
        {
            _message.Text = ex.Message;
            Console.Error.WriteLine(ex.Message);
        }
    }

    private void Update(Scene scene, GameTime time)
    {
        var input = _game.Input;
        _release = 0;
        if (_last != null || _drag != null)
        {
            _dragFrames++;
            _dragMs += time.Elapsed.TotalMilliseconds;
            if (!input.IsMouseButtonDown(MouseButton.Left)) _release = Stopwatch.GetTimestamp();
        }
        else if (input.IsMouseButtonPressed(MouseButton.Left))
        {
            _dragFrames = 0;
            _dragMs = 0;
        }
        if (_builds.Busy)
        {
            try
            {
                if (_builds.Poll() is { } result)
                {
                    _preview = result.Model;
                    _spinUp = result.SpinUp;
                    if (_spinUp is { } spin)
                    {
                        _message.Text = $"{(spin.Converged ? "Settled" : "Not settled")} after {spin.Cycles} cycles: " +
                            $"{spin.HeatDifferenceMJm2:F2} MJ/m2, {spin.StorageDifferenceMm:F2} mm, {spin.WindDifferenceMs:F2} m/s";
                        _refresh = true;
                    }
                    _compiled = result.Profile;
                    _dirty |= _preview != null || _world.Planetary;
                    var elapsed = Stopwatch.GetElapsedTime(_buildStart).TotalMilliseconds;
                    _progress.Text = $"{(_preview == null ? "Ready" : $"Preview {_preview.LastSettledDate:yyyy-MM-dd}")}" +
                        $" / cells: {result.RebuiltCells:N0} / tiles: {_buildTiles ?? 0} / {elapsed:N0} ms";
                    if (_dragFrames > 0) _progress.Text += $" / drag {_dragMs / _dragFrames:F1} ms per frame";
                }
                else _progress.Text = _options == null ? "Rebuilding grid..." : "Preview pending...";
            }
            catch (Exception ex) when (IsEditorError(ex))
            {
                _progress.Text = "Build failed";
                _message.Text = ex.Message;
                Console.Error.WriteLine(ex);
            }
        }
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
        if (_updateDropdown != null)
        {
            _updateDropdown();
            return;
        }
        if (input.IsKeyPressed(Keys.Escape))
        {
            _pin = null;
            CancelGesture();
        }
        if (_fields.All(f => !f.IsSelectionActive) && input.IsKeyDown(Keys.LeftCtrl))
        {
            if (input.IsKeyPressed(Keys.O) && _browseProjects != null) Perform(_browseProjects);
            if (input.IsKeyPressed(Keys.Z)) Perform(() => History(true));
            if (input.IsKeyPressed(Keys.Y)) Perform(() => History(false));
            if (input.IsKeyPressed(Keys.S)) Perform(Save);
        }
        var upload = _dirty;
        if (_dirty)
        {
            var display = _world.Planetary && _compiled != null ? Current with { Environment = _compiled } : Current;
            _atlas.Redraw(_world, display, _tool, _state, _layer, _preview, _flat, _edits.LastChange, _physicsView, _surfaceView,
                _precipitationView);
            UpdateBorders(scene);
            _buildTiles ??= _atlas.RedrawnTiles;
            _atlas.Outline(_vertices, _flat, !RangeTool);
            if (RangeTool && _vertices.Count >= 2)
            {
                var links = PlanetaryGrid.CrossedLinks(Profile, _vertices);
                _atlas.HighlightLinks(Profile, links, _flat);
                _message.Text = $"Range preview: {links.Count} crossed links. Apply to commit, Esc to cancel.";
            }
            _dirty = false;
        }
        if (_flat) NavigateMap();
        var hit = Pick(input.MousePosition);
        if (hit is { } location)
        {
            var (lon, lat) = location;
            var state = _atlas.StateAt(lon, lat);
            var cell = _atlas.CellAt(lon, lat);
            var name = state >= 0 ? _world.States[state].Name : _atlas.IsLand(lon, lat) ? "Unassigned" : "Ocean";
            _inspect.Text = $"{lon:F1} / {lat:F1}    {name}";
            if (state >= 0)
                _inspect.Text += $"   {Current.Countries.FirstOrDefault(n => n.Owns.Contains(_world.States[state].Id))?.Tag ?? "Unowned"}";
            if (cell >= 0)
            {
                var c = (_compiled ?? Profile).Cells[cell];
                if (c.Physical is { } ground)
                {
                    var edit = Current.Overrides.FirstOrDefault(o => o.CellId == c.CellId);
                    _inspect.Text += $"   #{c.CellId}   {ground.LandFractionE6 / 10000m:F1}% land   {ground.MaterialId}" +
                        $"{(edit?.MaterialId == null ? "" : "*")}   {ground.ElevationM} m{(edit?.ElevationM == null ? "" : "*")}";
                    if (_tool == PaintTool.Climate && edit != null)
                    {
                        var source = Profile.Cells[cell].Physical!;
                        var generated = source.LandFractionE6 == 0 ? "land" : source.MaterialId;
                        _inspect.Text += ground.LandFractionE6 == 0 ? "\nLand overrides inactive over ocean" :
                            $"\nGenerated: {generated}, {source.ElevationM} m   Override: {edit.MaterialId ?? "unchanged"}, " +
                            (edit.ElevationM is { } metres ? $"{metres} m" : "unchanged");
                    }
                    if (RangeTool && _compiled != null)
                        foreach (var edge in _compiled.Crossings.Where(e => e.A == c.CellId || e.B == c.CellId))
                            _inspect.Text += $"\n{(Profile.Crossings.Contains(edge) ? "Manual" : "Relief")} {edge.A}-{edge.B}   crest {edge.CrestM} m   ascent {edge.Ascent(ground.ElevationM)} m   {edge.BlockPercent}% block";
                }
                else if (_tool == PaintTool.Climate)
                    _inspect.Text += $"    #{c.CellId}   Cell preset: {c.Normal}   Region: {c.Region}";
                else _inspect.Text += $"    #{c.CellId}   {c.Region}   wind from {c.Upwind}";
                if (_preview != null)
                {
                    var report = _preview.Inspect(c.CellId);
                    var compare = _physicsView && _preview.HasComparison;
                    var day = compare ? _preview.ComparisonWeather(c.CellId) : report.Day;
                    var model = compare || !Profile.Simulation.ClimateBaseline ? "Physics" : "Predefined";
                    _inspect.Text += $"\n{model} {report.Date:yyyy-MM-dd}   {day.TemperatureC10 / 10m:F1} C";
                    _inspect.Text += _world.Planetary
                        ? $"   {(day.RainMm10 + day.SnowfallMm10) / 10m:F1} mm precip   soil {day.SoilMm10 / 10m:F1} mm"
                        : $"   {day.RainMm10 / 10m:F1} mm rain   {day.SnowfallMm10 / 10m:F1} mm snow   effects {report.Applied.ShiftMC / 1000m:F2} C";
                    if (_tool == PaintTool.Preview && report.Heat is { WaterC10: not null })
                        _inspect.Text += "\nThermal ocean - currents unavailable";
                    if (_tool == PaintTool.Preview && _precipitationView && report.Heat is { } weather && _compiled != null)
                    {
                        var water = weather.Water;
                        _inspect.Text += $"\nWind E/N {weather.Air.EastMs10 / 10m:F1}/{weather.Air.NorthMs10 / 10m:F1} m/s   pressure {weather.Air.PressureHpa10 / 10m:F1} hPa" +
                            $"   snowpack {day.SnowpackMm10 / 10m:F1} mm   uplift {weather.Air.UpliftMm10 / 10m:F1} mm" +
                            $"\nLand P/E {water.LandPrecipitationMm10 / 10m:F1}/{water.LandEvaporationMm10 / 10m:F1}   runoff {day.RunoffMm10 / 10m:F1}" +
                            $"   sea P/E {water.MarinePrecipitationMm10 / 10m:F1}/{water.MarineEvaporationMm10 / 10m:F1} mm";
                        for (int j = 0; j < _compiled.Crossings.Length; j++)
                        {
                            var edge = _compiled.Crossings[j];
                            if (edge.A != c.CellId && edge.B != c.CellId) continue;
                            var flow = _preview.CrossingFlows[j];
                            _inspect.Text += WindOverlay.Crossing(edge, flow.FromAToBPermille, flow.UpliftMm10);
                        }
                    }
                    else if (_tool == PaintTool.Preview && report.Heat is { Budget: { } b } h)
                    {
                        _inspect.Text += $"\nSurface {h.SurfaceC10 / 10m:F1} C   W/m2: sun {b.IncidentWm2:F1}   absorbed {b.AbsorbedWm2:F1}   outgoing {b.OutgoingWm2:F1}   to air {b.ExchangeWm2:F1}" +
                            $"\nExternal ground/air {b.SurfaceSourceWm2:F1}/{b.AirSourceWm2:F1}   transport {b.TransportJm2 / 86400:F1}   latent {b.LatentJm2 / 86400:F1}   stored {(b.ClosingJm2 - b.OpeningJm2) / 86400:F1} W/m2" +
                            $"\nAlbedo {b.Albedo:F2}   transmission {b.Transmission:F2}   capacity {b.CapacityJm2K / 1e6:F2} MJ/m2/K" +
                            (b.Saturated ? "   saturated" : "");
                    }
                }
            }
            if (input.IsMouseButtonPressed(MouseButton.Left))
            {
                if (_tool != PaintTool.Vertices && !_polygon) _pin = new(lon, lat);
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
                    Perform(() =>
                    {
                        Edit(_world.Assign(_scenario, _world.States[state].Id, _erase ? -1 : _country, false));
                        _state = state;
                    });
                else if (_tool == PaintTool.Reports && cell >= 0)
                {
                    var id = Profile.Cells[cell].CellId;
                    Perform(() =>
                    {
                        Edit(_world.ToggleStation(_scenario, id));
                        _message.Text = Profile.Stations.Contains(id)
                            ? $"Cell #{id} added to weather reports." : $"Cell #{id} removed from weather reports.";
                    });
                }
                else if (_tool is PaintTool.Land or PaintTool.Ocean or PaintTool.States ||
                    (cell >= 0 && _tool is PaintTool.Climate or PaintTool.Weather or PaintTool.Effects))
                {
                    Perform(() =>
                    {
                        CheckPaint();
                        if (_polygon || RangeTool)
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
                    });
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
        UpdateMarkers(hit);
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
                ? (_mapCenter.X + (x - 640) * 360 / 740 / _mapZoom, _mapCenter.Y + (360 - y) * 180 / 370 / _mapZoom) : null;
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
        CheckPaint();
        var shape = ClimateGrid.Outline(_vertices);
        if (_tool < PaintTool.Climate)
            PaintGeography(shape);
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

    private void CheckPaint()
    {
        if (_world.Planetary && _tool == PaintTool.Land && _unassigned)
            WorldEdits.Require(_world, new(LayerKind.Land), "paint land");
        else if (_tool < PaintTool.Climate) WorldEdits.CheckGeography(_world, _tool != PaintTool.States);
        else
        {
            var layer = _tool switch
            {
                PaintTool.Climate => new EditLayer(LayerKind.Climate, Current.Id),
                PaintTool.Weather => new EditLayer(LayerKind.Weather, Current.Id),
                _ => new EditLayer(LayerKind.Effect, Current.Id, Profile.Layers.ElementAtOrDefault(_layer)?.Id
                    ?? throw new InvalidDataException("Add a layer first.")),
            };
            WorldEdits.Require(_world, layer, "paint");
        }
    }

    private void PaintGeography(Geometry shape) =>
        Edit(_world.Paint(shape, _tool == PaintTool.Ocean ? null : _world.States[_state].Id,
            _tool == PaintTool.States, _world.Planetary && _tool == PaintTool.Land && _unassigned));

    private void CommitStroke()
    {
        if (_stroke.Count > 0)
        {
            PaintGeography(UnaryUnionOp.Union(_stroke));
            return;
        }
        Edit(_tool switch
        {
            PaintTool.Climate when _world.Planetary => _world.PaintSurface(_scenario, _cells,
                _surfaceBrush == SurfaceBrush.Material ? Profile.Materials.Where(m => !m.Ocean).ElementAt(_material).Id : null,
                _surfaceBrush == SurfaceBrush.Elevation ? _elevation : null),
            PaintTool.Climate => _world.PaintClimate(_scenario, _cells, _normal),
            PaintTool.Weather => _world.PaintWeather(_scenario, _cells, (WindInput)_wind, _edgeBlock, _edgeLift),
            PaintTool.Effects => _world.PaintEffect(_scenario, _cells, _layer, _mask, _erase),
            _ => throw new InvalidDataException("Choose a paint tool."),
        });
    }
}
