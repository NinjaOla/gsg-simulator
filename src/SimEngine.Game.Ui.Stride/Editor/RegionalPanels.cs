using System.Globalization;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;
using SimEngine.WorldEditor;
using Stride.Core.Mathematics;
using Stride.UI.Controls;
using Stride.UI.Panels;

namespace SimEngine.Game.Ui.Stride;

/// <summary>Climate zones, in the tool Climate, and weather layers, in the tool Effects.</summary>
internal sealed partial class WorldEditorScene
{
    private static readonly string[] Timings = ["Always", "Parts of the year", "Cycle of years", "Random swings", "Storms", "CO2 in the air", "Deposit, such as ash"];
    private static readonly ThermalSurface[] Grounds = [ThermalSurface.Desert, ThermalSurface.Grassland, ThermalSurface.Forest, ThermalSurface.Ocean];

    /// <summary>Zones and layers, and not the older averages and painted effects.</summary>
    private bool _regional = true;
    private bool _zoneAreas, _force;
    private int _zone, _weatherLayer, _area;

    private bool ZonesOpen => _tool == PaintTool.Climate && _regional && Current.Environment is { GridColumns: not null };
    private bool LayersOpen => _tool == PaintTool.Effects && _regional && Current.Environment != null;
    private bool DrawsAreas => LayersOpen || ZonesOpen && _zoneAreas;
    private OrderedDictionary<string, ClimateZone> Zones => Current.Environment?.ClimateZones ?? [];
    private OrderedDictionary<string, WeatherLayer> WeatherLayers => Current.WeatherLayers ?? [];
    private string? ZoneName => Zones.Count == 0 ? null : Zones.GetAt(_zone = Math.Clamp(_zone, 0, Zones.Count - 1)).Key;
    private string? LayerName => WeatherLayers.Count == 0 ? null : WeatherLayers.GetAt(_weatherLayer = Math.Clamp(_weatherLayer, 0, WeatherLayers.Count - 1)).Key;

    /// <summary>The selected effect in the grid that is on the map.</summary>
    private int ShownLayer(Scenario display)
    {
        if (!LayersOpen) return _layer;
        var name = LayerName;
        return display.Environment!.Layers.ToList().FindIndex(l => l.Id == name);
    }

    private void RegionalParts(StackPanel p, string regional, string other) =>
        Choice(p, regional, () => _regional = true, _regional, other, () => _regional = false, !_regional);

    /// <summary>Two buttons, of which one is on.</summary>
    private void Choice(StackPanel p, string first, Action a, bool firstOn, string second, Action b, bool secondOn)
    {
        var row = Row(p);
        Button(row[0], first, () => Turn(a), firstOn);
        Button(row[1], second, () => Turn(b), secondOn);

        void Turn(Action action)
        {
            action();
            _polygon = false;
            CancelGesture();
            _refresh = true;
        }
    }

    private void ZonesPanel(StackPanel p)
    {
        if (ZoneName is not { } name)
        {
            Label(p, "A climate zone is a kind of climate, such as a cold desert: temperature and rain for each part of the year.");
            Button(p, "New zone", () => Add(new() { Color = "#BD9480", Surface = ThermalSurface.Grassland, TemperatureC = Year(10), RainMm = Year(50) }));
            return;
        }
        var zone = Zones[name];
        Dropdown(p, "Climate zone", Zones.Count, _zone, i => Zones.GetAt(i).Key, i =>
        {
            _zone = i;
            _area = 0;
            CancelGesture();
        });
        var row = Row(p);
        var title = Field(row[0], "Name", name);
        var color = Field(row[1], "Colour", zone.Color ?? "");
        YearPart(p);
        row = Row(p);
        var warm = Field(row[0], "Temperature (C)", Shown(zone.TemperatureC));
        var rain = Field(row[1], "Rain (mm a month)", Shown(zone.RainMm));
        Pair(p, "Apply", () => Apply(false), "All 12 parts", () => Apply(true));
        row = Row(p);
        Button(row[0], $"{zone.Surface ?? ThermalSurface.Grassland}", () => Set(name, zone with
        {
            Surface = Grounds[(Array.IndexOf(Grounds, zone.Surface ?? ThermalSurface.Grassland) + 1) % Grounds.Length],
        }));
        Button(row[1], $"Monsoon: {(zone.Monsoon == true ? "on" : "off")}", () => Set(name, zone with { Monsoon = zone.Monsoon != true }), zone.Monsoon == true);
        Pair(p, "Copy as new", () => Add(zone with { Areas = null }), "Remove", () => Edit(_world.RemoveZone(_scenario, name)));
        Choice(p, "Paint cells", () => _zoneAreas = false, !_zoneAreas, "Draw areas", () => _zoneAreas = true, _zoneAreas);
        if (_zoneAreas) AreaButtons(p, zone.Areas);
        else Label(p, "Paint the zone on cells. Shift-click picks the zone of a cell. Painted cells follow later changes.");
        Label(p, "Values are for the north. The south is half a year later. Blank temperature or rain = what the cells had.");

        string Shown(decimal[]? values) => values?[_month].ToString(CultureInfo.InvariantCulture) ?? "";
        void Set(string title, ClimateZone value) => Edit(_world.SetZone(_scenario, name, title, value));
        void Apply(bool all) => Set(title.Text.Trim(), zone with
        {
            Color = color.Text.Trim() is { Length: > 0 } text ? text : null,
            TemperatureC = Months(zone.TemperatureC, warm, all), RainMm = Months(zone.RainMm, rain, all),
        });
        void Add(ClimateZone value)
        {
            Edit(_world.SetZone(_scenario, null, Free("Zone", Zones.Keys), value));
            _zone = Zones.Count - 1;
        }
        decimal[]? Months(decimal[]? old, EditText field, bool all)
        {
            if (string.IsNullOrWhiteSpace(field.Text)) return null;
            var value = Amount(field);
            return all || old == null ? Year(value) : With(old, field);
        }
    }

