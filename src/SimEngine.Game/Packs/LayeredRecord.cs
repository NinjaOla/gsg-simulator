using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace SimEngine.Game.Packs;

/// <summary>
/// One record built up by several packs. A later file changes only the fields it has: objects merge,
/// lists are replaced and null removes. Remembers which file set each field, for error messages and asset paths.
/// </summary>
internal sealed class LayeredRecord
{
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };
    private readonly JsonObject _json = [];
    private readonly Dictionary<string, string> _sources = new(StringComparer.Ordinal);
    private string _lastFile = "";

    public static JsonObject ReadObject(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return JsonNode.Parse(stream, documentOptions: Strict) as JsonObject
                ?? throw new InvalidDataException($"{file}: expected a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}: {ex.Message}", ex);
        }
    }

    public bool IsSet => _lastFile.Length > 0;
    public string ToJson() => _json.ToJsonString();
    public JsonNode? Get(string field) => _json[field];

    public void Merge(JsonObject changes, string file)
    {
        _lastFile = file;
        Merge(_json, changes, "$", file);
    }

    private void Merge(JsonObject target, JsonObject changes, string parent, string file)
    {
        foreach (var (key, value) in changes)
        {
            var path = $"{parent}.{key}";
            switch (value)
            {
                case null:
                    // A field that an earlier pack already removed is fine; one that never existed is a mistake.
                    if (!_sources.ContainsKey(path))
                        throw new InvalidDataException($"{file}: {path[2..]} is null, but no pack below sets it.");
                    target.Remove(key);
                    break;
                case JsonObject nested:
                    if (target[key] is not JsonObject existing) target[key] = existing = [];
                    Merge(existing, nested, path, file);
                    break;
                default:
                    target[key] = value.DeepClone();
                    break;
            }
            _sources[path] = file;
        }
    }

    /// <summary>The file that last set a field such as <c>look.low</c>, or changed the record if no file set it.</summary>
    public string FileOf(string? field)
    {
        for (var path = field ?? ""; path.Length > 0; path = path[..Math.Max(0, path.LastIndexOfAny(['.', '[']))])
            if (_sources.TryGetValue($"$.{path}", out var file)) return file;
        return _lastFile;
    }

    public T Build<T>(JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return _json.Deserialize(type)!;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{FileOf(ex.Path?.TrimStart('$', '.'))}: {ex.Message}", ex);
        }
    }
}
