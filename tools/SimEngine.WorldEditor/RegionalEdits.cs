using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

/// <summary>Climate zones and weather layers: what the regional weather of one scenario follows besides its averages.</summary>
public sealed partial record WorldProject
{
    /// <summary>Adds a zone, or changes the one with the old name. Cells painted with it follow.</summary>
    public WorldProject SetZone(int scenario, string? old, string name, ClimateZone zone)
    {
        var profile = RegionalProfile(scenario, new(LayerKind.Climate, Scenarios[scenario].Id));
        CheckName(name);
        return Regional(scenario, profile.ChangeZone(old, name, zone), Scenarios[scenario].WeatherLayers);
    }

    /// <summary>Its cells keep their averages, and its name as a label.</summary>
    public WorldProject RemoveZone(int scenario, string name)
    {
        var profile = RegionalProfile(scenario, new(LayerKind.Climate, Scenarios[scenario].Id));
        var zones = Copy(profile.ClimateZones);
        if (!zones.Remove(name)) throw new InvalidDataException($"Unknown climate zone: {name}.");
        return Regional(scenario, profile with { ClimateZones = zones.Count == 0 ? null : zones }, Scenarios[scenario].WeatherLayers);
    }

    public WorldProject PaintZone(int scenario, IEnumerable<int> indices, string name)
    {
        var profile = RegionalProfile(scenario, new(LayerKind.Climate, Scenarios[scenario].Id));
        return SetScenario(scenario, Scenarios[scenario] with { Environment = profile.WithZone(name, indices.ToHashSet()) });
    }

    /// <summary>Adds a layer, or changes the one with the old name.</summary>
    public WorldProject SetWeatherLayer(int scenario, string? old, string name, WeatherLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        var profile = RegionalProfile(scenario, new(LayerKind.Effect, Scenarios[scenario].Id, old ?? name));
        CheckName(name);
        var layers = Copy(Scenarios[scenario].WeatherLayers);
        if (old != null && !layers.ContainsKey(old)) throw new InvalidDataException($"Unknown weather layer: {old}.");
        if (name != old && layers.ContainsKey(name)) throw new InvalidDataException($"There already is a weather layer {name}.");
        layers = new(layers.Select(l => l.Key == old ? KeyValuePair.Create(name, layer) : l), StringComparer.Ordinal) { [name] = layer };
        return Regional(scenario, profile, layers);
    }

    public WorldProject RemoveWeatherLayer(int scenario, string name)
    {
        var profile = RegionalProfile(scenario, new(LayerKind.Effect, Scenarios[scenario].Id, name));
        var layers = Copy(Scenarios[scenario].WeatherLayers);
        if (!layers.Remove(name)) throw new InvalidDataException($"Unknown weather layer: {name}.");
        return Regional(scenario, profile, layers.Count == 0 ? null : layers);
    }

    private static OrderedDictionary<string, T> Copy<T>(OrderedDictionary<string, T>? records) => new(records ?? [], StringComparer.Ordinal);

    private EnvironmentProfile RegionalProfile(int scenario, EditLayer layer)
    {
        if (Planetary) throw new InvalidDataException("This planet has no averages, so it only has simulated weather. Use Planet.");
        var profile = Scenarios[scenario].Environment ?? throw new InvalidDataException("Create a global grid first.");
        WorldEdits.Require(this, layer, "change");
        return profile;
    }

    private WorldProject Regional(int scenario, EnvironmentProfile profile, OrderedDictionary<string, WeatherLayer>? layers)
    {
        CheckRegional(Scenarios[scenario].Id, profile, layers);
        return SetScenario(scenario, Scenarios[scenario] with { Environment = profile, WeatherLayers = layers });
    }

    private static void CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() != name) throw new InvalidDataException("Enter a name.");
    }

    internal static void CheckRegional(string path, EnvironmentProfile profile, OrderedDictionary<string, WeatherLayer>? layers)
    {
        foreach (var (name, zone) in profile.ClimateZones ?? [])
            if (zone == null || zone.Invalid() is not null || zone.TemperatureC == null && zone.RainMm == null)
                throw new InvalidDataException($"{path}: climate zone {name}: {(zone?.Invalid() is var (field, problem) ? $"{field} {problem}" : "enter temperature, rain or both.")}");
        foreach (var (name, layer) in layers ?? [])
            if (layer == null || layer.Invalid() is not null)
                throw new InvalidDataException($"{path}: weather layer {name}: {(layer?.Invalid() is var (field, problem) ? $"{field} {problem}" : "is empty.")}");
            else if (profile.Layers.Any(l => l.Id == name))
                throw new InvalidDataException($"{path}: {name} is also a painted effect. Choose another name.");
    }
}