    private void WeatherLayersPanel(StackPanel p)
    {
        if (LayerName is not { } name)
        {
            Label(p, "A layer pushes the weather away from its averages, such as a monsoon, hurricanes or an ice age. It says where, when and how much.");
            Button(p, "New layer", Add);
            return;
        }
        var layer = WeatherLayers[name];
        var when = layer.When ?? new();
        var force = layer.Force;
        Dropdown(p, "Weather layer", WeatherLayers.Count, _weatherLayer, i => WeatherLayers.GetAt(i).Key, i =>
        {
            _weatherLayer = i;
            _area = 0;
            CancelGesture();
        });
        Choice(p, "Where, when", () => _force = false, !_force, "Force", () => _force = true, _force);
        if (_force) ForceFields();
        else
        {
            var title = Field(p, "Name", name);
            var kind = Timing(when);
            Dropdown(p, "When", Timings.Length, kind, i => Timings[i], i => { if (i != kind) Set(name, Start(layer, i)); });
            Times(title);
            AreaButtons(p, layer.Areas);
        }
        Pair(p, "New layer", Add, "Remove", () => Edit(_world.RemoveWeatherLayer(_scenario, name)));

        void Set(string title, WeatherLayer value) => Edit(_world.SetWeatherLayer(_scenario, name, title, value));
        void Add()
        {
            Edit(_world.SetWeatherLayer(_scenario, null, Free("Layer", WeatherLayers.Keys.Concat(Profile.Layers.Select(l => l.Id))), new(new(TemperatureC: 1))));
            _weatherLayer = WeatherLayers.Count - 1;
            _force = false;
        }

        void ForceFields()
        {
            var (warm, _) = One(when.Co2 != null ? "Degrees for each doubling" : "Temperature (C)", force.TemperatureC);
            if (when.Co2 != null)
            {
                Button(p, "Apply force", () => Set(name, layer with { Force = new(TemperatureC: Amount(warm)) }));
                Label(p, "CO2 only changes the temperature.");
                return;
            }
            var (chance, amount) = Two("Wet days", force.RainChance, "Rain on them", force.RainAmount);
            var (dry, swings) = Two("Evaporation", force.Evaporation, "Day to day", force.Variation);
            var (storm, storms) = Two("Storm rain (mm)", force.StormRainMm, "Storm chance", force.StormChance);
            Button(p, "Apply force", () => Set(name, layer with
            {
                Force = new(Amount(warm), Amount(chance), Amount(amount), Amount(dry), Amount(swings), Amount(storm), Amount(storms)),
            }));
            Label(p, "Shares of the usual weather: 0.2 is a fifth more, -0.2 a fifth less. Storm rain is the least rain a day in a storm. Storm chance is for the storms of other layers here.");
        }

        void Times(EditText title)
        {
            Func<LayerTiming> read = () => new();
            EditText? fade = null;
            if (when.Months is { } months)
            {
                YearPart(p);
                var strength = Field(p, "Strength (0 to 1)", Plain(months[_month]));
                read = () => new(Months: With(months, strength));
            }
            else if (when.CycleYears is { } years)
            {
                var (length, start) = Two("Years", years, "Starts in year", when.StartYear);
                var curve = Field(p, "Curve (-1 to 1, ends as it began)", string.Join(' ', when.Curve!.Select(Plain)));
                read = () => new(CycleYears: Whole(length), Curve: Numbers(curve), StartYear: Whole(start));
            }
            else if (when.ChancePerMonth is { } chances)
            {
                YearPart(p);
                var chance = Field(p, "Chance of a storm (0 to 1)", Plain(chances[_month]));
                var (shortest, longest) = Two("Shortest (days)", when.Days![0], "Longest (days)", when.Days[1]);
                (var size, fade) = Two("Radius (km)", (decimal)when.RadiusKm!.Value, "Fades over (km)", (decimal)layer.FadeKm);
                read = () => new(ChancePerMonth: With(chances, chance), Days: [Whole(shortest), Whole(longest)], RadiusKm: (double)Amount(size));
            }
            else if (when.Co2 is { } gas)
            {
                var (normal, start) = Two("Normal (tonnes)", gas.NormalTonnes, "At start (tonnes)", gas.StartTonnes);
                var (uptake, slow) = Two("Uptake a month", gas.UptakePerMonth, "Slow by (months)", gas.ResponseMonths);
                read = () => new(Co2: gas with { NormalTonnes = Amount(normal), StartTonnes = Amount(start), UptakePerMonth = Amount(uptake), ResponseMonths = Whole(slow) });
            }
            else if (when.Deposit is { } ash)
            {
                var full = Field(p, "Full amount for a cell", $"{ash.Full}");
                var (fades, spreads) = Two("Fades a day", ash.FadePerDay, "Spreads a day", ash.SpreadPerDay);
                read = () => new(Deposit: ash with { Full = (long)Amount(full), FadePerDay = Amount(fades), SpreadPerDay = Amount(spreads) });
            }
            else if (when.SwingDays is { } days)
            {
                (var slow, fade) = Two("Takes (days)", days, "Fades over (km)", (decimal)layer.FadeKm);
                read = () => new(SwingDays: Whole(slow));
            }
            if (fade == null && !(when.Co2 != null || when.Deposit != null)) fade = Field(p, "Fades over (km outside its areas)", Text(layer.FadeKm));
            Button(p, "Apply values", () => Set(title.Text.Trim(), layer with { When = Timing(when) == 0 ? null : read(), FadeKm = fade == null ? 0 : Read(fade) }));
        }

        (EditText, EditText?) One(string label, decimal value) => (Field(p, label, Plain(value)), null);
        (EditText, EditText) Two(string first, decimal a, string second, decimal b)
        {
            var row = Row(p);
            return (Field(row[0], first, Plain(a)), Field(row[1], second, Plain(b)));
        }
    }

