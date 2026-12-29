using System.Globalization;
using SimEngine.Client;
using Stride.CommunityToolkit.Engine;
using Stride.Core.Mathematics;
using Stride.Engine;
using Stride.Graphics;
using Stride.Input;
using Stride.Rendering;
using Stride.Rendering.Materials;
using Stride.Rendering.Materials.ComputeColors;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;
using WeatherSim.Geography;
using WeatherSim.Maps;
using WeatherSim;

namespace SimEngine.Game.Ui.Stride;

/// <summary>
/// The maps of a game with simulated weather: the same layers, extras and colours as WeatherSim's browser viewer, on the
/// globe. The server makes a map when asked; asking and painting happen in the background, one map at a time.
/// </summary>
internal sealed class SimulatedWeatherOverlay : IDisposable
{
    private const int Width = 2048;
    private const int Height = Width / 2;
    private const int BarWidth = 300;
    private const string Climate = "climate";
    private static readonly Color PanelColor = new(9, 20, 38, 235);
    private static readonly Color Muted = new(177, 204, 230);
    private static readonly Color Gold = new(248, 205, 103);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(2);

    private readonly record struct Request(string Layer, DateTimeOffset Time, MapLook Look);
    private sealed record Painted(Request For, MapFrame Frame, List<MapSign> Signs);
    private sealed class Toggle(string name, Keys key, bool on)
    {
        public string Name { get; } = name;
        public Keys Key { get; } = key;
        public bool On { get; set; } = on;
        public Border? Box { get; set; }
    }

    private readonly GraphicsDevice _device;
    private readonly Scene _scene;
    private readonly ModelComponent _earth;
    private readonly Entity _borders;
    private readonly GlobePickScript _picker;
    private readonly SpriteFont _font;
    private readonly Canvas _labels;
    private readonly ClimateOverlay? _climate;
    private readonly SessionClient _session;
    private readonly CancellationTokenSource _stop = new();
    private readonly MapPainter _painter;
    private readonly FlowStreaks _flow;
    private readonly Toggle _pressure = new("Pressure lines", Keys.P, true);
    private readonly Toggle _night = new("Night", Keys.N, true);
    private readonly Toggle _streaks = new("Wind and currents", Keys.V, true);
    private readonly Toggle _cells = new("Cells", Keys.G, false);
    private readonly Toggle _provinces = new("Province borders", Keys.B, true);
    private readonly List<(string Id, Border Box)> _choices = [];
    private readonly List<TextBlock> _signs = [];
    private readonly TextBlock _title;
    private readonly StackPanel _scale;
    private readonly TextBlock _status;
    private readonly StackPanel _place;
    private readonly Border _placePanel;
    private readonly Border _legend;
    private readonly Border _tip;
    private readonly TextBlock _tipText;

    private Texture? _texture;
    private Material? _material;
    private string? _layer = MapLayer.All[0].Id;
    private string? _legendFor;
    private Task<Painted>? _painting;
    private Painted? _shown;
    private Task<PlaceReport>? _asking;
    private (double Longitude, double Latitude)? _chosen;
    private DateTimeOffset _placeTime;
    private DateTime _retry;
    private DateTime _placeRetry;
    private string? _error;

    /// <summary>Layer and extras, right.</summary>
    public Border Choices { get; }
    public bool Active
    {
        get => _layer != null;
        set
        {
            if (value != Active) Choose(value ? MapLayer.All[0].Id : null);
        }
    }
    /// <summary>Chosen place and legend, left.</summary>
    public StackPanel Details { get; }

