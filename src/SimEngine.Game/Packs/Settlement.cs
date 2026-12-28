using System.Text.Json;
using SimEngine.Game.Worlds;

namespace SimEngine.Game.Packs;

public sealed record SettlementType(int Size, string Color, float MinZoom)
{
    internal static IReadOnlyDictionary<string, SettlementType> Build(LayeredRecord record)
    {
        var types = record.Build(LayerJson.Default.OrderedDictionaryStringSettlementType);
        foreach (var (id, type) in types)
        {
            PackFiles.Identifier(id);
            if (type.Size <= 0) throw PackContent.Invalid(record, $"{id}.size", "must be positive.");
            if (!Universe.IsColour(type.Color)) throw PackContent.Invalid(record, $"{id}.color", "must be #RRGGBB.");
            if (!float.IsFinite(type.MinZoom) || type.MinZoom < 0)
                throw PackContent.Invalid(record, $"{id}.minZoom", "must be finite and non-negative.");
        }
        return types;
    }
}

/// <summary>Static map information, not additional residents to seed into a province.</summary>
public sealed record Settlement(string Id, string Name, string Type, long Population, int? PopulationYear,
    double Longitude, double Latitude, SettlementType Style)
{
    internal static Settlement Read(GeoJsonFeature source, IReadOnlyDictionary<string, SettlementType> types)
    {
        var (file, feature) = source;
        try
        {
            var id = feature.GetProperty("id").GetString();
            var properties = feature.GetProperty("properties");
            var name = properties.GetProperty("name").GetString();
            var type = properties.GetProperty("type").GetString();
            var population = properties.GetProperty("population").GetInt64();
            int? year = properties.TryGetProperty("populationYear", out var date) ? date.GetInt32() : null;
            if (year is < 1 or > 9999) throw new InvalidDataException($"{file}: invalid populationYear for '{id}'.");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || population < 0)
                throw new InvalidDataException($"{file}: settlement needs an ID, name and non-negative population.");
            if (type == null || !types.TryGetValue(type, out var style))
                throw new InvalidDataException($"{file}: settlement '{id}' has unknown type '{type}'.");
            var geometry = feature.GetProperty("geometry");
            var point = geometry.GetProperty("coordinates");
            if (geometry.GetProperty("type").GetString() != "Point" || point.GetArrayLength() != 2)
                throw new InvalidDataException($"{file}: settlement '{id}' needs a Point [longitude, latitude].");
            var lon = point[0].GetDouble();
            var lat = point[1].GetDouble();
            if (lon is not (>= -180 and <= 180) || lat is not (>= -90 and <= 90))
                throw new InvalidDataException($"{file}: settlement '{id}' has invalid coordinates.");
            return new(id, name, type, population, year, lon, lat, style);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"{file}: invalid settlement: {ex.Message}", ex);
        }
    }
}