    private static int Timing(LayerTiming when) => when.Months != null ? 1 : when.CycleYears != null ? 2 : when.SwingDays != null ? 3 :
        when.ChancePerMonth != null ? 4 : when.Co2 != null ? 5 : when.Deposit != null ? 6 : 0;

    /// <summary>The layer with another kind of timing and usual values for it.</summary>
    private static WeatherLayer Start(WeatherLayer layer, int kind)
    {
        var next = layer with
        {
            When = kind switch
            {
                1 => new(Months: [0, 0, 0, 0, 0.5m, 1, 1, 1, 0.5m, 0, 0, 0]),
                2 => new(CycleYears: 100, Curve: [0, 1, 0]),
                3 => new(SwingDays: 10),
                4 => new(ChancePerMonth: [0, 0, 0, 0, 0, 0.1m, 0.2m, 0.3m, 0.3m, 0.1m, 0, 0], Days: [1, 4], RadiusKm: 500),
                5 => new(Co2: new(3_000_000_000_000, 3_000_000_000_000)),
                6 => new(Deposit: new(1_000, 0.005m, 0.01m)),
                _ => null,
            },
        };
        return kind switch
        {
            4 when next.Force.StormRainMm == 0 => next with { Force = next.Force with { StormRainMm = 30 } },
            5 => next with { FadeKm = 0, Force = new(TemperatureC: next.Force.TemperatureC == 0 ? 3 : next.Force.TemperatureC) },
            6 => next with { FadeKm = 0 },
            _ => next,
        };
    }

    private void AreaButtons(StackPanel p, float[][][]? areas)
    {
        if (areas == null)
        {
            Label(p, LayersOpen ? "Everywhere. Click an outline on the map and Apply to limit it to an area." : "No areas yet. Click an outline on the map, then Apply.");
            return;
        }
        _area = Math.Clamp(_area, 0, areas.Length - 1);
        Dropdown(p, "Area", areas.Length, _area, i => $"Area {i + 1} of {areas.Length}", i =>
        {
            _area = i;
            CancelGesture();
        });
        Pair(p, "Edit shape", () => StartShape($"area {_area + 1}", areas[_area].Select(a => new MapPoint(a[1], a[0]))),
            "Remove area", () => SetAreas(areas.Length == 1 ? null : [.. areas.Where((_, i) => i != _area)]));
    }

