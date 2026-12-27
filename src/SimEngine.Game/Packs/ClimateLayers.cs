using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Packs;

/// <summary>The folder <c>climate</c> of one body, built up by several packs.</summary>
internal sealed class ClimateLayers
{
    private const string CellsFile = "cells.json", NormalsFile = "normals.json", ZonesFile = "climateZones.json", LayersFile = "layers.json", SimulationFile = "simulation.json", GeographyFile = "geography.json",
        Regional = "regional", Simulated = "simulated";
    /// <summary>The files of each folder. The weather grid is for both kinds of weather.</summary>
    private static readonly Dictionary<string, string[]> Names = new()
    {
        [""] = [CellsFile],
        [Regional] = [NormalsFile, ZonesFile, LayersFile],
        [Simulated] = [SimulationFile, GeographyFile, .. SimulatedWeatherFiles.Names],
    };

    private readonly LayeredRecord _simulation = new();
    private readonly LayeredRecord _geography = new();
    private readonly LayeredRecord _zones = new();
    private readonly LayeredRecord _layers = new();
    private readonly SortedDictionary<string, string> _files = new(StringComparer.Ordinal);
    private readonly List<string> _normals = [];
    private string _folder = "";

    /// <summary>Averages for the weather grid, lowest pack first.</summary>
    public IReadOnlyList<string> Normals => _normals;

    /// <summary>A pack brings its own weather grid. The averages of the packs below were for another one.</summary>
    public void ReplaceGrid() => _normals.Clear();

    public void Merge(string folder)
    {
        _folder = folder;
        foreach (var other in PackFiles.Directories(folder).Where(d => !Names.ContainsKey(Path.GetFileName(d)) && !PackFiles.IsEmpty(d)))
            throw new InvalidDataException($"{other}: not part of a climate. Folders: {Regional}, {Simulated}.");
        foreach (var (part, names) in Names)
        {
            var place = Path.Combine(folder, part);
            if (!Directory.Exists(place)) continue;
            if (part.Length > 0 && PackFiles.Directories(place).FirstOrDefault(d => !PackFiles.IsEmpty(d)) is { } deeper)
                throw new InvalidDataException($"{deeper}: {part} has no folders.");
            foreach (var path in Directory.EnumerateFiles(place).Order(StringComparer.Ordinal))
            {
                var name = Path.GetFileName(path);
                if (!names.Contains(name))
                    throw new InvalidDataException(Names.FirstOrDefault(n => n.Value.Contains(name)) is { Key: { } right }
                        ? $"{path}: belongs in {Path.Combine(folder, right)}." : $"{path}: not part of a climate. Files: {string.Join(", ", names)}.");
                if (name == SimulationFile) _simulation.Merge(LayeredRecord.ReadObject(path), path);
                else if (name == GeographyFile) _geography.Merge(LayeredRecord.ReadObject(path), path);
                else if (name == ZonesFile) _zones.Merge(LayeredRecord.ReadObject(path), path);
                else if (name == LayersFile) _layers.Merge(LayeredRecord.ReadObject(path), path);
                else if (name == NormalsFile) _normals.Add(path);
                else if (part == Simulated) _files[name] = path;
            }
        }
    }

    public OrderedDictionary<string, ClimateZone> BuildZones()
    {
        if (!_zones.IsSet) return [];
        var zones = _zones.Build(LayerJson.Default.OrderedDictionaryStringClimateZone);
        foreach (var (name, zone) in zones)
            if (zone.Invalid() is var (field, problem)) throw PackContent.Invalid(_zones, $"{name}.{field}", problem);
        return zones;
    }

    public OrderedDictionary<string, WeatherLayer> BuildLayers()
    {
        if (!_layers.IsSet) return [];
        var layers = _layers.Build(LayerJson.Default.OrderedDictionaryStringWeatherLayer);
        foreach (var (name, layer) in layers)
            if (layer.Invalid() is var (field, problem)) throw PackContent.Invalid(_layers, $"{name}.{field}", problem);
        return layers;
    }

    public SimulatedWeatherFiles Build(BodySpec body)
    {
        if (!_simulation.IsSet) throw Missing(SimulationFile);
        if (!_files.ContainsKey(SimulatedWeatherFiles.TerrainFile)) throw Missing(SimulatedWeatherFiles.TerrainFile);
        var settings = _simulation.Build(LayerJson.Default.SimulatedWeatherSettings);
        if (settings.Invalid() is var (field, problem)) throw PackContent.Invalid(_simulation, field, problem);
        if (settings.DayHours * 3 > body.YearDays * 24) throw PackContent.Invalid(_simulation, "dayHours", "must leave at least 3 days in the year.");
        return new SimulatedWeatherFiles(settings, _geography.ToJson(), _files) { RadiusKm = body.RadiusKm, YearDays = body.YearDays };
    }

    private InvalidDataException Missing(string name) => new($"{Path.Combine(_folder, Simulated)}: simulatedWeather in body.json needs {name}.");
}
