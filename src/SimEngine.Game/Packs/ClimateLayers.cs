using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Packs;

/// <summary>The folder <c>climate</c> of one body, built up by several packs.</summary>
internal sealed class ClimateLayers
{
    private const string CellsFile = "cells.json", SimulationFile = "simulation.json", GeographyFile = "geography.json";
    private static readonly string[] Names = [CellsFile, SimulationFile, GeographyFile, .. SimulatedWeatherFiles.Names];

    private readonly LayeredRecord _simulation = new();
    private readonly LayeredRecord _geography = new();
    private readonly SortedDictionary<string, string> _files = new(StringComparer.Ordinal);
    private string _folder = "";

    public void Merge(string folder)
    {
        _folder = folder;
        foreach (var path in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (name == SimulationFile) _simulation.Merge(LayeredRecord.ReadObject(path), path);
            else if (name == GeographyFile) _geography.Merge(LayeredRecord.ReadObject(path), path);
            else if (SimulatedWeatherFiles.Names.Contains(name)) _files[name] = path;
            else if (!Names.Contains(name))
                throw new InvalidDataException($"{path}: not part of a climate. Files: {string.Join(", ", Names)}.");
        }
        foreach (var other in PackFiles.Directories(folder).Where(d => !PackFiles.IsEmpty(d)))
            throw new InvalidDataException($"{other}: a climate has no folders.");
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

    private InvalidDataException Missing(string name) => new($"{_folder}: simulatedWeather in body.json needs {name}.");
}