    public SimulatedWeatherOverlay(global::Stride.Engine.Game game, Scene scene, ModelComponent earth, float globeRadius, Entity borders,
        GlobePickScript picker, SpriteFont font, Canvas labels, ClimateOverlay? climate, SessionClient session, PlanetData planet)
    {
        _painter = new(Width, Height, planet);
        _device = game.GraphicsDevice;
        _scene = scene;
        _earth = earth;
        _borders = borders;
        _picker = picker;
        _font = font;
        _labels = labels;
        _climate = climate;
        _session = session;
        _flow = new FlowStreaks(game, globeRadius, planet.LandMask);
        scene.Entities.Add(_flow.Entity);

        var choices = new StackPanel { Orientation = Orientation.Vertical };
        Choices = Box(choices);
        Choices.HorizontalAlignment = HorizontalAlignment.Right;
        Choices.VerticalAlignment = VerticalAlignment.Bottom;
        Choices.Margin = new Thickness(0, 0, 20, 20);
        var group = "";
        foreach (var layer in MapLayer.All)
        {
            if (layer.Group != group) choices.Children.Add(Text(group = layer.Group, 13, Muted));
            AddChoice(layer.Id, layer.Name);
        }
        if (climate is not null) AddChoice(Climate, "Climate regions");
        choices.Children.Add(Text("Show   (W / Q: next / previous map)", 13, Muted));
        foreach (var toggle in new[] { _pressure, _night, _streaks, _cells, _provinces })
        {
            toggle.Box = new Border
            {
                Width = 12, Height = 12, BorderThickness = new Thickness(1, 1, 1, 1), BorderColor = Muted,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Width = 190 };
            row.Children.Add(toggle.Box);
            row.Children.Add(Text($"{toggle.Name}   {toggle.Key}", 15, Color.White));
            choices.Children.Add(Press(toggle.Name, row, () => toggle.On = !toggle.On));
        }

        _title = Text("", 17, Color.White);
        _scale = new StackPanel { Orientation = Orientation.Vertical };
        _status = Text("", 14, Muted);
        var legend = new StackPanel { Orientation = Orientation.Vertical };
        legend.Children.Add(_title);
        legend.Children.Add(_scale);
        legend.Children.Add(_status);
        _legend = Box(legend);
        _place = new StackPanel { Orientation = Orientation.Vertical };
        _placePanel = Box(_place);
        _placePanel.Margin = new Thickness(0, 0, 0, 8);
        _placePanel.Visibility = Visibility.Collapsed;
        Details = new StackPanel
        {
            Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(20, 0, 0, 20),
        };
        Details.Children.Add(_placePanel);
        Details.Children.Add(_legend);

        _tipText = Text("", 15, Color.White);
        _tip = new Border { Content = _tipText, BackgroundColor = PanelColor, Padding = new Thickness(7, 3, 7, 3), Visibility = Visibility.Collapsed };
        _labels.Children.Add(_tip);
        picker.Panels = [Choices, _placePanel, _legend];

        void AddChoice(string id, string name)
        {
            var box = new Border { Width = 198, Padding = new Thickness(8, 1, 8, 1), Content = Text(name, 15, Color.White) };
            _choices.Add((id, box));
            choices.Children.Add(Press(name, box, () => Choose(_layer == id ? null : id)));
        }
    }

    // The built-in font has no signs beyond plain letters.
    private static string Plain(string text) => text.Replace(" °C", " C", StringComparison.Ordinal).Replace("°C", "C", StringComparison.Ordinal)
        .Replace("m²", "m2", StringComparison.Ordinal).Replace("° ", " ", StringComparison.Ordinal).Replace("°", " deg", StringComparison.Ordinal);

    private TextBlock Text(string text, float size, Color color) =>
        new() { Font = _font, Text = Plain(text), TextSize = size, TextColor = color };

    private static Border Box(UIElement content) => new()
    {
        Content = content, BackgroundColor = PanelColor, CanBeHitByUser = true, Padding = new Thickness(12, 8, 12, 8),
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    private static Button Press(string name, UIElement content, Action action)
    {
        var button = new Button { Name = name, Content = content, SizeToContent = true, Padding = new Thickness(0, 1, 0, 1) };
        button.Click += (_, _) => action();
        return button;
    }

    private void Choose(string? layer)
    {
        _layer = layer;
        _flow.Reset();
        _retry = default;
        _error = null;
    }

    public void Update(InputManager input, CommandList commands, GlobeOrbitCameraController orbit, DateTimeOffset now, bool showUiText, float seconds)
    {
        var visible = !orbit.InOverview && orbit.Target.IsHome;
        if (visible) ReadKeys(input);
        var layer = _layer is null ? null : MapLayer.Find(_layer);
        Choices.Visibility = visible && Active && showUiText ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (id, box) in _choices) box.BackgroundColor = id == _layer ? new Color(40, 81, 121) : Color.Transparent;
        foreach (var toggle in new[] { _pressure, _night, _streaks, _cells, _provinces }) toggle.Box!.BackgroundColor = toggle.On ? Gold : Color.Transparent;
        if (Active) _borders.Get<ModelComponent>().Enabled = _provinces.On;

        UpdateMap(commands, layer, now);
        var frame = layer is not null && _shown?.For.Layer == layer.Id ? _shown.Frame : null;
        if (Active) UpdatePlace(now);
        Details.Visibility = visible && Active && showUiText ? Visibility.Visible : Visibility.Collapsed;
        UpdateLegend(layer, frame);

        var eye = (orbit.Camera.Entity.Transform.Position - orbit.Target.Center) / orbit.Target.Radius;
        if (visible && frame is not null && _streaks.On)
            _flow.Update(commands, frame, eye, MathF.Tan(MathUtil.DegreesToRadians(orbit.Camera.VerticalFieldOfView) / 2) * orbit.Camera.AspectRatio, orbit.Zoom, seconds);
        else
            _flow.Hide();
        PlaceSigns(orbit, visible && frame is not null ? _shown!.Signs : [], eye);
        ShowTip(input, orbit, visible ? frame : null);
    }

