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
    private enum HeatPanel { None, Planet, Land, Ocean, Field, Materials, NewMaterial }
    private HeatPanel _heatPanel;
    private int _libraryIndex;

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
            var path = PackExporter.Export(_world, Path.Combine(Path.GetDirectoryName(_path) ?? "", _output));
            _message.Text = $"Exported {path}";
        });
        if (RangeTool)
        {
            Pair(left, "Back one", () =>
            {
                if (_vertices.Count > 0) _vertices.RemoveAt(_vertices.Count - 1);
                _dirty = true;
            }, "Apply", () => Edit(_world.DrawRange(_scenario, _vertices, _edgeLift, _edgeBlock)));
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
        else if (_heatPanel is HeatPanel.Materials or HeatPanel.NewMaterial) WorldPanel(right);
        else if (_heatPanel != HeatPanel.None && _world.Planetary) ThermalPanel(right);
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
            case PaintTool.Effects when Current.Environment != null: EffectsPanel(right); break;
            default:
                if (Current.Environment?.GridColumns == null)
                    Label(right, "Set a global grid in World.");
                else if (_tool == PaintTool.Climate) ClimatePanel(right);
                else if (_tool == PaintTool.Weather)
                {
                    var winds = Profile.Simulation.PhysicsFirst ? WindsWithEdges : Winds;
                    if (!RangeTool) Dropdown(right, "Weather preset", winds.Length, _wind, i => winds[i], i => _wind = i);
                    if (RangeTool || (WindInput)_wind is WindInput.EastEdge or WindInput.NorthEdge)
                    {
                        var block = Field(right, "Cross-flow blocking %", _edgeBlock.ToString(CultureInfo.InvariantCulture));
                        var lift = Field(right, RangeTool ? "Crest above sea level (m)" : "Lift (metres)", _edgeLift.ToString(CultureInfo.InvariantCulture));
                        Button(right, "Set edge brush", () =>
                            (_edgeBlock, _edgeLift) = (Number(block, 0, 100), Number(lift, 0, 9000)));
                        Label(right, RangeTool
                            ? "Set the brush, then click a line across links and Apply. Gold shows ridges. Set both to 0 to reset crossed edges to generated relief."
                            : "Physics only. Paint the chosen edge of each cell. Set both to 0 to erase. Gold marks edge owners.");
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
            _heatPanel = HeatPanel.None;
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
        if (_heatPanel is HeatPanel.Materials or HeatPanel.NewMaterial)
        {
            MaterialsPanel(p, (newId, radius, columns) =>
            {
                CheckNewId(newId, WorldCatalog.Browse());
                Open(WorldProject.CreatePlanetary(newId, radius, columns), NewPath(newId));
                _libraryIndex = 0;
                OpenHeat(HeatPanel.Materials);
            });
            return;
        }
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
            _world.SaveCopy(path);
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
            _message.Text = "Replaced climate, report cells and effects in this scenario. Undo to restore.";
        }, "Materials", () =>
        {
            _libraryIndex = 0;
            OpenHeat(HeatPanel.Materials);
        });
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

    private void MaterialsPanel(StackPanel panel, Action<string, int, int> createPlanet)
    {
        var library = _world.Planetary ? Profile.Materials : SurfaceMaterial.EarthLike;
        var selected = library[_libraryIndex];
        if (_heatPanel == HeatPanel.NewMaterial)
        {
            var template = selected.Ocean ? SurfaceMaterial.EarthLike[0] : selected;
            Label(panel, $"New land material from {template.Id}", 18);
            var id = Field(panel, "Unique ID", "");
            var label = Field(panel, "Label key (optional)", "");
            EditText Value(string name, double value) => Field(panel, name, value.ToString(CultureInfo.InvariantCulture));
            var albedo = Value("Albedo (0..1)", template.Albedo);
            var capacity = Value("Heat capacity (J/m2/K)", template.HeatCapacityJm2K);
            var evaporation = Value("Evaporation (0..3)", template.EvaporationFactor);
            var drag = Value("Wind drag (0..1)", template.WindDrag);
            var soil = Value("Soil capacity (mm)", template.SoilCapacityMm);
            var roots = Value("Root access (0..1)", template.RootAccessFactor);
            Label(panel, "Adds to all scenarios. ID: letters, digits, dot, dash or underscore.");
            Pair(panel, "Cancel", () => OpenHeat(HeatPanel.Materials), "Create", () =>
            {
                var key = id.Text.Trim();
                var material = template with
                {
                    Id = key, LabelKey = string.IsNullOrWhiteSpace(label.Text) ? $"material.{key}" : label.Text.Trim(),
                    Albedo = Read(albedo), HeatCapacityJm2K = Number(capacity, Profile.Planet == null ? 1000 : 2_000_000, 1_000_000_000),
                    EvaporationFactor = Read(evaporation), WindDrag = Read(drag),
                    SoilCapacityMm = Number(soil, 1, 10000), RootAccessFactor = Read(roots),
                };
                Edit(_world.AddMaterial(material));
                _libraryIndex = Profile.Materials.Length - 1;
                _material = Profile.Materials.Count(m => !m.Ocean) - 1;
                OpenHeat(HeatPanel.Materials);
                _message.Text = $"Created {key}. Choose Paint material to use it in {Current.Id}.";
            });
            return;
        }

        Button(panel, "Back to World", () => OpenHeat(HeatPanel.None));
        Dropdown(panel, _world.Planetary ? $"Materials in {Current.Id}" : "Planetary defaults", library.Length,
            _libraryIndex, i => $"{library[i].Id}  {library[i].LabelKey}", i => _libraryIndex = i);
        Label(panel, selected.Id, 18);
        Label(panel, $"{(selected.Ocean ? "Ocean" : "Land")} / {selected.LabelKey}");
        Label(panel, $"Albedo {selected.Albedo} / heat capacity {selected.HeatCapacityJm2K} J/m2/K");
        Label(panel, $"Evaporation {selected.EvaporationFactor} / wind drag {selected.WindDrag}");
        Label(panel, $"Soil {selected.SoilCapacityMm} mm / root access {selected.RootAccessFactor}");
        if (!_world.Planetary)
        {
            Label(panel, "This project uses presets. Create a separate blank planetary globe to paint materials. Your current project is not converted.");
            var id = Field(panel, "New planetary project ID", _world.Id + "_planet");
            var columns = Field(panel, "Grid columns (even, 4..360)", "24");
            Button(panel, "New planetary globe", () => createPlanet(id.Text.Trim(), _world.RadiusKm, Number(columns, 4, 360)));
            return;
        }
        if (_world.InheritedMaterials?.Contains(selected.Id) == true) Label(panel, "Inherited from a pack (read-only).");
        if (selected.Effects != null) Label(panel, "Includes thermal effects. A copy keeps these effects.");
        if (selected.Ocean) Label(panel, "Open water uses this material automatically.");
        else Button(panel, "Paint material", () =>
        {
            _material = library.Take(_libraryIndex).Count(m => !m.Ocean);
            _surfaceBrush = SurfaceBrush.Material;
            _tool = PaintTool.Climate;
            OpenHeat(HeatPanel.None);
        });
        Button(panel, "New land material", () => OpenHeat(HeatPanel.NewMaterial));
    }

    private void ClimatePanel(StackPanel p)
    {
        if (_world.Planetary)
        {
            Button(p, Profile.Planet == null ? "Enable planetary heat" : "Planet settings", () => OpenHeat(HeatPanel.Planet));
            Label(p, "Blue ocean, green land, tan highlands. * = override. Open water uses the ocean material.");
            var materials = Profile.Materials.Where(m => !m.Ocean).ToArray();
            _material = Math.Min(_material, materials.Length - 1);
            Dropdown(p, "Land material", materials.Length, _material, i => materials[i].Id, i => _material = i);
            var m = materials[_material];
            Label(p, $"Soil {m.SoilCapacityMm} mm / roots {m.RootAccessFactor} / evaporation {m.EvaporationFactor}");
            Label(p, $"Albedo {m.Albedo} / drag {m.WindDrag} / {m.HeatCapacityJm2K} J/m2/K");
            if (Profile.Planet != null)
                Pair(p, "Land heat", () => OpenHeat(HeatPanel.Land), "Ocean heat", () => OpenHeat(HeatPanel.Ocean));
            var elevation = Field(p, "Regional elevation (m)", _elevation.ToString(CultureInfo.InvariantCulture));
            Button(p, "Paint elevation", () => Select(SurfaceBrush.Elevation), _surfaceBrush == SurfaceBrush.Elevation);
            Button(p, "Paint material", () => Select(SurfaceBrush.Material), _surfaceBrush == SurfaceBrush.Material);
            Button(p, "Reset to generated", () => Select(SurfaceBrush.Reset), _surfaceBrush == SurfaceBrush.Reset);
            var path = Field(p, "Import material library", "materials.json");
            Button(p, "Add materials", () => Change(Profile.AddLandMaterials(EnvironmentProfile.ReadMaterials(path.Text))));
            void Select(SurfaceBrush brush)
            {
                _elevation = Number(elevation, 0, 9000);
                _surfaceBrush = brush;
                _refresh = true;
            }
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
            if (effect is DecayingField && Profile.Planet != null)
                Button(p, "Heat at capacity", () => OpenHeat(HeatPanel.Field));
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
        if (Profile.Planet != null)
        {
            Pair(p, "Air", () => Surface(false), "Surface", () => Surface(true));
            Button(p, "Wind + precipitation", Precipitation, _precipitationView);
            Label(p, _precipitationView ? "Gold arrows: wind direction. Dark to blue: 0-20 mm/day." :
                _surfaceView ? "Surface temperature (C)" : "Air temperature (C)");
        }
        else
        {
            Pair(p, "Temperature", () => Surface(false), "Precipitation", Precipitation);
            Label(p, _precipitationView ? "Rain + snow. Dark to blue: 0-20 mm/day." : "Daily mean temperature (C)");
        }
        void Precipitation()
        {
            _precipitationView = true;
            _dirty = _refresh = true;
        }
        void Surface(bool surface)
        {
            _precipitationView = false;
            _surfaceView = surface;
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
        var days = Field(p, "Days after start", (_options?.Days ?? 365).ToString(CultureInfo.InvariantCulture));
        Pair(p, "With effects", () => Preview(true), "Without", () => Preview(false));
        if (Current.Environment is { Planet: not null, Layers.IsEmpty: true, Bindings.IsEmpty: true })
        {
            var cycles = Field(p, "Max spin-up cycles (2-100)", (_options is { SpinUpCycles: > 0 } warm ? warm.SpinUpCycles : 12).ToString(CultureInfo.InvariantCulture));
            Button(p, "Run spin-up", () => Preview(true, Number(cycles, 2, 100)));
            if (_spinUp is { Initial: { } initial } result)
                Button(p, $"Export warmed (seed {initial.Seed})", () =>
                {
                    if (_spinUp != result || _builds.Busy || seed.Text != initial.Seed.ToString(CultureInfo.InvariantCulture))
                        throw new InvalidDataException("Run spin-up with the current seed before exporting.");
                    var folder = Path.Combine(Path.GetDirectoryName(_path) ?? "", _output);
                    _message.Text = $"Exported {PackExporter.ExportWarmed(_world, folder, Current.Id, result)}";
                });
        }
        Button(p, "Rebuild all", () => { _atlas.Invalidate(); SetWorld(true); });
        Label(p, (_precipitationView ? "" : "Blue -20 C to red 35 C. ") +
            "Hover to inspect simulated conditions. A preview never changes the project.");
        void Preview(bool effects, int spinUpCycles = 0)
        {
            _options = new(ulong.Parse(seed.Text, CultureInfo.InvariantCulture), Number(days, 0, 3660), effects)
                { SpinUpCycles = spinUpCycles };
            _preview = null;
            ScheduleBuild();
            _dirty = true;
        }
    }

    private void OpenHeat(HeatPanel panel)
    {
        _heatPanel = panel;
        _refresh = true;
    }

    private static double Read(EditText input) =>
        double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
            ? n : throw new InvalidDataException($"{input.Name}: enter a finite number.");

    private void ThermalPanel(StackPanel panel)
    {
        EditText Value(string name, double value) => Field(panel, name, value.ToString(CultureInfo.InvariantCulture));
        void Apply(EnvironmentProfile changed)
        {
            Change(changed);
            OpenHeat(HeatPanel.None);
        }
        Button(panel, "Back", () => OpenHeat(HeatPanel.None));
        if (_heatPanel == HeatPanel.Planet)
        {
            var planet = Profile.Planet ?? new();
            var day = Value("Day (12..48 hours)", planet.DayHours);
            var year = Value("Year (30..5000 local days)", planet.YearDays);
            var tilt = Value("Axial tilt (degrees)", planet.AxialTilt);
            var sun = Value("Solar irradiance (W/m2)", planet.SolarIrradiance);
            var direction = Value("Rotation (+1 or -1)", planet.Direction);
            var pressure = Value("Reference pressure (hPa)", planet.ReferencePressureHpa);
            var greenhouse = Value("Greenhouse (0..0.75)", planet.Greenhouse);
            Label(panel, $"Radius {_world.RadiusKm} km (World). 24 h / 365 d uses Gregorian seasons. Other cycles start at the scenario epoch.");
            Button(panel, "Apply planet", () =>
            {
                var value = new PlanetSettings(Number(day, 12, 48), Number(year, 30, 5000), Read(tilt), Read(sun),
                    Number(direction, -1, 1), Read(pressure), Read(greenhouse), _world.RadiusKm);
                value.Validate(Current.Id);
                Apply(Profile with { Planet = value });
            });
            Button(panel, "Earth-like preset", () => Apply(Profile with { Planet = new(RadiusKm: _world.RadiusKm) }));
            return;
        }
        var field = _heatPanel == HeatPanel.Field ? Profile.Layers.ElementAtOrDefault(_layer) as DecayingField : null;
        if (_heatPanel == HeatPanel.Field && field == null) return;
        var material = _heatPanel == HeatPanel.Ocean ? Profile.Materials.Single(m => m.Ocean) :
            Profile.Materials.Where(m => !m.Ocean).ElementAt(_material);
        if (field == null && _world.InheritedMaterials?.Contains(material.Id) == true)
        {
            Label(panel, $"{material.Id} is inherited. Edit its source materials.json or import a new material ID.");
            return;
        }
        var effects = (field != null ? field.EffectsAtCapacity : material.Effects) ?? new();
        Label(panel, field == null ? material.Id : $"{field.Id} at capacity", 18);
        var albedo = Value(field == null ? "Base albedo (0..1)" : "Albedo delta (-1..1)",
            field == null ? material.Albedo : effects.AlbedoAdd);
        var capacity = Value(field == null ? "Capacity (J/m2/K)" : "Capacity multiplier (0.5..2)",
            field == null ? material.HeatCapacityJm2K : effects.HeatCapacityMultiplier);
        var transmission = Value("Solar transmission (0..1)", effects.SolarTransmission);
        var surface = Value("Surface heat (W/m2)", effects.HeatFluxWm2);
        var air = Value("Air heat (W/m2)", effects.AirHeatFluxWm2);
        var evaporation = Value("Evaporation multiplier (0..3)", effects.EvaporationMultiplier);
        Label(panel, "Signed heat: -500..500 W/m2. Ocean preset: 205 MJ/m2/K (50 m).");
        Button(panel, "Apply heat", () =>
        {
            var value = effects with
            {
                SolarTransmission = Read(transmission),
                HeatFluxWm2 = Read(surface),
                AirHeatFluxWm2 = Read(air),
                EvaporationMultiplier = Read(evaporation)
            };
            if (field != null)
            {
                value = value with { AlbedoAdd = Read(albedo), HeatCapacityMultiplier = Read(capacity) };
                value.Validate(field.Id);
                Apply(Profile with { Layers = Profile.Layers.SetItem(_layer, field with { EffectsAtCapacity = value }) });
                return;
            }
            value.Validate(material.Id);
            var reflectance = Read(albedo);
            if (reflectance is < 0 or > 1) throw new InvalidDataException("Albedo must be 0..1.");
            var updated = material with
            {
                Albedo = reflectance,
                HeatCapacityJm2K = Number(capacity, 2_000_000, 1_000_000_000),
                Effects = value
            };
            Apply(Profile with { Materials = Profile.Materials.Replace(material, updated) });
        });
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
