using System.Text.Json;
using System.Text.Json.Nodes;

namespace SimEngine.Game.Packs;

public readonly record struct GeoJsonFeature(string File, JsonElement Feature);

internal sealed class MapLayers
{
    public GeoJsonLayer Roads { get; } = new();
    public GeoJsonLayer Rivers { get; } = new();
    public GeoJsonLayer Cities { get; } = new();
    public GeoJsonLayer Railways { get; } = new();
    public GeoJsonLayer Airports { get; } = new();
    public GeoJsonLayer Ports { get; } = new();
    public GeoJsonLayer Impassable { get; } = new();

    public void Merge(string folder, JsonObject changes)
    {
        Roads.Merge(folder, "roads", changes);
        Rivers.Merge(folder, "rivers", changes);
        Cities.Merge(folder, "cities", changes);
        Railways.Merge(folder, "railways", changes);
        Airports.Merge(folder, "airports", changes);
        Ports.Merge(folder, "ports", changes);
        Impassable.Merge(folder, "impassable", changes);
    }
}

/// <summary>One set of files per contributing pack. Only clients drawing the layer read the geometry.</summary>
public sealed class GeoJsonLayer
{
    private readonly List<string[]> _packs = [];
    internal GeoJsonLayer() { }
    internal IEnumerable<string> Files => _packs.SelectMany(files => files);

    internal void Merge(string folder, string field, JsonObject changes)
    {
        var declared = changes.TryGetPropertyValue(field, out var value);
        if (declared && value == null)
        {
            _packs.Clear();
            return;
        }

        var name = field + "/";
        if (declared && (value is not JsonValue text || !text.TryGetValue(out name) || name == null))
            throw new InvalidDataException($"{folder}/body.json: {field} must be a file or directory.");
        var path = PackFiles.RelativePath(folder, name.EndsWith('/') ? name[..^1] : name);
        if (Directory.Exists(path))
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false, MatchCasing = MatchCasing.CaseInsensitive,
            };
            var files = Directory.EnumerateFiles(path, "*.geojson", options)
                .OrderBy(f => Path.GetRelativePath(path, f).Replace(Path.DirectorySeparatorChar, '/'), StringComparer.Ordinal)
                .ToArray();
            if (files.Length == 0)
            {
                if (!declared) return;
                throw new InvalidDataException($"{path}: no GeoJSON files for {field}.");
            }
            _packs.Add(files);
        }
        else
        {
            if (!declared) return;
            if (name.EndsWith('/') || !File.Exists(path)) throw new InvalidDataException($"Missing asset: {path}");
            _packs.Clear();
            _packs.Add([path]);
        }
        changes[field] = path;
    }

    public IReadOnlyList<GeoJsonFeature> ReadFeatures()
    {
        var features = new OrderedDictionary<string, GeoJsonFeature>(StringComparer.Ordinal);
        foreach (var files in _packs)
        {
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in files)
            {
                try
                {
                    using var stream = File.OpenRead(file);
                    using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowDuplicateProperties = false });
                    var root = doc.RootElement;
                    if (root.GetProperty("type").GetString() != "FeatureCollection")
                        throw new InvalidDataException($"{file}: expected a GeoJSON FeatureCollection.");
                    var index = 0;
                    foreach (var feature in root.GetProperty("features").EnumerateArray())
                    {
                        index++;
                        if (feature.GetProperty("type").GetString() != "Feature")
                            throw new InvalidDataException($"{file}: expected Feature at entry {index}.");
                        var id = feature.TryGetProperty("id", out var key) ? key.GetString() : null;
                        if (id != null && (string.IsNullOrWhiteSpace(id) || id.Contains('\0')))
                            throw new InvalidDataException($"{file}: invalid feature ID at entry {index}.");
                        if (id != null && !seen.TryAdd(id, file))
                            throw new InvalidDataException($"{file}: duplicate feature ID '{id}' in this pack (first in {seen[id]}).");
                        var properties = feature.GetProperty("properties");
                        if (properties.TryGetProperty("remove", out var remove) && remove.GetBoolean())
                        {
                            if (id == null || feature.GetProperty("geometry").ValueKind != JsonValueKind.Null || !features.Remove(id))
                                throw new InvalidDataException($"{file}: removal requires an existing ID and null geometry at entry {index}.");
                            continue;
                        }
                        // Anonymous features from older files append, but cannot be targeted by a mod.
                        features[id ?? $"\0{file}:{index}"] = new(file, feature.Clone());
                    }
                }
                catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    throw new InvalidDataException($"{file}: invalid GeoJSON: {ex.Message}", ex);
                }
            }
        }
        return [.. features.Values];
    }
}