    private void ReadKeys(InputManager input)
    {
        if (Active)
            foreach (var toggle in new[] { _pressure, _night, _streaks, _cells, _provinces })
                if (input.IsKeyPressed(toggle.Key)) toggle.On = !toggle.On;
        var step = input.IsKeyPressed(Keys.W) ? 1 : input.IsKeyPressed(Keys.Q) ? -1 : 0;
        if (step == 0) return;
        // One more than there are maps: nothing but the globe.
        var index = (_choices.FindIndex(c => c.Id == _layer) + 1 + step + _choices.Count + 1) % (_choices.Count + 1);
        Choose(index == 0 ? null : _choices[index - 1].Id);
    }

    // --- the map on the globe ---

    private void UpdateMap(CommandList commands, MapLayer? layer, DateTimeOffset now)
    {
        if (_painting is { IsCompleted: true } done)
        {
            _painting = null;
            try
            {
                var painted = done.GetAwaiter().GetResult();
                _error = null;
                _shown = painted;
                _texture ??= Texture.New2D(_device, Width, Height, PixelFormat.R8G8B8A8_UNorm_SRgb);
                _material ??= Material.New(_device, new MaterialDescriptor
                {
                    Attributes = { Emissive = new MaterialEmissiveMapFeature { EmissiveMap = new ComputeTextureColor(_texture) } },
                });
                _texture.SetData(commands, _painter.Pixels);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or InvalidDataException
                or ArgumentException or RemoteRequestException or OperationCanceledException)
            {
                _error = ex.Message;
                _retry = DateTime.UtcNow + RetryAfter;
            }
        }

        if (layer is null)
        {
            if (_layer != Climate) _earth.Materials.Remove(0);
            else _climate?.Show();
            return;
        }

        if (_material is not null && _shown?.For.Layer == layer.Id) _earth.Materials[0] = _material;
        var place = _chosen is { } p ? ((float, float)?)((float)p.Latitude, (float)p.Longitude) : null;
        var wanted = new Request(layer.Id, now, new MapLook { West = 0, PressureLines = _pressure.On, Night = _night.On, Cells = _cells.On, Place = place });
        if (_painting is not null || _shown?.For == wanted || DateTime.UtcNow < _retry) return;
        var known = _shown is { } last && last.For.Layer == wanted.Layer && last.For.Time == wanted.Time ? last.Frame : null;
        var stop = _stop.Token;
        _painting = Task.Run(async () =>
        {
            var frame = known ?? await _session.GetWeatherMapAsync(wanted.Layer, stop).ConfigureAwait(false);
            return new Painted(wanted, frame, _painter.Paint(frame, wanted.Look));
        }, stop);
    }

    private void UpdateLegend(MapLayer? layer, MapFrame? frame)
    {
        _legend.Visibility = layer is null ? Visibility.Collapsed : Visibility.Visible;
        if (layer is null) return;
        if (_legendFor != layer.Id)
        {
            _legendFor = layer.Id;
            _title.Text = Plain(layer.Title);
            _scale.Children.Clear();
            if (layer.Keys.Length == 0) AddScale(layer);
            foreach (var (color, text) in layer.Keys) AddKey(FromHex(color), text);
            if (layer.Id == "hurricane")
            {
                AddKey(new Color(184, 56, 42), "Hurricane, with its category");
                AddKey(new Color(92, 114, 133), "Tropical storm");
            }
            if (layer.Id == "quake")
            {
                AddKey(new Color(194, 65, 47), "Plate edge, ring of fire (gray: other edges)");
                AddKey(new Color(90, 80, 75), "Volcano (triangle; orange: erupting)");
                AddKey(new Color(184, 56, 42), "Quake (ring; red: last 24 hours)");
            }
        }
        _status.Text = _error is not null ? Plain($"No map: {_error}") : frame is null ? "Waiting for the map..." :
            string.Create(CultureInfo.InvariantCulture, $"World average {frame.Head.MeanTemperature:F1} C, {frame.Head.MeanRain:F1} mm/day     {frame.Head.Time:HH:mm} UTC");
    }

