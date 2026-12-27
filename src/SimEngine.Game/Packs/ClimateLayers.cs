using System.Globalization;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Packs;

/// <summary>The folder <c>climate</c> of one body, built up by several packs.</summary>
internal sealed class ClimateLayers
{
    private const string CellsFile = "cells.json", SimulationFile = "simulation.json", GeographyFile = "geography.json", StartFolder = "start";
    private static readonly string[] Names = [CellsFile, SimulationFile, GeographyFile, .. SimulatedWeatherFiles.Names];

    private readonly LayeredRecord _simulation = new();
    private readonly LayeredRecord _geography = new();
    private readonly SortedDictionary<string, string> _files = new(StringComparer.Ordinal);
    private SortedDictionary<int, string> _starts = [];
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
                throw new InvalidDataException($"{path}: not part of a climate. Files: {string.Join(", ", Names)}. Folder: {StartFolder}.");
        }
        foreach (var other in PackFiles.Directories(folder).Where(d => Path.GetFileName(d) != StartFolder && !PackFiles.IsEmpty(d)))
            throw new InvalidDataException($"{other}: not part of a climate. The only folder is {StartFolder}.");

        // Starting weather belongs to one terrain, so a pack replaces all of it.
        var starts = new SortedDictionary<int, string>();
        if (Directory.Exists(Path.Combine(folder, StartFolder)))
            foreach (var path in Directory.EnumerateFiles(Path.Combine(folder, StartFolder)))
                starts.Add(Month(path), path);
        if (starts.Count > 0) _starts = starts;
    }

    private static int Month(string path) => Path.GetExtension(path) == ".state" && Path.GetFileNameWithoutExtension(path) is { Length: 2 } name &&
        int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var month) && month is >= 1 and <= 12
            ? month : throw new InvalidDataException($"{path}: starting weather is named after its month, 01.state to 12.state.");

    public SimulatedWeatherFiles Build()
    {
        if (!_simulation.IsSet) throw Missing(SimulationFile);
        if (!_files.ContainsKey(SimulatedWeatherFiles.TerrainFile)) throw Missing(SimulatedWeatherFiles.TerrainFile);
        var settings = _simulation.Build(LayerJson.Default.SimulatedWeatherSettings);
        if (settings.Invalid() is var (field, problem)) throw PackContent.Invalid(_simulation, field, problem);
        return new SimulatedWeatherFiles(settings, _geography.ToJson(), _files, _starts);
    }

    private InvalidDataException Missing(string name) => new($"{_folder}: simulatedWeather in body.json needs {name}.");
}
