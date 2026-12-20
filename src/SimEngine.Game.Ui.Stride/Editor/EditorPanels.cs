using System.Collections.Immutable;
using System.Globalization;
using SimEngine.Game.Weather;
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
    private string _output = "exports";
    private bool _showLayers;
    private int _layerPage;
    private readonly TextBlock _progress = new();

    private void Layout()
    {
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
        if (_tool == PaintTool.Vertices) root.Children.Add(_handles);
        var left = Panel(HorizontalAlignment.Left, 224);
        var right = Panel(HorizontalAlignment.Right, 264);
        Label(left, "WORLD EDITOR", 22);
        foreach (var tool in Enum.GetValues<PaintTool>())
            Button(left, tool.ToString(), () =>
            {
                _tool = tool;
                _showLayers = false;
                _erase = _polygon = false;
                CancelGesture();
                _refresh = true;
            }, tool == _tool);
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
        if (_tool is PaintTool.Land or PaintTool.Ocean or PaintTool.States or PaintTool.Climate or PaintTool.Weather or PaintTool.Effects)
        {
            Button(left, _polygon ? "Use brush" : "Draw polygon", () =>
            {
                _polygon = !_polygon;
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
                    for (var i = 0; i < Winds.Length; i++)
                    {
                        var index = i;
                        Button(right, Winds[i], () => { _wind = index; _refresh = true; }, _wind == i);
                    }
                    Label(right, "Paint wind, monsoon or 85% ridge blocking. Each stroke replaces the previous wind zone.");
                }
                else Label(right, $"Click cells to toggle stations. Active: {Profile.Stations.Length}");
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
            Label(panel, layer.Effect ?? layer.Kind.ToString());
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
        var file = Field(p, "Project path", _path);
        Pair(p, "Open", () => Open(WorldProject.Load(file.Text), file.Text), "Save as", () =>
        {
            if (File.Exists(file.Text)) throw new IOException("Choose an unused project path.");
            _world.Save(file.Text);
            _path = file.Text;
            _backedUp = _world;
            _message.Text = $"Saved {_path}";
        });
        var id = Field(p, "New pack / scenario ID", _world.Id);
        var km = Field(p, "Radius (km)", _world.RadiusKm.ToString(CultureInfo.InvariantCulture));
        var cols = Field(p, "Grid columns (0 = off)", (Current.Environment?.GridColumns ?? 0).ToString(CultureInfo.InvariantCulture));
        int Radius() => Number(km, 1, 800_000);
        int Columns() => Number(cols, 0, 360);
        Pair(p, "New globe", () => New(WorldProject.Create(id.Text, Radius(), Columns())), "Resize", () =>
            Edit(_world with { RadiusKm = Radius(), RebuildGrid = true }));
        Button(p, "Replace climate grid", () =>
        {
            Edit(_world.ReplaceGrid(_scenario, Columns()));
            _message.Text = "Replaced climate, stations and effects in this scenario. Undo to restore.";
        });
        var source = Field(p, "Fork scenario ID", "grid4");
        Button(p, "Fork to new pack ID", () => New(WorldProject.Fork(source.Text, id.Text)));
        var name = Field(p, "Scenario name", Current.Name);
        var date = Field(p, "Start date", Current.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var output = Field(p, "Export folder", _output);
        Button(p, "Apply scenario and folder", () =>
        {
            var start = DateOnly.ParseExact(date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            _output = output.Text;
            Edit(_world.SetScenario(_scenario, Current with { Name = name.Text, StartDate = start }));
        });
        Pair(p, "Next scenario", () =>
        {
            _scenario = (_scenario + 1) % _world.Scenarios.Length;
            SetWorld();
        }, "Clone as ID", () =>
        {
            var clone = Current with { Id = id.Text, Name = id.Text,
                Environment = Current.Environment is { } e ? e with { WorldId = id.Text } : null };
            _edits.Apply(_world with { Scenarios = _world.Scenarios.Add(clone) });
            _scenario = _world.Scenarios.Length - 1;
            SetWorld();
        });

        void New(WorldProject project)
        {
            if (string.IsNullOrWhiteSpace(project.Id) || !project.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
                throw new InvalidDataException("Choose a new ID with letters, digits, '-' or '_'.");
            var path = Path.Combine(Path.GetDirectoryName(_path) ?? "", $"{project.Id}.world.json");
            if (File.Exists(path)) throw new IOException("Project exists. Choose another ID.");
            Open(project, path);
        }

        void Open(WorldProject project, string path)
        {
            Recover();
            _edits = new(project);
            _options = null;
            _state = _country = _scenario = _normal = _layer = 0;
            _mapZoom = 1;
            _mapCenter = Vector2.Zero;
            _path = path;
            SetWorld(true);
            _backedUp = File.Exists(path) ? project : null;
            if (project.Source == "grid4") _orbit.FocusLocation(1, 1);
            _message.Text = $"Editing {path}";
        }
    }

    private void StatesPanel(StackPanel p)
    {
        var state = _world.States[_state];
        Label(p, $"#{state.Id}  {state.Name}");
        Pair(p, "Previous", () => Select(-1), "Next", () => Select(1));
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
            _ => "Paint into this state, including over water. Overlapping land changes state.",
        });
        Label(p, "Shift-click to pick a state. Right drag to orbit. Wheel to zoom.");
        void Select(int delta)
        {
            _state = (_state + delta + _world.States.Length) % _world.States.Length;
            _refresh = true;
        }
    }

    private void CountriesPanel(StackPanel p)
    {
        var country = Current.Countries[_country];
        var state = _world.States[_state];
        Label(p, $"{country.Name} / capital #{country.Capital}");
        Button(p, "Next country", () => { _country = (_country + 1) % Current.Countries.Length; _refresh = true; });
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
        Button(p, _erase ? "Mode: unassign" : "Mode: assign", () => { _erase = !_erase; _refresh = true; });
        Label(p, $"Selected: {state.Name}");
        Button(p, "Make selected capital", () => Edit(_world.Assign(_scenario, state.Id, _country, true)));
        Label(p, "Click a state to assign it. Shift-click to select without changing its owner.");
    }

    private void ClimatePanel(StackPanel p)
    {
        var normal = Profile.Normals[_normal];
        var value = normal.Months[_month];
        Label(p, normal.Id);
        Button(p, "Next preset", () => { _normal = (_normal + 1) % Profile.Normals.Length; _refresh = true; });
        var label = Field(p, "New preset name", $"Zone-{Profile.Normals.Length + 1}");
        Button(p, "Duplicate as new preset", () =>
        {
            if (Profile.Normals.Any(n => n.Id == label.Text)) throw new InvalidDataException("Choose a unique preset name.");
            Change(Profile with { Normals = Profile.Normals.Add(normal with { Id = label.Text }) });
            _normal = Profile.Normals.Length - 1;
        });
        Label(p, CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(_month + 1));
        Pair(p, "Previous", () => Month(11), "Next", () => Month(1));
        var temp = Field(p, "Temperature C", (value.TemperatureC10 / 10m).ToString(CultureInfo.InvariantCulture));
        var rain = Field(p, "Precipitation mm", (value.PrecipitationMm10 / 10m).ToString(CultureInfo.InvariantCulture));
        Pair(p, "Apply month", () => Apply(false), "All months", () => Apply(true));
        Label(p, "Paint this preset. Changes apply to all cells using it. Shift-click to sample.");

        void Month(int step) { _month = (_month + step) % 12; _refresh = true; }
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
        Label(p, effect?.Id ?? "No effects");
        if (effect != null)
        {
            Pair(p, "Next layer", () => { _layer = (_layer + 1) % Profile.Layers.Length; _refresh = true; },
                "Remove", () => Change(Profile with { Layers = Profile.Layers.RemoveAt(_layer),
                    Bindings = [.. Profile.Bindings.Where(b => b.LayerId != effect.Id)] }));
            var weight = Field(p, "Strength %", (effect.WeightE6 / 10000).ToString(CultureInfo.InvariantCulture));
            var region = Field(p, "Region (blank = global)", effect.Region ?? "");
            Button(p, "Apply strength and scope", () => Change(Profile with { Layers = Profile.Layers.SetItem(_layer,
                effect with { WeightE6 = Number(weight, 0, 100) * 10000, Region = string.IsNullOrWhiteSpace(region.Text) ? null : region.Text }) }));
        }
        var shift = Field(p, "New effect (milli-C)", "-3000");
        int Amount() => Number(shift, -30000, 30000);
        var id = $"layer-{Profile.Layers.Length + 1}";
        while (Profile.Layers.Any(l => l.Id == id)) id += "-new";
        Button(p, "Add local field", () => Add(new DecayingField
        {
            Id = id, LabelKey = "environment.residue", Version = 1, BodyId = 0, Cadence = "daily",
            CapacityUnitsPerCell = 1000, DecayE6 = 5000, SpreadE6 = 10000, AtCapacity = new(Amount()),
        }));
        Button(p, "Add 100-year cycle", () => Add(new PeriodicCurve
        {
            Id = id, LabelKey = "environment.glacial", Version = 1, BodyId = 0, Cadence = "yearly",
            InitialPhaseYears = 50, ReferencePhaseYears = 0, PeriodYears = 100, Knots = [new(0, 0), new(50, Amount()), new(100, 0)],
        }));
        Button(p, "Add lagged stock", () => Add(new LaggedStock
        {
            Id = id, LabelKey = "environment.carbon", Version = 1, BodyId = 0, Cadence = "monthly",
            ReferenceTonnes = 1000, InitialTonnes = 2000, MonthlyUptakeTonnes = 0, InitialResponseMC = 0,
            ResponseMonths = 12, Knots = [new(1000, 0), new(2000, Amount())],
        }));
        if (effect != null)
        {
            var subject = effect is DecayingField && !_mask ? "deposits" : "mask";
            if (effect is DecayingField)
                Button(p, _mask ? "Switch to deposits" : "Switch to mask", () => { _mask = !_mask; _refresh = true; });
            Button(p, $"{(_erase ? "Erase" : "Paint")} {subject}", () => { _erase = !_erase; _refresh = true; });
            if (effect.CellIds != null)
                Button(p, "Clear mask", () => Change(Profile with { Layers = Profile.Layers.SetItem(_layer,
                    effect with { CellIds = null }) }));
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
        var seed = Field(p, "Seed", (_options?.Seed ?? 7).ToString(CultureInfo.InvariantCulture));
        var days = Field(p, "Days after start", (_options?.Days ?? 365).ToString(CultureInfo.InvariantCulture));
        Pair(p, "With effects", () => Preview(true), "Without", () => Preview(false));
        Button(p, "Rebuild all", () => { _atlas.Invalidate(); SetWorld(true); });
        Label(p, "Cold to hot. Hover to inspect simulated conditions. A preview never changes the project.");
        void Preview(bool effects)
        {
            if (Current.Environment == null) throw new InvalidDataException("Create a climate grid first.");
            _options = new(ulong.Parse(seed.Text, CultureInfo.InvariantCulture), Number(days, 0, 3660), effects);
            _preview = null;
            ScheduleBuild();
            _dirty = true;
        }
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
