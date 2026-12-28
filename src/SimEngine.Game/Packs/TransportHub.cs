namespace SimEngine.Game.Packs;

public sealed record TransportHub(string Id, string Name, bool Airport, string Role, double Longitude, double Latitude)
{
    internal static TransportHub Read(GeoJsonFeature source, bool airport)
    {
        var (file, feature) = source;
        try
        {
            var id = feature.GetProperty("id").GetString();
            var props = feature.GetProperty("properties");
            var role = props.GetProperty("role").GetString();
            var name = props.GetProperty("name").GetString();
            var geometry = feature.GetProperty("geometry");
            var point = geometry.GetProperty("coordinates");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || role == null ||
                (airport ? role is not ("international" or "military" or "dual") : role is not ("industrial" or "military")) ||
                geometry.GetProperty("type").GetString() != "Point" || point.GetArrayLength() != 2 ||
                point[0].GetDouble() is not (>= -180 and <= 180) || point[1].GetDouble() is not (>= -90 and <= 90))
                throw new InvalidDataException($"{file}: invalid transport hub '{id}' (role '{role}').");
            return new(id, name, airport, role, point[0].GetDouble(), point[1].GetDouble());
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"{file}: invalid transport hub: {ex.Message}", ex);
        }
    }
}
