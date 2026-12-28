using System.Globalization;
using SimEngine.Client;
using SimEngine.Game.Seeding;
using SimEngine.Game.Worlds;
using SimEngine.Networking.Tcp;
using SimEngine.Server;
using SimEngine.Telemetry;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal sealed class StrideMainMenu
{
    private static readonly Color Gold = new(248, 205, 103);
    private static readonly Color Muted = new(176, 196, 214);
    private readonly SpriteFont _font;
    private readonly Action<SessionSetup> _start;
    private readonly Action _quit;
    private readonly Action? _preview;
    private readonly StackPanel _panel = new() { Orientation = Orientation.Vertical };
    private readonly List<(Button Button, Border Border, Action Activate)> _buttons = [];
    private readonly List<EditText> _fields = [];
    private readonly TextBlock _message;
    private readonly string _address;
    private string _name;
    private int _world;
    private bool _simulatedWeather;
    private readonly Dictionary<string, IReadOnlyList<string>> _addOns = new(StringComparer.Ordinal);
    private int _selected;
    private bool _main;

    public StrideMainMenu(SpriteFont font, string worldId, string playerName, string? address,
        Action<SessionSetup> start, Action quit, Action? preview)
    {
        _font = font;
        _name = playerName;
        _address = address ?? $"127.0.0.1:{ServerProcess.DefaultPort}";
        _world = WorldCatalog.All.ToList().FindIndex(w => w.WorldId == worldId);
        _start = start;
        _quit = quit;
        _preview = preview;
        _message = Label("", 17, new Color(255, 172, 143));
        _message.WrapText = true;
        Root = new Border
        {
            Width = 570,
            BackgroundColor = new Color(13, 25, 41, 245),
            BorderColor = new Color(89, 106, 125),
            BorderThickness = new Thickness(1, 1, 1, 1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(32, 20, 32, 20),
            Content = _panel,
        };
        ShowMain();
        if (address is not null && preview is null)
        {
            _selected = 2;
        }
    }

    public UIElement Root { get; }

    public void ShowMain()
    {
        var labels = LocalizationCatalog.Current;
        Reset("GSG Engine", labels.Format("ui.menu.subtitle"));
        _main = true;
        _panel.Children.Add(Label("What would you like to do?", 21, Color.White));
        if (_preview is not null)
        {
            AddButton("Preview map", _preview);
        }

        AddButton(labels.Format("ui.menu.single"), () => ShowSetup(host: false));
        AddButton(labels.Format("ui.menu.host"), () => ShowSetup(host: true));
        AddButton(labels.Format("ui.menu.join"), ShowJoin);
        AddButton(labels.Format("ui.menu.load"), ShowLoad);
        AddButton(labels.Format("ui.menu.quit"), _quit);
        _panel.Children.Add(Label("Up / Down to select     Enter to confirm", 16, Muted));
        _panel.Children.Add(_message);
    }

    public void Update(InputManager input)
    {
        if (input.IsKeyPressed(Keys.Escape))
        {
            UiTelemetry.RecordAction("stride", _main ? "Quit" : "Back");
            if (_main)
            {
                _quit();
            }
            else
            {
                ShowMain();
            }

            return;
        }

        if (_fields.Count > 0 && input.IsKeyPressed(Keys.Tab))
        {
            var next = (_fields.FindIndex(field => field.IsSelectionActive) + 1) % _fields.Count;
            ClearFocus();
            _fields[next].IsSelectionActive = true;
            _fields[next].SelectAll(false);
        }

        if (input.IsKeyPressed(Keys.Up) || input.IsKeyPressed(Keys.Down))
        {
            ClearFocus();
            var delta = input.IsKeyPressed(Keys.Up) ? -1 : 1;
            _selected = (_selected + delta + _buttons.Count) % _buttons.Count;
        }

        for (var i = 0; i < _buttons.Count; i++)
        {
            var (button, border, _) = _buttons[i];
            var hover = button.MouseOverState != MouseOverState.MouseOverNone;
            border.BorderColor = i == _selected ? Gold : new Color(66, 89, 112);
            border.BackgroundColor = hover || i == _selected ? new Color(40, 81, 121) : new Color(25, 45, 66);
        }

        if (input.IsKeyPressed(Keys.Enter))
        {
            _buttons[_selected].Activate();
        }
    }

    private WorldAssetInfo World => WorldCatalog.All[_world];

    /// <summary>The add-ons chosen for a game, starting with those of last time.</summary>
    private IReadOnlyList<string> AddOns => _addOns.TryGetValue(World.WorldId, out var chosen) ? chosen
        : _addOns[World.WorldId] = WorldCatalog.UsableAddOns(World.WorldId, AddOnChoices.For(World.WorldId));

    private string DefaultDate() => WorldCatalog.Find(World.WorldId, AddOns)!.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void ShowSetup(bool host, SetupDraft? draft = null)
    {
        Reset(LocalizationCatalog.Current.Format(host ? "ui.menu.host" : "ui.menu.single"), "Select a button to change it");
        if (WorldCatalog.Problems.Count > 0) _message.Text = $"Left out: {string.Join(" ", WorldCatalog.Problems)}";
        var name = host ? Field("Player name", draft?.Name ?? _name, 24) : null;
        var port = host ? Field("TCP port", draft?.Port ?? ServerProcess.DefaultPort.ToString(CultureInfo.InvariantCulture), 5) : null;
        var world = Label("", 21, Color.White);
        var addOns = Label("", 21, Color.White);
        var weather = Label("", 21, Color.White);
        void ShowChoices()
        {
            world.Text = $"World: {World.DisplayName}";
            addOns.Text = WorldCatalog.AddOnsFor(World.WorldId, []).Count == 0 ? "Add-ons: none available"
                : AddOns.Count == 0 ? "Add-ons: none" : $"Add-ons: {AddOns.Count} on";
            weather.Text = World.OnlySimulatedWeather ? "Weather: always simulated on this planet" : !World.SupportsSimulatedWeather ? "Weather: only one model for this world" :
                _simulatedWeather ? "Weather: simulated every hour, with maps" : "Weather: regional";
        }
        ShowChoices();
        EditText? dateField = null;
        EditText? seedField = null;
        AddButton(world, () =>
        {
            var previousDate = DefaultDate();
            _world = (_world + 1) % WorldCatalog.All.Count;
            ShowChoices();
            if (dateField?.Text == previousDate) dateField.Text = DefaultDate();
        }, "Cycle world");
        AddButton(addOns, () =>
        {
            if (WorldCatalog.AddOnsFor(World.WorldId, []).Count == 0) return;
            // Null follows the add-ons, which can change the start date.
            var changedDate = dateField!.Text == DefaultDate() ? null : dateField.Text;
            ShowAddOns(new SetupDraft(host, name?.Text, port?.Text, changedDate, seedField!.Text));
        }, "Add-ons");
        AddButton(weather, () =>
        {
            _simulatedWeather = !_simulatedWeather;
            ShowChoices();
        }, "Weather model");
        var date = dateField = Field("Start date (yyyy-MM-dd)", draft?.Date ?? DefaultDate(), 10);
        var seed = seedField = Field("Seed (0 = random)", draft?.Seed ?? "0", 20);
        FinishForm(host ? "Host game" : "Open lobby", () =>
        {
            if (!DateOnly.TryParseExact(date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !ulong.TryParse(seed.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                _message.Text = "Enter a valid date and a non-negative integer seed.";
                return;
            }

            Submit(name, port, new SessionSetup(_name, World.WorldId, start, value,
                SimulatedWeather: _simulatedWeather) { AddOns = AddOns });
        });
    }

    private void ShowAddOns(SetupDraft draft, int page = 0, int selected = 0, string message = "")
    {
        const int PageSize = 6;
        var chosen = AddOns.ToList();
        var fitting = WorldCatalog.AddOnsFor(World.WorldId, chosen);
        var rows = chosen.Select(id => fitting.First(a => a.Id == id)).Concat(fitting.Where(a => !chosen.Contains(a.Id))).ToArray();
        var pages = (rows.Length + PageSize - 1) / PageSize;
        page = Math.Min(page, pages - 1);
        Reset($"Add-ons  {page + 1}/{pages}", "Loaded from 1 up. If two change the same thing, the last one wins.");
        foreach (var addOn in rows.Skip(page * PageSize).Take(PageSize))
        {
            var at = chosen.IndexOf(addOn.Id);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _panel.Children.Add(row);
            var label = Label($"{(at < 0 ? "Off" : $"{at + 1}.")}  {addOn.Name}\n{Changes(addOn.Id)}", 17, at < 0 ? Muted : Color.White);
            label.WrapText = true;
            AddButton(label, () => Change(next =>
            {
                if (!next.Remove(addOn.Id)) next.Add(addOn.Id);
            }), addOn.Name, row, at < 0 ? 470 : 270);
            if (at < 0) continue;
            AddButton(Label("Up", 17, at > 0 ? Color.White : Muted), () => Move(at, at - 1), $"Up {addOn.Name}", row, 74);
            AddButton(Label("Down", 17, at < chosen.Count - 1 ? Color.White : Muted), () => Move(at, at + 1), $"Down {addOn.Name}", row, 74);
        }
        if (pages > 1) AddButton("More add-ons", () => ShowAddOns(draft, (page + 1) % pages));
        AddButton("Done", () => ShowSetup(draft.Host, draft));
        _panel.Children.Add(Label("Up / Down: actions     Enter: change     Esc: main menu", 16, Muted));
        _message.Text = message;
        _panel.Children.Add(_message);
        _selected = Math.Min(selected, _buttons.Count - 1);

        void Move(int from, int to) => Change(next =>
        {
            if (to >= 0 && to < next.Count) (next[from], next[to]) = (next[to], next[from]);
        });

        void Change(Action<List<string>> edit)
        {
            var next = chosen.ToList();
            edit(next);
            try
            {
                _ = WorldCatalog.Find(World.WorldId, next);
                _addOns[World.WorldId] = next;
                ShowAddOns(draft, page, _selected);
            }
            catch (InvalidDataException ex)
            {
                ShowAddOns(draft, page, _selected, ex.Message);
            }
        }

        string Changes(string id)
        {
            try
            {
                return WorldCatalog.ChangesBy(World.WorldId, chosen, id) is { Count: > 0 } changes ? string.Join(", ", changes) : "no changes";
            }
            catch (InvalidDataException)
            {
                return "does not work here: select it to see why";
            }
        }
    }

    /// <summary>What was typed in the new-game form while another page is open.</summary>
    private sealed record SetupDraft(bool Host, string? Name, string? Port, string? Date, string Seed);

    private void ShowJoin()
    {
        Reset(LocalizationCatalog.Current.Format("ui.menu.join"), "Connect to a running server");
        var name = Field("Player name", _name, 24);
        var address = Field("Host address (host[:port])", _address, 255);
        FinishForm("Connect", () =>
        {
            if (!TcpTransport.TryCreateEndpoint(address.Text, ServerProcess.DefaultPort, out _))
            {
                _message.Text = "Enter a host name or IP and an optional port.";
                return;
            }

            Submit(name, null, new SessionSetup(_name, WorldCatalog.All[_world].WorldId, Address: address.Text.Trim()) { AddOns = AddOns });
        });
    }

    private void ShowLoad()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "saves");
        string[] saves;
        try
        {
            saves = Directory.Exists(directory) ? Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal).ToArray() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _message.Text = ex.Message;
            return;
        }

        Reset(LocalizationCatalog.Current.Format("ui.menu.load"), "Restore a saved session into the lobby");
        var path = Field("Save name or local path", saves.Length == 0 ? "" : Path.GetFileName(saves[0]), 1024);
        if (saves.Length > 1)
        {
            var index = 0;
            AddButton("Next save", () => path.Text = Path.GetFileName(saves[++index % saves.Length]));
        }

        var name = Field("Player name", _name, 24);
        var port = Field("Host TCP port (blank for single player)", "", 5);
        FinishForm("Load into lobby", () =>
        {
            var save = path.Text.Trim();
            if (save.Length == 0 || (port.Text.Length > 0 && Path.GetFileName(save) != save))
            {
                _message.Text = "Enter a save. Hosting requires a file name in the saves directory.";
                return;
            }

            Submit(name, port.Text.Length == 0 ? null : port, new SessionSetup(_name, WorldCatalog.All[_world].WorldId, Save: save));
        });
    }

    private void Submit(EditText? name, EditText? port, SessionSetup setup)
    {
        var player = name?.Text.Trim() ?? _name;
        int? hostPort = null;
        if (port is not null)
        {
            if (!int.TryParse(port.Text, out var number) || number is < 1 or > 65535)
            {
                _message.Text = "Enter a port from 1 to 65535.";
                return;
            }

            hostPort = number;
        }

        if (string.IsNullOrWhiteSpace(player))
        {
            _message.Text = "Enter a player name.";
            return;
        }

        _name = player;
        if (setup.Save is null && setup.Address is null) AddOnChoices.Remember(setup.WorldId, setup.AddOns);
        ClearFocus();
        _start(setup with { PlayerName = player, HostPort = hostPort });
    }

    private void ClearFocus()
    {
        foreach (var field in _fields)
        {
            field.IsSelectionActive = false;
        }
    }

    private void Reset(string title, string subtitle)
    {
        ClearFocus();
        _fields.Clear();
        _buttons.Clear();
        _panel.Children.Clear();
        _message.Text = "";
        _selected = 0;
        _main = false;
        _panel.Children.Add(Label(title, 38, Gold));
        _panel.Children.Add(Label(subtitle, 18, Muted));
    }

    private void FinishForm(string action, Action submit)
    {
        _selected = _buttons.Count;
        AddButton(action, submit);
        AddButton("Back", ShowMain);
        _panel.Children.Add(Label("Tab: fields     Up / Down: actions     Esc: back", 16, Muted));
        _panel.Children.Add(_message);
    }

    private TextBlock Label(string text, float size, Color color) => new()
    {
        Text = text, Font = _font, TextSize = size, TextColor = color,
        TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 4),
    };

    private EditText Field(string label, string value, int maxLength)
    {
        _panel.Children.Add(Label(label, 16, Muted));
        var field = new EditText
        {
            Name = label,
            Font = _font, TextSize = 20, TextColor = Color.White, CaretColor = Gold,
            BackgroundColor = new Color(5, 15, 26), Height = 36, MaxLines = 1,
            MaxLength = maxLength, Text = value, TextAlignment = TextAlignment.Center,
        };
        _fields.Add(field);
        _panel.Children.Add(field);
        return field;
    }

    private void AddButton(string text, Action activate) => AddButton(Label(text, 21, Color.White), activate, text);

    private void AddButton(TextBlock label, Action activate, string action, StackPanel? parent = null, float width = 500)
    {
        var border = new Border
        {
            Content = label, Width = width, Padding = new Thickness(6, 5, 6, 5),
            BorderThickness = new Thickness(1, 1, 1, 1),
        };
        var button = new Button
        {
            Name = action,
            Content = border, SizeToContent = true, ClickMode = ClickMode.Release,
            Margin = new Thickness(0, 3, 0, 3),
        };
        void Activate()
        {
            UiTelemetry.RecordAction("stride", action);
            activate();
        }

        button.Click += (_, _) => Activate();
        _buttons.Add((button, border, Activate));
        (parent ?? _panel).Children.Add(button);
    }
}