    private void AddScale(MapLayer layer)
    {
        const int parts = 60;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        for (var i = 0; i < parts; i++)
        {
            var c = layer.Scale((i + 0.5f) / parts);
            bar.Children.Add(new Border { Width = BarWidth / parts, Height = 12, BackgroundColor = new Color(c.R, c.G, c.B) });
        }
        var ticks = new Grid { Width = BarWidth + 20, Height = 18, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var tick in layer.Ticks)
        {
            var text = Text(layer.TickText(tick), 13, Muted);
            text.HorizontalAlignment = HorizontalAlignment.Left;
            text.Margin = new Thickness(Math.Max(0, layer.Position(tick) * BarWidth - 3.5f * text.Text.Length), 0, 0, 0);
            ticks.Children.Add(text);
        }
        _scale.Children.Add(bar);
        _scale.Children.Add(ticks);
    }

    private void AddKey(Color color, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new Border { Width = 14, Height = 10, BackgroundColor = color, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Text(text, 14, Color.White));
        _scale.Children.Add(row);
    }

    private static Color FromHex(string hex) => new(Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16));

    /// <summary>Letters for high and low pressure, and the category in the eye of a storm.</summary>
    private void PlaceSigns(GlobeOrbitCameraController orbit, List<MapSign> signs, Vector3 eye)
    {
        while (_signs.Count < signs.Count)
        {
            var text = Text("", 18, Color.White);
            text.SetCanvasPinOrigin(new Vector3(0.5f, 0.5f, 0));
            _signs.Add(text);
            _labels.Children.Insert(0, text);
        }
        for (var i = 0; i < _signs.Count; i++)
        {
            var text = _signs[i];
            text.Visibility = Visibility.Collapsed;
            if (i >= signs.Count) continue;
            var normal = GeoProjection.ToUnitSphere(signs[i].Lon, signs[i].Lat);
            var point = Vector3.TransformCoordinate(orbit.Target.Center + normal * orbit.Target.Radius, orbit.Camera.ViewProjectionMatrix);
            // Letters at the very edge of the globe would float beside it.
            if (Vector3.Dot(eye, normal) <= 1.05f || MathF.Abs(point.X) >= 1 || MathF.Abs(point.Y) >= 1) continue;
            text.Visibility = Visibility.Visible;
            text.Text = signs[i].Text;
            (text.TextSize, text.TextColor) = signs[i].Kind switch
            {
                MapSignKind.High => (19, new Color(31, 95, 168)),
                MapSignKind.Low => (19, new Color(184, 56, 42)),
                _ => (signs[i].Text.Length > 1 ? 9 : 13, Color.White),
            };
            text.SetCanvasRelativePosition(new Vector3(0.5f + point.X / 2, 0.5f - point.Y / 2, 0));
        }
    }

    private void ShowTip(InputManager input, GlobeOrbitCameraController orbit, MapFrame? frame)
    {
        _tip.Visibility = Visibility.Collapsed;
        var mouse = input.MousePosition;
        if (frame is null || _picker.OverPanel || input.IsMouseButtonDown(MouseButton.Right) || mouse.X is <= 0 or >= 1 || mouse.Y is <= 0 or >= 1 ||
            !GlobePickScript.TryIntersectSphere(orbit.Camera.GetPickRay(mouse), orbit.Target.Center, orbit.Target.Radius, out var hit)) return;
        var (lon, lat) = GeoProjection.ToLonLat(hit - orbit.Target.Center);
        _tipText.Text = Plain($"{frame.Describe(lat, lon, Math.Max(0.6f, 2 / orbit.Zoom))} at {PlaceText.Position(lat, lon)}");
        _tip.Visibility = Visibility.Visible;
        _tip.SetCanvasPinOrigin(new Vector3(mouse.X > 0.6f ? 1 : 0, 1, 0));
        _tip.SetCanvasRelativePosition(new Vector3(mouse.X + (mouse.X > 0.6f ? -0.008f : 0.008f), mouse.Y - 0.008f, 0));
    }

    // --- the chosen place ---

    private void UpdatePlace(DateTimeOffset now)
    {
        if (_asking is { IsCompleted: true } done)
        {
            _asking = null;
            try
            {
                ShowPlace(done.GetAwaiter().GetResult());
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException or InvalidDataException
                or ArgumentException or RemoteRequestException or OperationCanceledException)
            {
                _error = ex.Message;
                _placeTime = default;
            }
        }
        if (_picker.SelectedLocation is not { } location) return;
        var moved = _chosen != location;
        if (_asking is not null || !moved && (_placeTime == now || DateTime.UtcNow < _placeRetry)) return;
        _chosen = location;
        _placeTime = now;
        _placeRetry = DateTime.UtcNow.AddSeconds(1);
        _asking = Task.Run(() => _session.GetWeatherPlaceAsync((float)location.Latitude, (float)location.Longitude, _stop.Token), _stop.Token);
    }

    private void ShowPlace(PlaceReport place)
    {
        _placePanel.Visibility = Visibility.Visible;
        _place.Children.Clear();
        _place.Children.Add(Text(PlaceText.Position(place.Lat, place.Lon) + (_picker.SelectedProvince is { } province ? $"   {province.Name}" : ""), 17, Color.White));
        _place.Children.Add(Text(place.Subtitle(), 13, Muted));
        foreach (var (name, value) in place.Now())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var label = Text(name, 14, Muted);
            label.Width = 105;
            row.Children.Add(label);
            row.Children.Add(Text(value, 14, Color.White));
            _place.Children.Add(row);
        }
        if (place.Tiles.Length == 16) AddTiles(place);
        _place.Children.Add(Text(place.Year(), 13, Muted));
        if (!place.HasYear) return;
        AddChart(place.YearDays, "Rain by month, mm/day", place.MonthlyRain, 0, Math.Max(2, place.MonthlyRain.Max()), new Color(58, 122, 189), bars: true);
        AddChart(place.YearDays, "Temperature by month, C", place.MonthlyT, place.MonthlyT.Min() - 1, Math.Max(place.MonthlyT.Min() + 4, place.MonthlyT.Max()), new Color(226, 120, 90), bars: false);
    }

    /// <summary>Air temperature of the sixteen 50 km subcells, north up; land has a light frame.</summary>
    private void AddTiles(PlaceReport place)
    {
        var colors = MapLayer.Find("temperature")!;
        _place.Children.Add(Text("Subcells: air, C (framed: land)", 13, Muted));
        for (var y = 3; y >= 0; y--)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (var x = 0; x < 4; x++)
            {
                var tile = place.Tiles[y * 4 + x];
                var c = colors.Color(tile.AirT);
                var text = Text(tile.AirT.ToString("F0", CultureInfo.InvariantCulture), 12, c.R + c.G + c.B > 380 ? Color.Black : Color.White);
                text.HorizontalAlignment = HorizontalAlignment.Center;
                row.Children.Add(new Border
                {
                    Width = 40, Height = 17, Content = text, BackgroundColor = new Color(c.R, c.G, c.B), Margin = new Thickness(0, 0, 2, 2),
                    BorderThickness = new Thickness(1, 1, 1, 1), BorderColor = tile.Land ? Color.White : Color.Transparent,
                });
            }
            _place.Children.Add(row);
        }
    }

    private void AddChart(int yearDays, string title, float[] values, float low, float high, Color color, bool bars)
    {
        const int height = 40;
        const int step = 21;
        _place.Children.Add(Text(string.Create(CultureInfo.InvariantCulture, $"{title}: {values.Min():F1} to {values.Max():F1}"), 13, Muted));
        var chart = new Grid { Width = 12 * step, Height = height + 13, HorizontalAlignment = HorizontalAlignment.Left };
        for (var month = 0; month < 12; month++)
        {
            var top = Math.Clamp((values[month] - low) / (high - low), 0, 1) * (height - 4);
            chart.Children.Add(new Border
            {
                Width = bars ? step - 5 : 7, Height = bars ? Math.Max(1, top) : 5, BackgroundColor = color,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(month * step + (bars ? 0 : 5), 0, 0, 13 + (bars ? 0 : top)),
            });
            var letter = Text(yearDays == YearPart.Earth ? "JFMAMJJASOND"[month].ToString() : (month + 1).ToString(CultureInfo.InvariantCulture), 11, Muted);
            letter.HorizontalAlignment = HorizontalAlignment.Left;
            letter.VerticalAlignment = VerticalAlignment.Bottom;
            letter.Margin = new Thickness(month * step + 4, 0, 0, 0);
            chart.Children.Add(letter);
        }
        _place.Children.Add(chart);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            // The painter must not be at work on a scene that is gone.
            Task.WaitAll([.. new Task?[] { _painting, _asking }.OfType<Task>()]);
        }
        catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException or IOException or TimeoutException
            or InvalidOperationException or InvalidDataException or ArgumentException or RemoteRequestException))
        {
            // Nobody is waiting for the map any more.
        }
        _stop.Dispose();
        _scene.Entities.Remove(_flow.Entity);
        _flow.Dispose();
        _texture?.Dispose();
    }
}
