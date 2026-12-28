using System.Collections.Immutable;
using System.Globalization;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.WorldEditor;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Rendering.Sprites;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed partial class WorldEditorScene
{
    private static readonly Color Gold = new(247, 202, 110);
    private static readonly Color Ink = new(12, 26, 43, 247);
    private static readonly string[] Winds = ["From west", "From east", "Monsoon", "Rain shadow"];
    private static readonly string[] WindsWithEdges = [.. Winds, "East edge", "North edge"];
    private int _edgeBlock = 50, _edgeLift = 1500;
    private static readonly string[] EffectTypes = ["Local field", "100-year cycle", "Lagged stock"];
    private int _effectType;
    private string _output = "exports";
    private bool _showLayers;
    private IReadOnlyList<WorldAssetInfo>? _baselines;
    private int _baseline;
    private Action? _browseProjects;
    private int _layerPage;
    private readonly TextBlock _progress = new();
    private enum PlanetPanel { None, Planet, NewGround }
    private PlanetPanel _planetPanel;
    private int _crest = 3000, _halfWidth = 250, _range;

    private void Layout()
    {
        _updateDropdown = null;
        _browseProjects = null;
        foreach (var field in _fields) field.IsSelectionActive = false;
        _fields.Clear();
        if (_page.RootElement is UniformGrid old)
        {
            old.Children.Remove(_inspect);
            old.Children.Remove(_message);
            old.Children.Remove(_progress);
            old.Children.Remove(_handles);
        }
        var root = new UniformGrid();
        _globe.Enabled = !_flat;
        if (_flat)
        {
            _mapSprite = new Sprite(_atlas.Texture);
            SetMapRegion();
            root.Children.Add(new ImageElement
            {
                Source = new SpriteFromSheet { Sheet = new SpriteSheet { Sprites = { _mapSprite } } },
                Width = 740, Height = 370, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }
        root.Children.Add(_handles);
        var left = Panel(HorizontalAlignment.Left, 224);
        var right = Panel(HorizontalAlignment.Right, 264);
        Label(left, "WORLD EDITOR", 22);
        foreach (var tool in Enum.GetValues<PaintTool>())
            if (tool != PaintTool.Reports)
                Button(left, tool.ToString(), () => SelectTool(tool),
                    tool == _tool || tool == PaintTool.Weather && _tool == PaintTool.Reports);
        Label(left, $"Brush   {_brush * Math.PI / 180 * _world.RadiusKm:N1} km");
        Pair(left, "Smaller", () => Resize(0.65f), "Larger", () => Resize(1.54f));
        Pair(left, "Undo", () => History(true), "Redo", () => History(false));
        Pair(left, _flat ? "Show globe" : "Flat map", () => { _flat = !_flat; _refresh = true; },
            _showLayers ? "Inspector" : "Layers", () => { _showLayers = !_showLayers; _refresh = true; });
        Button(left, "Save project", Save);
        Button(left, "Validate and export", () =>
        {
            var path = PackExporter.Export(_world, Path.Combine(Path.GetDirectoryName(_path) ?? "", _output), null, StartingWeatherFile.Find(_world, _path));
            _message.Text = $"Exported {path}";
        });
        if (RangeTool)
        {
            Pair(left, "Back one", () =>
            {
                if (_vertices.Count > 0) _vertices.RemoveAt(_vertices.Count - 1);
                _dirty = true;
            }, "Apply", () =>
            {
                Edit(_world.DrawRange(_vertices, _crest, _halfWidth));
                _range = _world.Planet!.Mountains.Length - 1;
            });
        }
        else if (_tool is PaintTool.Land or PaintTool.Ocean or PaintTool.States or PaintTool.Climate or PaintTool.Weather or PaintTool.Effects)
        {
            Button(left, _polygon ? "Use brush" : "Draw polygon", () =>
            {
                _polygon = !_polygon;
                _pin = null;
                _vertices.Clear();
                _refresh = true;
                if (_polygon) _message.Text = "Click corners, then Fill. Esc cancels the outline.";
            });
            if (_polygon)
                Pair(left, "Back one", () =>
                {
                    if (_vertices.Count > 0) _vertices.RemoveAt(_vertices.Count - 1);
                    _dirty = true;
                }, "Fill", FinishPolygon);
        }
        Label(right, _showLayers ? "Layers" : _tool.ToString(), 22);
        if (_showLayers) LayersPanel(right);
        else if (_planetPanel != PlanetPanel.None && _world.Planetary) PlanetSettingsPanel(right);
        else switch (_tool)
        {
            case PaintTool.World: WorldPanel(right); break;
            case PaintTool.Land or PaintTool.Ocean or PaintTool.States: StatesPanel(right); break;
            case PaintTool.Countries: CountriesPanel(right); break;
            case PaintTool.Vertices:
                Label(right, "Drag a vertex. Click an edge to insert. Select a vertex and press Delete to remove. Esc cancels.");
                Label(right, "Zoom in for small borders. Hold Alt to disable snapping. A shared edit moves all highlighted states.");
                break;
            case PaintTool.Preview: PreviewPanel(right); break;
            case PaintTool.Effects when _world.Planetary:
                Label(right, "Effects change the averages of regional weather. The weather of this planet is calculated from its land, sea and sun.");
                break;
            case PaintTool.Effects when Current.Environment != null: EffectsPanel(right); break;
            default:
                if (Current.Environment?.GridColumns == null)
                    Label(right, "Set a global grid in World.");
                else if (_tool == PaintTool.Climate) ClimatePanel(right);
                else if (_tool == PaintTool.Weather && _world.Planetary) MountainsPanel(right);
                else if (_tool == PaintTool.Weather)
                {
                    var winds = Profile.Simulation.PhysicsFirst ? WindsWithEdges : Winds;
                    Dropdown(right, "Weather preset", winds.Length, _wind, i => winds[i], i => _wind = i);
                    if ((WindInput)_wind is WindInput.EastEdge or WindInput.NorthEdge)
                    {
                        var block = Field(right, "Cross-flow blocking %", _edgeBlock.ToString(CultureInfo.InvariantCulture));
                        var lift = Field(right, "Lift (metres)", _edgeLift.ToString(CultureInfo.InvariantCulture));
                        Button(right, "Set edge brush", () =>
                            (_edgeBlock, _edgeLift) = (Number(block, 0, 100), Number(lift, 0, 9000)));
                        Label(right, "Physics only. Paint the chosen edge of each cell. Set both to 0 to erase. Gold marks edge owners.");
                    }
                    else Label(right, "Paint prevailing wind, monsoon or rain shadow. This changes weather patterns, not monthly averages.");
                    Button(right, "Mark report cells", () => SelectTool(PaintTool.Reports));
                }
                else if (_tool == PaintTool.Reports)
                {
                    Label(right, $"Reporting cells: {Profile.Stations.Length}", 18);
                    Label(right, "Click a cell to include it in weather reports. Click again to remove it. Gold cells are included.");
                    Button(right, "Back to weather", () => SelectTool(PaintTool.Weather));
                }
                break;
        }
        var title = new TextBlock
        {
            Font = _font, TextSize = 18, TextColor = Gold, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0),
            Text = $"{Current.Name}   /   {_world.RadiusKm:N0} km radius   /   {_world.States.Length} states   /   {Current.Environment?.Cells.Length ?? 0:N0} cells",
        };
        root.Children.Add(title);
        _progress.Font = _font;
        _progress.TextColor = Color.White;
        _progress.TextSize = 15;
        _progress.TextAlignment = TextAlignment.Center;
        _progress.VerticalAlignment = VerticalAlignment.Top;
        _progress.Margin = new Thickness(0, 35, 0, 0);
        root.Children.Add(_progress);
        _inspect.VerticalAlignment = VerticalAlignment.Bottom;
        _inspect.Margin = new Thickness(0, 0, 0, 48);
        _message.VerticalAlignment = VerticalAlignment.Bottom;
        _message.Margin = new Thickness(0, 0, 0, 6);
        foreach (var text in new[] { _inspect, _message })
        {
            text.Width = 710;
            text.WrapText = true;
            text.TextAlignment = TextAlignment.Center;
            root.Children.Add(text);
        }
        _page.RootElement = root;

        StackPanel Panel(HorizontalAlignment side, int width)
        {
            var panel = new StackPanel { Orientation = Orientation.Vertical };
            root.Children.Add(new Border
            {
                Content = panel, BackgroundColor = Ink, Width = width, HorizontalAlignment = side,
                Padding = new Thickness(12, 12, 12, 12), CanBeHitByUser = true,
            });
            return panel;
        }

        void SelectTool(PaintTool tool)
        {
            _tool = tool;
            _planetPanel = PlanetPanel.None;
            _baselines = null;
            _pin = null;
            _showLayers = false;
            _erase = _polygon = false;
            CancelGesture();
            _refresh = true;
        }

        void Resize(float factor)
        {
            _brush = Math.Clamp(_brush * factor, 0.1f, 40);
            _refresh = true;
        }
    }

    private void LayersPanel(StackPanel panel)
    {
        Label(panel, $"World and scenario: {Current.Id}");
        EditLayer[] layers = [new(LayerKind.Land), new(LayerKind.States), new(LayerKind.Ownership, Current.Id),
            .. EditLayer.Grid(Current)];
        const int size = 8;
        _layerPage = Math.Min(_layerPage, (layers.Length - 1) / size);
        foreach (var layer in layers.Skip(_layerPage * size).Take(size))
        {
            var setting = _world.Display(layer);
            Label(panel, layer.Kind == LayerKind.Stations ? "Report cells" : layer.Effect ?? layer.Kind.ToString());
            var row = new UniformGrid { Columns = 3, Rows = 1 };
            Button(row, setting.Visible ? "Hide" : "Show", () => Set(setting with { Visible = !setting.Visible }), setting.Visible);
            Button(row, setting.Locked ? "Unlock" : "Lock", () => Set(setting with { Locked = !setting.Locked }), setting.Locked);
            Button(row, $"{setting.Opacity}%", () => Set(setting with { Opacity = setting.Opacity <= 25 ? 100 : setting.Opacity - 25 }));
            row.Children[1].SetGridColumn(1);
            row.Children[2].SetGridColumn(2);
            panel.Children.Add(row);
        }
        if (layers.Length > size)
            Button(panel, "More layers", () => { _layerPage = (_layerPage + 1) % ((layers.Length + size - 1) / size); _refresh = true; });
        Label(panel, "Click % to cycle opacity. Locked layers can still be inspected. Show a hidden layer before painting.");
        void Set(LayerSetting value)
        {
            _edits.SetDisplay(value);
            _refresh = true;
        }
    }

    private void Save()
    {
        _world.Save(_path);
        _backedUp = _world;
        _message.Text = $"Saved {_path}";
    }

    private void WorldPanel(StackPanel p)
    {
        if (_baselines is { } catalog)
        {
            var source = catalog[_baseline];
            Dropdown(p, $"Installed games ({_baseline + 1}/{catalog.Count})", catalog.Count, _baseline,
                i => $"{catalog[i].WorldId}  {catalog[i].DisplayName}", i => _baseline = i);
            Label(p, source.DisplayName, 19);
            Label(p, $"{source.WorldId} / {source.RadiusKm:N0} km");
            Label(p, Path.GetFileName(source.MapPath));
            Pair(p, "Previous", () => Browse(-1), "Next", () => Browse(1));
            var copy = Field(p, "New pack / scenario ID", SuggestId(source.WorldId, catalog));
            Button(p, "Create editable copy", () =>
            {
                var newId = copy.Text.Trim();
                CheckNewId(newId, catalog);
                var path = NewPath(newId);
                var project = WorldProject.Fork(source, newId);
                project.SaveCopy(path);
                Open(project, path);
            });
            Label(p, "Saves and opens a new project next to the current project. Installed files stay unchanged.");
            Button(p, "Back", () => { _baselines = null; _refresh = true; });
            return;

            void Browse(int delta)
            {
                _baseline = (_baseline + delta + catalog.Count) % catalog.Count;
                _refresh = true;
            }
        }
        Button(p, "Browse installed games", () =>
        {
            _baselines = WorldCatalog.Browse();
            _baseline = Math.Min(_baseline, _baselines.Count - 1);
            _refresh = true;
        });
        var file = Field(p, "Project path", _path);
        var files = new UniformGrid { Columns = 3, Rows = 1 };
        _browseProjects = () =>
        {
            var path = Path.GetFullPath(file.Text.Trim());
            BrowseFolder(Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path).Directory!);
        };
        Button(files, "Browse", _browseProjects);
        Button(files, "Open", () => LoadProject(file.Text.Trim()));
        Button(files, "Save as", () =>
        {
            var path = file.Text.Trim();
            _world.SaveCopy(path, _path);
            _path = path;
            _backedUp = _world;
            _message.Text = $"Saved {_path}";
        });
        files.Children[1].SetGridColumn(1);
        files.Children[2].SetGridColumn(2);
        p.Children.Add(files);
        Dropdown(p, "Project scenario", _world.Scenarios.Length, _scenario,
            i => $"{_world.Scenarios[i].Id}  {_world.Scenarios[i].Name}", i =>
        {
            _scenario = i;
            SetWorld();
        });
        var id = Field(p, "New pack / scenario ID", SuggestId(Current.Id, []));
        var km = Field(p, "Radius (km)", _world.RadiusKm.ToString(CultureInfo.InvariantCulture));
        var cols = Field(p, "Grid columns (0 = off)", (Current.Environment?.GridColumns ?? 0).ToString(CultureInfo.InvariantCulture));
        int Radius() => Number(km, 1, 800_000);
        int Columns() => Number(cols, 0, 360);
        Pair(p, "New globe", () =>
        {
            var newId = id.Text.Trim();
            CheckNewId(newId, []);
            Open(WorldProject.Create(newId, Radius(), Columns()), NewPath(newId));
        }, "Resize", () =>
            Edit(_world with { RadiusKm = Radius(), RebuildGrid = true }));
        Pair(p, "Replace grid", () =>
        {
            Edit(_world.ReplaceGrid(_scenario, Columns()));
            _message.Text = $"Replaced climate, report cells and effects in {(_world.Planetary ? "all scenarios" : "this scenario")}. Undo to restore.";
        }, "New planet", () =>
        {
            var newId = id.Text.Trim();
            CheckNewId(newId, WorldCatalog.Browse());
            var (radius, columns) = (Radius(), Columns());
            if (radius is < SimulatedWeatherSettings.MinRadiusKm or > SimulatedWeatherSettings.MaxRadiusKm)
                throw new InvalidDataException($"The weather of a planet can be simulated from {SimulatedWeatherSettings.MinRadiusKm} to {SimulatedWeatherSettings.MaxRadiusKm} km radius.");
            Open(WorldProject.CreatePlanetary(newId, radius, columns), NewPath(newId));
        });
        Label(p, "New globe: weather from climate presets. New planet: weather simulated from land, mountains and sun.");
        var name = Field(p, "Scenario name", Current.Name);
        var date = Field(p, "Start date", Current.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var output = Field(p, "Export folder", _output);
        Button(p, "Apply scenario and folder", () =>
        {
            var start = DateOnly.ParseExact(date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            _output = output.Text;
            Edit(_world.SetScenario(_scenario, Current with { Name = name.Text, StartDate = start }));
        });
        Pair(p, "Clone as ID", () =>
        {
            var newId = id.Text.Trim();
            CheckNewId(newId, WorldCatalog.Browse());
            _edits.Apply(_world.CloneScenario(_scenario, newId));
            _scenario = _world.Scenarios.Length - 1;
            SetWorld();
        }, "Delete...", () =>
        {
            var scenario = Current;
            var remaining = _world.DeleteScenario(_scenario);
            ConfirmDelete(p, $"Delete scenario {scenario.Name} ({scenario.Id})? Shared geography stays. You can undo this edit.", () =>
            {
                Edit(remaining);
                _message.Text = $"Deleted scenario {scenario.Id}. Undo to restore, or save to keep the change.";
            });
        });

        void BrowseFolder(DirectoryInfo directory)
        {
            var entries = WorldProject.Browse(directory);
            Dropdown(p, $"Projects: {directory.Name}", entries.Count, -1,
                i => entries[i].FullName == directory.Parent?.FullName ? ".. (parent folder)" :
                    entries[i] is DirectoryInfo ? $"[{entries[i].Name}]" : WorldProject.IsAutosave(entries[i].Name)
                        ? $"Backup: {Path.GetFileNameWithoutExtension(entries[i].Name)}" : entries[i].Name,
                i =>
                {
                    if (entries[i] is DirectoryInfo folder) BrowseFolder(folder);
                    else LoadProject(entries[i].FullName);
                }, delete: i =>
                {
                    var entry = entries[i];
                    if (entry is not FileInfo) throw new InvalidDataException("Highlight a project or backup, not a folder.");
                    var backup = WorldProject.IsAutosave(entry.Name);
                    var prompt = backup
                        ? $"Delete backup {entry.FullName}? It may contain unsaved edits. The main project will not change."
                        : $"Delete project {entry.FullName}? Autosaves stay untouched.";
                    ConfirmDelete(p, prompt + " The file will be renamed with a .deleted suffix.", () =>
                    {
                        if (backup) WorldProject.DeleteAutosave(entry.FullName, _path);
                        else WorldProject.DeleteProject(entry.FullName, _path);
                        _message.Text = $"Deleted {entry.Name}. Rename the .deleted file to restore it.";
                        BrowseFolder(directory);
                    });
                });
        }

        void LoadProject(string path)
        {
            // Open backs up the outgoing edits. Never replace the file we're about to recover.
            if (!ReferenceEquals(_world, _backedUp) && Path.GetFullPath(path).Equals(Path.GetFullPath(_path + ".autosave"),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new IOException("Save your current edits before opening this backup.");
            Open(WorldProject.Load(path), path);
        }

        bool InUse(string value, IReadOnlyList<WorldAssetInfo> installed) =>
            _world.Scenarios.Any(s => s.Id.Equals(value, StringComparison.OrdinalIgnoreCase)) ||
            installed.Any(s => s.WorldId.Equals(value, StringComparison.OrdinalIgnoreCase));

        string SuggestId(string source, IReadOnlyList<WorldAssetInfo> installed)
        {
            var value = source + "_copy";
            for (var suffix = 2; InUse(value, installed) || Taken(ProjectPath(value)); suffix++)
                value = $"{source}_copy{suffix}";
            return value;
        }

        void CheckNewId(string value, IReadOnlyList<WorldAssetInfo> installed)
        {
            if (string.IsNullOrWhiteSpace(value) || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                throw new InvalidDataException("Choose a new ID with letters, digits, '-' or '_'.");
            if (InUse(value, installed))
                throw new InvalidDataException("Scenario ID already in use. Choose another ID.");
        }

        string ProjectPath(string value) => Path.Combine(Path.GetDirectoryName(_path) ?? "", $"{value}.world.json");
        static bool Taken(string path) => Path.Exists(path) || Path.Exists(path + ".autosave");

        string NewPath(string value)
        {
            var path = ProjectPath(value);
            if (Taken(path)) throw new IOException("Project or backup exists. Choose another ID.");
            return path;
        }

        void Open(WorldProject project, string path)
        {
            Recover();
            _baselines = null;
            _pin = null;
            _edits = new(project);
            _options = null;
            _state = _country = _scenario = _normal = _layer = 0;
            _mapZoom = 1;
            _mapCenter = Vector2.Zero;
            _atlas.Invalidate();
            _path = path;
            SetWorld(true);
            _backedUp = File.Exists(path) ? project : null;
            if (project.Source == "grid4") _orbit.FocusLocation(1, 1);
            else _orbit.Focus(0);
            _message.Text = WorldProject.IsAutosave(path)
                ? "Opened a recovery backup. Use Save as to keep a separate project."
                : $"Editing {path}";
        }
    }

    private void StatesPanel(StackPanel p)
    {
        if (_world.Planetary && _tool == PaintTool.Land)
            Button(p, _unassigned ? "Mask only (unassigned)" : "Mask + state", () =>
            {
                _unassigned = !_unassigned;
                _refresh = true;
            });
        var state = _world.States[_state];
        StateDropdown(p);
        var name = Field(p, "State name", state.Name);
        var population = Field(p, "Population", state.Population.ToString(CultureInfo.InvariantCulture));
        Button(p, "Apply state", () =>
        {
            var residents = long.Parse(population.Text, NumberStyles.None, CultureInfo.InvariantCulture);
            Edit(_world with { States = _world.States.SetItem(_state, state with { Name = name.Text, Population = residents }) });
        });
        Button(p, "Add state", () =>
        {
            Edit(_world.AddState($"State {_world.NextId}", 0));
            _state = _world.States.Length - 1;
        });
        if (state.Shape == null && _world.States.Length > 1)
            Button(p, "Remove empty state", () =>
            {
                if (_world.Scenarios.Any(s => s.Countries.Any(n => n.Capital == state.Id)))
                    throw new InvalidDataException("Move its capital first.");
                Edit(_world with { States = _world.States.RemoveAt(_state),
                    Scenarios = [.. _world.Scenarios.Select(s => s with
                        { Countries = [.. s.Countries.Select(n => n with { Owns = n.Owns.Remove(state.Id) })] })] });
            });
        Label(p, _tool switch
        {
            PaintTool.Ocean => "Erase land from any state. Paint inside an island to make a lake.",
            PaintTool.States => "Paint existing land into this state. Coastlines stay fixed.",
            _ when _world.Planetary && _unassigned => "Add physical land without changing state boundaries.",
            _ => "Paint into this state, including over water. Overlapping land changes state.",
        });
        Label(p, "Shift-click to pick a state. Right drag to orbit. Wheel to zoom.");
    }

    private void StateDropdown(StackPanel panel) => Dropdown(panel, "State", _world.States.Length, _state,
        i => $"#{_world.States[i].Id}  {_world.States[i].Name}", i => _state = i);

    private void CountriesPanel(StackPanel p)
    {
        var country = Current.Countries[_country];
        var state = _world.States[_state];
        Dropdown(p, "Country", Current.Countries.Length, _country,
            i => $"{Current.Countries[i].Tag}  {Current.Countries[i].Name}", i => _country = i);
        Label(p, country.Capital == 0 ? "No capital" : $"Capital: #{country.Capital}");
        var tag = Field(p, "Tag", country.Tag);
        var name = Field(p, "Name", country.Name);
        Pair(p, "Rename", () => Edit(_world.SetScenario(_scenario, Current with
        {
            Countries = Current.Countries.SetItem(_country, country with { Tag = tag.Text, Name = name.Text }),
        })), "Add country", () =>
        {
            if (Current.Countries.Any(n => n.Tag.Equals(tag.Text, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Enter a new tag first.");
            Edit(_world.SetScenario(_scenario, Current with { Countries = Current.Countries.Add(new(tag.Text, name.Text, 0, [])) }));
            _country = Current.Countries.Length - 1;
        });
        Button(p, _erase ? "Map click: unassign" : $"Map click: assign to {country.Tag}", () => { _erase = !_erase; _refresh = true; });
        StateDropdown(p);
        var owner = Current.Countries.FirstOrDefault(n => n.Owns.Contains(state.Id));
        Label(p, owner == null ? "Unowned" : $"Owner: {owner.Name} ({owner.Tag})");
        Button(p, "Make selected capital", () => Edit(_world.Assign(_scenario, state.Id, _country, true)));
        Label(p, "Shift-click or search for a state to select it without changing ownership.");
    }

    private static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);

    private void GroundPanel(StackPanel p)
    {
        var planet = _world.Planet!;
        Button(p, "Planet settings", () => OpenPlanet(PlanetPanel.Planet));
        Label(p, "Green land, tan highlands. The climate follows from land, heights, sea and sun.");
        var elevation = Field(p, "Height (m)", _elevation.ToString(CultureInfo.InvariantCulture));
        Button(p, "Paint height", () => Select(SurfaceBrush.Elevation), _surfaceBrush == SurfaceBrush.Elevation);
        if (!planet.Grounds.IsEmpty)
        {
            _ground = Math.Min(_ground, planet.Grounds.Length - 1);
            Dropdown(p, "Ground", planet.Grounds.Length, _ground, i => planet.Grounds[i].Name, i => _ground = i);
            var ground = planet.Grounds[_ground];
            Button(p, "Paint ground", () => Select(SurfaceBrush.Ground), _surfaceBrush == SurfaceBrush.Ground);
            var read = GroundFields(p, ground);
            Button(p, $"Change {ground.Name}", () => Edit(_world.ChangeGround(read())));
        }
        Button(p, "New ground", () => OpenPlanet(PlanetPanel.NewGround));
        Button(p, "Reset to usual land", () => Select(SurfaceBrush.Reset), _surfaceBrush == SurfaceBrush.Reset);

        void Select(SurfaceBrush brush)
        {
            _elevation = Number(elevation, 1, PlanetSpec.MaxHeightM);
            _surfaceBrush = brush;
            _refresh = true;
        }
    }

    private Func<Ground> GroundFields(StackPanel p, Ground ground)
    {
        var reflects = Field(p, "Sunlight reflected (0.02..0.9)", Text(ground.Reflects));
        var water = Field(p, "Room for water (1..500 mm)", Text(ground.SoilWaterMm));
        var heat = Field(p, "Heat storage (0.2..5, soil = 1)", Text(ground.HeatStorage));
        var plants = Field(p, "Plants can grow (yes / no)", ground.Plants ? "yes" : "no");
        return () => ground with
        {
            Reflects = Read(reflects), SoilWaterMm = Read(water), HeatStorage = Read(heat), Plants = YesNo(plants),
        };
    }

    private static bool YesNo(EditText input) => input.Text.Trim().ToLowerInvariant() switch
    {
        "yes" => true,
        "no" => false,
        _ => throw new InvalidDataException($"{input.Name}: enter yes or no."),
    };

    private void MountainsPanel(StackPanel p)
    {
        if (RangeTool)
        {
            var crest = Field(p, "Crest above sea level (m)", _crest.ToString(CultureInfo.InvariantCulture));
            var width = Field(p, "From crest to foot (km)", _halfWidth.ToString(CultureInfo.InvariantCulture));
            Button(p, "Set mountain brush", () => (_crest, _halfWidth) = (Number(crest, 300, PlanetSpec.MaxHeightM), Number(width, 50, 1000)));
            Label(p, "Set the brush, click a line along the crest, then Apply. Mountains only rise from land. Wind has to climb them, so rain falls on one side.");
        }
        var ranges = _world.Planet!.Mountains;
        if (ranges.IsEmpty) Label(p, "No mountains yet.");
        else
        {
            _range = Math.Min(_range, ranges.Length - 1);
            Dropdown(p, "Mountains", ranges.Length, _range, i => $"{ranges[i].Name}  {ranges[i].CrestM} m", i => _range = i);
            var name = Field(p, "Name", ranges[_range].Name);
            Pair(p, "Rename", () => Edit(_world.RenameRange(ranges[_range].Name, name.Text.Trim())), "Remove", () => Edit(_world.RemoveRange(ranges[_range].Name)));
        }
        Button(p, "Mark report cells", () => SelectReports());

        void SelectReports()
        {
            _tool = PaintTool.Reports;
            CancelGesture();
            _refresh = true;
        }
    }

    private void ClimatePanel(StackPanel p)
    {
        if (_world.Planetary)
        {
            GroundPanel(p);
            return;
        }
        if (Profile.Simulation.PhysicsFirst)
        {
            Label(p, Profile.Simulation.ClimateBaseline ? "Physics comparison enabled." : "Physics only. Presets are reference values.");
            Button(p, "Use predefined only", () => Edit(_world.UsePredefinedWeather(_scenario)));
        }
        else Label(p, "Predefined climate", 18);

        var normal = Profile.Normals[_normal];
        var value = normal.Months[_month];
        Dropdown(p, "Climate preset", Profile.Normals.Length, _normal, i => Profile.Normals[i].Id, i => _normal = i);
        var label = Field(p, "New preset name", $"Zone-{Profile.Normals.Length + 1}");
        Button(p, "Duplicate as new preset", () =>
        {
            if (Profile.Normals.Any(n => n.Id == label.Text)) throw new InvalidDataException("Choose a unique preset name.");
            Change(Profile with { Normals = Profile.Normals.Add(normal with { Id = label.Text }) });
            _normal = Profile.Normals.Length - 1;
        });
        Dropdown(p, "Month", 12, _month, i => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(i + 1), i => _month = i);
        var temp = Field(p, "Mean temperature (C)", (value.TemperatureC10 / 10m).ToString(CultureInfo.InvariantCulture));
        var rain = Field(p, "Monthly precipitation (mm)", (value.PrecipitationMm10 / 10m).ToString(CultureInfo.InvariantCulture));
        Pair(p, "Apply month", () => Apply(false), "All months", () => Apply(true));
        Label(p, "Paint a whole cell or Shift-click to sample. Blue shows water, not a separate preset. Duplicate before editing a shared preset locally.");

        void Apply(bool all)
        {
            var item = new MonthlyNormal(Tenths(temp), Tenths(rain));
            if (item.TemperatureC10 is < -1000 or > 600 || item.PrecipitationMm10 is < 0 or > 100000)
                throw new InvalidDataException("Use -100..60 C and 0..10000 mm.");
            var months = all ? Enumerable.Repeat(item, 12).ToImmutableArray() : normal.Months.SetItem(_month, item);
            Change(Profile with { Normals = Profile.Normals.SetItem(_normal, normal with { Months = months }) });
        }
        static int Tenths(EditText text) => (int)Math.Round(decimal.Parse(text.Text, CultureInfo.InvariantCulture) * 10);
    }

    private void EffectsPanel(StackPanel p)
    {
        var effect = Profile.Layers.ElementAtOrDefault(_layer);
        if (effect == null) Label(p, "No effects yet. Choose a template below.");
        if (effect != null)
        {
            Dropdown(p, "Effect", Profile.Layers.Length, _layer, i => Profile.Layers[i].Id, i => _layer = i);
            Button(p, "Remove effect", () => Change(Profile with { Layers = Profile.Layers.RemoveAt(_layer),
                    Bindings = [.. Profile.Bindings.Where(b => b.LayerId != effect.Id)] }));
            var weight = Field(p, "Strength %", (effect.WeightE6 / 10000).ToString(CultureInfo.InvariantCulture));
            var region = Field(p, "Region (blank = global)", effect.Region ?? "");
            Button(p, "Apply strength and scope", () => Change(Profile with { Layers = Profile.Layers.SetItem(_layer,
                effect with { WeightE6 = Number(weight, 0, 100) * 10000, Region = string.IsNullOrWhiteSpace(region.Text) ? null : region.Text }) }));
        }
        Dropdown(p, "New effect template", EffectTypes.Length, _effectType, i => EffectTypes[i], i => _effectType = i);
        var shift = Field(p, "New effect (milli-C)", "-3000");
        int Amount() => Number(shift, -30000, 30000);
        var id = $"layer-{Profile.Layers.Length + 1}";
        while (Profile.Layers.Any(l => l.Id == id)) id += "-new";
        Button(p, "Add effect", () => Add(_effectType switch
        {
            0 => new DecayingField
            {
                Id = id, LabelKey = "environment.residue", Version = 1, BodyId = 0, Cadence = "daily",
                CapacityUnitsPerCell = 1000, DecayE6 = 5000, SpreadE6 = 10000, AtCapacity = new(Amount()),
            },
            1 => new PeriodicCurve
            {
                Id = id, LabelKey = "environment.glacial", Version = 1, BodyId = 0, Cadence = "yearly",
                InitialPhaseYears = 50, ReferencePhaseYears = 0, PeriodYears = 100, Knots = [new(0, 0), new(50, Amount()), new(100, 0)],
            },
            2 => new LaggedStock
            {
                Id = id, LabelKey = "environment.carbon", Version = 1, BodyId = 0, Cadence = "monthly",
                ReferenceTonnes = 1000, InitialTonnes = 2000, MonthlyUptakeTonnes = 0, InitialResponseMC = 0,
                ResponseMonths = 12, Knots = [new(1000, 0), new(2000, Amount())],
            },
            _ => throw new InvalidDataException("Unknown effect template."),
        }));
        if (effect != null)
        {
            var subject = effect is DecayingField && !_mask ? "deposits" : "mask";
            if (effect is DecayingField)
                Button(p, _mask ? "Switch to deposits" : "Switch to mask", () => { _mask = !_mask; _refresh = true; });
            Button(p, $"{(_erase ? "Erase" : "Paint")} {subject}", () => { _erase = !_erase; _refresh = true; });
            if (effect.CellIds != null)
                Button(p, "Clear mask", () => Change(Profile with { Layers = Profile.Layers.SetItem(_layer,
                    effect is TimedForce timed ? timed with { CellIds = null, StrengthsE6 = null } : effect with { CellIds = null }) }));
            Label(p, "A mask limits this layer to painted cells. Deposits seed a spreading field.");
        }
        void Add(EnvironmentLayer rule)
        {
            Change(Profile with { Layers = Profile.Layers.Add(rule) });
            _layer = Profile.Layers.Length - 1;
        }
    }

    private void PreviewPanel(StackPanel p)
    {
        if (Current.Environment == null)
        {
            Label(p, "Set a global grid in World.");
            return;
        }
        Pair(p, "Temperature", Temperature, _world.Planetary ? "Rain + wind" : "Precipitation", Precipitation);
        Label(p, !_precipitationView ? "Daily mean temperature (C)" : _world.Planetary ? "Rain + snow. Dark to blue: 0-20 mm/day. Gold arrows: wind." :
            "Rain + snow. Dark to blue: 0-20 mm/day.");
        void Precipitation()
        {
            _precipitationView = true;
            _dirty = _refresh = true;
        }
        void Temperature()
        {
            _precipitationView = false;
            _dirty = _refresh = true;
        }
        if (Profile.Simulation is { ClimateBaseline: true, PhysicsFirst: true })
            Pair(p, "Predefined", () => SelectView(false), "Physics", () => SelectView(true));
        void SelectView(bool physics)
        {
            _physicsView = physics;
            _dirty = true;
        }
        var seed = Field(p, "Seed", (_options?.Seed ?? (_world.Planetary ? 42UL : 7UL)).ToString(CultureInfo.InvariantCulture));
        var days = Field(p, "Days after start", (_options?.Days ?? (_world.Planetary ? 10 : 365)).ToString(CultureInfo.InvariantCulture));
        if (_world.Planetary)
        {
            var file = StartingWeatherFile.PathFor(_world, _path);
            var start = StartingWeatherFile.Find(_world, _path);
            Label(p, start == null ? "This land has no starting weather yet. Preview and export need it." : "Starting weather is ready.");
            Button(p, "Preview", () => Run(new(Seed(), Number(days, 0, 3660), true)
            {
                StartingWeather = start ?? throw new InvalidDataException("Make starting weather first."),
            }));
            var years = Field(p, "Years to simulate (1-100)", start == null ? "10" : "3");
            Button(p, "Make starting weather", () => Run(new(Seed(), 0, true)
            {
                StartingWeather = start, StartingYears = Number(years, 1, 100), SaveStartingWeather = file, UseGpu = true,
            }));
            Label(p, "It runs in the background: about a minute for each year on a graphics card, five without. Painting land, heights or mountains stops it.");
        }
        else Pair(p, "With effects", () => Preview(true), "Without", () => Preview(false));
        Button(p, "Rebuild all", () => { _atlas.Invalidate(); SetWorld(true); });
        Label(p, (_precipitationView ? "" : "Blue -20 C to red 35 C. ") +
            "Hover to inspect simulated conditions. A preview never changes the project.");
        ulong Seed() => ulong.Parse(seed.Text, CultureInfo.InvariantCulture);
        void Preview(bool effects) => Run(new(Seed(), Number(days, 0, 3660), effects));
        void Run(PreviewOptions options)
        {
            _options = options;
            _preview = null;
            ScheduleBuild();
            _dirty = true;
        }
    }

    private void OpenPlanet(PlanetPanel panel)
    {
        _planetPanel = panel;
        _refresh = true;
    }

    private static double Read(EditText input) =>
        double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
            ? n : throw new InvalidDataException($"{input.Name}: enter a finite number.");

    private void PlanetSettingsPanel(StackPanel panel)
    {
        Button(panel, "Back", () => OpenPlanet(PlanetPanel.None));
        var planet = _world.Planet!;
        if (_planetPanel == PlanetPanel.NewGround)
        {
            Label(panel, "New ground", 18);
            var name = Field(panel, "Name", "");
            var read = GroundFields(panel, planet.Grounds.IsEmpty ? Ground.Sand : planet.Grounds[Math.Min(_ground, planet.Grounds.Length - 1)]);
            Button(panel, "Create", () =>
            {
                Edit(_world.AddGround(read() with { Name = name.Text.Trim() }));
                _ground = _world.Planet!.Grounds.Length - 1;
                _surfaceBrush = SurfaceBrush.Ground;
            });
            return;
        }
        var w = planet.Weather;
        var year = Field(panel, "Year (30..5000 days of 24 hours)", Text(planet.YearDays));
        var day = Field(panel, "Noon to noon (12..240 hours)", Text(w.DayHours));
        var gravity = Field(panel, "Gravity (6..14 m/s2)", Text(w.Gravity));
        var tilt = Field(panel, "Axial tilt (0..45 degrees)", Text(w.AxialTilt));
        var sun = Field(panel, "Sunlight (1225..1500 W/m2)", Text(w.SunlightWm2));
        var co2 = Field(panel, "CO2 (100..5000 ppm)", Text(w.Co2Ppm));
        var height = Field(panel, "Usual height of land (m)", Text(planet.LandHeightM));
        var storms = Field(panel, "Hurricanes (yes / no)", w.Hurricanes ? "yes" : "no");
        Button(panel, "Apply planet", () => Edit(_world.SetPlanet(Number(year, 30, 5000), Number(height, 1, PlanetSpec.MaxHeightM), w with
        {
            DayHours = Read(day), Gravity = Read(gravity), AxialTilt = Read(tilt), SunlightWm2 = Read(sun), Co2Ppm = Read(co2), Hurricanes = YesNo(storms),
        })));
        Button(panel, "Like Earth", () => Edit(_world.SetPlanet(365, planet.LandHeightM, SimulatedWeatherSettings.EarthLike)));
        Label(panel, $"Radius {_world.RadiusKm} km: change it in World. After a change, make starting weather again, or the old weather adapts during the game.");
    }

    private static int Number(EditText field, int min, int max) =>
        int.TryParse(field.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n : throw new InvalidDataException($"{field.Name}: enter {min}..{max}.");

    private void Label(StackPanel panel, string label, int size = 16) => panel.Children.Add(new TextBlock
    {
        Font = _font, Text = label, TextSize = size, TextColor = size > 16 ? Gold : new(191, 211, 228),
        Margin = new Thickness(0, 4, 0, 3), WrapText = true,
    });

    private EditText Field(StackPanel panel, string label, string value)
    {
        Label(panel, label);
        var field = new EditText
        {
            Name = label, Text = value, Font = _font, TextSize = 17, TextColor = Color.White, CaretColor = Gold,
            BackgroundColor = new Color(5, 15, 26), MaxLines = 1, Height = 28, MaxLength = 240,
        };
        _fields.Add(field);
        panel.Children.Add(field);
        return field;
    }

    private void Pair(StackPanel panel, string first, Action a, string second, Action b)
    {
        var row = new UniformGrid { Columns = 2, Rows = 1 };
        Button(row, first, a);
        Button(row, second, b);
        row.Children[1].SetGridColumn(1);
        panel.Children.Add(row);
    }

    private void Button(Panel panel, string label, Action click, bool selected = false)
    {
        var button = new Button
        {
            Name = label, Height = 31, Margin = new Thickness(1, 2, 1, 2), ClickMode = ClickMode.Release,
            Padding = new Thickness(0, 0, 0, 0),
            Content = new Border
            {
                BackgroundColor = selected ? new Color(35, 109, 118) : new Color(32, 57, 84),
                Content = new TextBlock { Text = label, Font = _font, TextSize = 16, TextColor = selected ? Gold : Color.White,
                    TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        button.Click += (_, _) => Perform(click);
        panel.Children.Add(button);
    }
}
