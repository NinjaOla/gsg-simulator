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
    private bool _physicalWeather;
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

    private void ShowSetup(bool host)
    {
        GameSetup setup;
        try
        {
            setup = GameSetup.Load();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _message.Text = ex.Message;
            return;
        }

        Reset(LocalizationCatalog.Current.Format(host ? "ui.menu.host" : "ui.menu.single"), "Select the world or weather button to change it");
        var name = host ? Field("Player name", _name, 24) : null;
        var port = host ? Field("TCP port", ServerProcess.DefaultPort.ToString(CultureInfo.InvariantCulture), 5) : null;
        var world = Label($"World: {WorldCatalog.All[_world].DisplayName}", 21, Color.White);
        var weather = Label("", 21, Color.White);
        void ShowWeather() => weather.Text = !WorldCatalog.All[_world].SupportsPhysicalWeather ? "Weather: only one model for this world" :
            _physicalWeather ? "Weather: simulated every hour, with maps" : "Weather: regional";
        ShowWeather();
        string DefaultDate() => (WorldCatalog.All[_world].StartDate ?? setup.StartDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        EditText? dateField = null;
        AddButton(world, () =>
        {
            var previousDate = DefaultDate();
            _world = (_world + 1) % WorldCatalog.All.Count;
            world.Text = $"World: {WorldCatalog.All[_world].DisplayName}";
            ShowWeather();
            if (dateField?.Text == previousDate) dateField.Text = DefaultDate();
        }, "Cycle world");
        AddButton(weather, () =>
        {
            _physicalWeather = !_physicalWeather;
            ShowWeather();
        }, "Weather model");
        var date = dateField = Field("Start date (yyyy-MM-dd)", DefaultDate(), 10);
        var seed = Field("Seed (0 = random)", "0", 20);
        FinishForm(host ? "Host game" : "Open lobby", () =>
        {
            if (!DateOnly.TryParseExact(date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !ulong.TryParse(seed.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                _message.Text = "Enter a valid date and a non-negative integer seed.";
                return;
            }

            Submit(name, port, new SessionSetup(_name, WorldCatalog.All[_world].WorldId, start, value,
                PhysicalWeather: _physicalWeather));
        });
    }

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

            Submit(name, null, new SessionSetup(_name, WorldCatalog.All[_world].WorldId, Address: address.Text.Trim()));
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

    private void AddButton(TextBlock label, Action activate, string action)
    {
        var border = new Border
        {
            Content = label, Width = 500, Padding = new Thickness(6, 5, 6, 5),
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
        _panel.Children.Add(button);
    }
}
