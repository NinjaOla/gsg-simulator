using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Input;
using Stride.UI;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

internal enum MapMode { Terrain, ShadedTerrain, Transport, Climate, Temperature, Weather }

[Flags]
internal enum MapLayers
{
    None = 0, Borders = 1, Rivers = 2, Towns = 4, UrbanAreas = 8,
    Roads = 16, Railways = 32, Airports = 64, Ports = 128,
    Population = 256,
    Places = Towns | UrbanAreas,
    RailAndHubs = Railways | Airports | Ports,
}

internal sealed class MapModePanel
{
    private readonly List<(Func<bool> Checked, Border Box)> _boxes = [];
    private readonly StackPanel _layers = new() { Orientation = Orientation.Vertical };
    private readonly MapLayers _available;
    private readonly bool _hasWeather;
    private readonly bool _hasClimate;
    private readonly SimulatedWeatherOverlay? _simulated;
    private MapMode _base = MapMode.Terrain;
    private MapMode? _weather;
    private MapMode? _displayed;
    private MapLayers _terrain = MapLayers.Rivers | MapLayers.Places;
    private MapLayers _shaded;
    private MapLayers _transport;
    public Border Panel { get; }
    public MapMode Selected => _simulated?.Active == true ? MapMode.Weather : _weather ?? _base;
    public bool IsBaseMap => Selected == _base;
    public MapLayers VisibleLayers => Selected switch
    {
        MapMode.Terrain => _terrain,
        MapMode.ShadedTerrain => _shaded,
        MapMode.Transport => _transport,
        _ => MapLayers.None,
    };

    public MapModePanel(SpriteFont font, StrideSession session, bool hasWeather, bool hasClimate, SimulatedWeatherOverlay? simulated)
    {
        _hasWeather = hasWeather;
        _hasClimate = hasClimate;
        _simulated = simulated;
        _available = MapLayers.Borders;
        if (session.PhysicalLandPath == null) _terrain |= MapLayers.Borders;
        if (session.Rivers.Count > 0) _available |= MapLayers.Rivers;
        if (session.Roads.Count > 0) _available |= MapLayers.Roads;
        if (session.Railways.Count > 0) _available |= MapLayers.Railways;
        if (session.Hubs.Any(h => h.Airport)) _available |= MapLayers.Airports;
        if (session.Hubs.Any(h => !h.Airport)) _available |= MapLayers.Ports;
        if (session.Settlements.Any(s => s.Footprint == null)) _available |= MapLayers.Towns;
        if (session.Settlements.Any(s => s.Footprint != null)) _available |= MapLayers.UrbanAreas;
        _terrain &= _available;
        _shaded = _terrain;
        _transport = _available;
        if (session.Population != null) _available |= MapLayers.Population;
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        Panel = new Border
        {
            Content = stack, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 20, 20), Padding = new Thickness(14, 10, 14, 10),
            BackgroundColor = new Color(9, 20, 38, 235), CanBeHitByUser = true,
        };
        stack.Children.Add(new TextBlock { Font = font, Text = "Map modes", TextSize = 20, TextColor = Color.White });
        Mode(MapMode.Terrain, "Terrain");
        Mode(MapMode.ShadedTerrain, "Shaded terrain");
        if ((_available & (MapLayers.Roads | MapLayers.RailAndHubs)) != 0)
            Mode(MapMode.Transport, "Transport");
        if (hasWeather)
        {
            if (hasClimate) Mode(MapMode.Climate, "Climate   W");
            Mode(MapMode.Temperature, hasClimate ? "Temperature" : "Temperature   W");
        }
        if (hasWeather || simulated != null) Mode(MapMode.Weather, "Weather");
        stack.Children.Add(_layers);
        _layers.Children.Add(new TextBlock { Font = font, Text = "Layers", TextSize = 18, TextColor = Color.White });
        Layer(MapLayers.Borders, "Borders");
        Layer(MapLayers.Rivers, "Rivers");
        Layer(MapLayers.Towns, "Settlements");
        Layer(MapLayers.UrbanAreas, "Urban areas");
        Layer(MapLayers.Population, "Population");
        Layer(MapLayers.Roads, "Roads   J");
        Layer(MapLayers.Railways, "Railways");
        Layer(MapLayers.Airports, "Airports");
        Layer(MapLayers.Ports, "Ports");
        Refresh();

        void Mode(MapMode mode, string label) => Add(stack, label, () => Selected == mode, () => Select(mode));

        void Layer(MapLayers layer, string label)
        {
            if ((_available & layer) != 0)
                Add(_layers, label, () => (VisibleLayers & layer) != 0, () => Toggle(layer));
        }

        void Add(StackPanel parent, string label, Func<bool> active, Action click)
        {
            var box = new Border
            {
                Width = 16, Height = 16, BorderThickness = new Thickness(2, 2, 2, 2),
                BorderColor = new Color(177, 204, 230), Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            _boxes.Add((active, box));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Width = 165 };
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Font = font, Text = label, TextSize = 18, TextColor = Color.White });
            var button = new Button { Name = label, Content = row, SizeToContent = true, Padding = new Thickness(0, 3, 0, 3) };
            button.Click += (_, _) => click();
            parent.Children.Add(button);
        }
    }

    public void Update(InputManager input, bool home)
    {
        Panel.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        if (!home) return;
        if (_hasWeather && input.IsKeyPressed(Keys.W))
            Select(_hasClimate ? MapMode.Climate : Selected switch
            {
                MapMode.Temperature => MapMode.Weather,
                MapMode.Weather => _base,
                _ => MapMode.Temperature,
            });
        if (IsBaseMap)
        {
            if (input.IsKeyPressed(Keys.J)) Toggle(MapLayers.Roads);
            if (input.IsKeyPressed(Keys.C)) Toggle(MapLayers.Places);
            if (input.IsKeyPressed(Keys.K)) Toggle(MapLayers.RailAndHubs);
        }
        if (_displayed != Selected) Refresh();
    }

    private void Select(MapMode mode)
    {
        if (mode is MapMode.Terrain or MapMode.ShadedTerrain or MapMode.Transport) _base = mode;
        if (_simulated != null)
            _simulated.Active = mode == MapMode.Weather && !_simulated.Active;
        else
            _weather = mode == _base || mode == _weather ? null : mode;
        Refresh();
    }

    private void Toggle(MapLayers group)
    {
        group &= _available;
        var next = (VisibleLayers & group) != 0 ? VisibleLayers & ~group : VisibleLayers | group;
        if (_base == MapMode.Transport) _transport = next;
        else if (_base == MapMode.ShadedTerrain) _shaded = next;
        else _terrain = next;
        Refresh();
    }

    private void Refresh()
    {
        _displayed = Selected;
        _layers.Visibility = IsBaseMap ? Visibility.Visible : Visibility.Collapsed;
        Panel.Margin = new Thickness(0, 0, _simulated?.Active == true ? 260 : 20, 20);
        foreach (var (active, box) in _boxes)
            box.BackgroundColor = active() ? new Color(248, 205, 103) : Color.Transparent;
    }
}