    private float[][][]? Areas => ZonesOpen ? ZoneName is { } zone ? Zones[zone].Areas : null : LayerName is { } layer ? WeatherLayers[layer].Areas : null;

    private void SetAreas(float[][][]? areas)
    {
        if (ZonesOpen)
        {
            var name = ZoneName ?? throw new InvalidDataException("Add a zone first.");
            Edit(_world.SetZone(_scenario, name, name, Zones[name] with { Areas = areas }));
        }
        else
        {
            var name = LayerName ?? throw new InvalidDataException("Add a layer first.");
            var layer = WeatherLayers[name];
            // Without areas there is no outside to fade over.
            Edit(_world.SetWeatherLayer(_scenario, name, name, layer with { Areas = areas, FadeKm = areas == null ? 0 : layer.FadeKm }));
        }
    }

    /// <summary>Apply on the left: adds the clicked area, or changes the chosen one.</summary>
    private void FinishArea()
    {
        var outline = ClimateGrid.Outline(_vertices);
        if (_vertices.Zip(_vertices.Skip(1).Append(_vertices[0])).Any(e => Math.Abs(e.First.X - e.Second.X) > 180) || outline.IsEmpty)
            throw new InvalidDataException("An area cannot cross the date line. Draw one on each side.");
        float[][] area = [.. _vertices.Select(v => new[] { (float)Math.Round(v.Y, 2), (float)Math.Round(v.X, 2) })];
        var areas = Areas ?? [];
        var changed = _redrawn != null;
        SetAreas(changed ? [.. areas.Select((a, i) => i == _area ? area : a)] : [.. areas, area]);
        if (!changed) _area = areas.Length;
        _message.Text = "Applied.";
    }

    private void DrawCheck() => WorldEdits.Require(_world, ZonesOpen ? new(LayerKind.Climate, Current.Id) :
        new(LayerKind.Effect, Current.Id, LayerName ?? throw new InvalidDataException("Add a layer first.")), "draw");

    /// <summary>All areas of the zones or layers, with whose they are.</summary>
    private IEnumerable<(int Item, int Area, MapShape Shape)> AreaShapes()
    {
        var items = ZonesOpen ? Zones.Select(z => (z.Value.Areas, Selected: z.Key == ZoneName)) : WeatherLayers.Select(l => (l.Value.Areas, Selected: l.Key == LayerName));
        return items.SelectMany((item, i) => (item.Areas ?? []).Select((area, k) => (i, k, new MapShape([.. area.Select(a => new Coordinate(a[1], a[0]))],
            true, true, false, !item.Selected ? Faint : k == _area ? Chosen : Color.Gold))));
    }

    private void ChooseArea(int found)
    {
        var (item, area, _) = AreaShapes().ElementAt(found);
        if (ZonesOpen) _zone = item;
        else _weatherLayer = item;
        _area = area;
    }

    private void PickZone(int cell)
    {
        var region = (_compiled ?? Profile).Cells[cell].Region;
        if (Zones.IndexOf(region) is >= 0 and var found) _zone = found;
        else _message.Text = $"{region} is only a label here, not a climate zone.";
    }

    private static string Free(string word, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.Ordinal);
        var number = 1;
        while (used.Contains($"{word} {number}")) number++;
        return $"{word} {number}";
    }

    private static decimal[] Year(decimal value) => [.. Enumerable.Repeat(value, 12)];
    private static string Plain(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private void YearPart(StackPanel p) =>
        Dropdown(p, "Part of the year", 12, _month, i => $"{i + 1}: {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(i + 1)}", i => _month = i);

    private decimal[] With(decimal[] year, EditText field) => [.. year.Select((v, i) => i == _month ? Amount(field) : v)];
    private static decimal[] Numbers(EditText field) => [.. field.Text.Split((char[])[' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(t => Parse(field, t))];
    private static decimal Amount(EditText field) => Parse(field, field.Text);
    private static int Whole(EditText field) => (int)Math.Clamp(Math.Round(Amount(field)), int.MinValue, int.MaxValue);
    private static decimal Parse(EditText field, string text) => decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        ? value : throw new InvalidDataException($"{field.Name}: enter numbers such as 0.5, with spaces between them.");
}
