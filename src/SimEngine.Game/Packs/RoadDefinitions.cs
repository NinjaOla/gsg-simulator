using System.Text.Json;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Packs;

public sealed record RoadType(decimal SpeedMultiplier, int Capacity, string Color);

public sealed record RoadStructure(bool CrossesWater = false, bool CrossesImpassableLand = false,
    bool Destructible = false, bool RequiresTransport = false, string? Color = null, int Width = 2);

public sealed record RoadSegment(GeoJsonFeature Source, string? Route, RoadType Type, RoadStructure Structure);

internal sealed record RoadDefinitions(IReadOnlyDictionary<string, RoadType> Types,
    IReadOnlyDictionary<string, RoadStructure> Structures)
{
    public static RoadDefinitions Load(IReadOnlyList<InstalledPack> stack)
    {
        var types = new LayeredRecord();
        var structures = new LayeredRecord();
        foreach (var pack in stack)
        {
            var folder = Path.Combine(pack.Root, "infrastructure");
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
            {
                var target = Path.GetFileName(file) switch
                {
                    "road-types.json" => types,
                    "structures.json" => structures,
                    _ => throw new InvalidDataException($"{file}: expected road-types.json or structures.json."),
                };
                target.Merge(LayeredRecord.ReadObject(file), file);
            }
        }

        var roadTypes = types.Build(LayerJson.Default.OrderedDictionaryStringRoadType);
        var roadStructures = structures.Build(LayerJson.Default.OrderedDictionaryStringRoadStructure);
        foreach (var (id, type) in roadTypes)
        {
            PackFiles.Identifier(id);
            if (type.SpeedMultiplier <= 0) throw PackContent.Invalid(types, $"{id}.speedMultiplier", "must be positive.");
            if (type.Capacity <= 0) throw PackContent.Invalid(types, $"{id}.capacity", "must be positive.");
            if (!Universe.IsColour(type.Color)) throw PackContent.Invalid(types, $"{id}.color", "must be #RRGGBB.");
        }
        foreach (var (id, structure) in roadStructures)
        {
            PackFiles.Identifier(id);
            if (structure.Width <= 0) throw PackContent.Invalid(structures, $"{id}.width", "must be positive.");
            if (structure.Color is { } color && !Universe.IsColour(color))
                throw PackContent.Invalid(structures, $"{id}.color", "must be #RRGGBB.");
        }
        return new(roadTypes, roadStructures);
    }

    public RoadSegment Resolve(GeoJsonFeature source)
    {
        var properties = source.Feature.GetProperty("properties");
        var type = Text("type") ?? "paved";
        var structure = Text("structure") ?? "normal";
        if (!Types.TryGetValue(type, out var roadType))
            throw new InvalidDataException($"{source.File}: unknown road type '{type}'.");
        if (!Structures.TryGetValue(structure, out var roadStructure))
            throw new InvalidDataException($"{source.File}: unknown road structure '{structure}'.");
        return new(source, Text("route"), roadType, roadStructure);

        string? Text(string field)
        {
            if (!properties.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null) return null;
            if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())) return value.GetString();
            throw new InvalidDataException($"{source.File}: road {field} must be a non-empty string.");
        }
    }
}
