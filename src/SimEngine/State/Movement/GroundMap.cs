using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.IO;
using SimEngine.Ids;
using SimEngine.State.Loading.GeoJson;

namespace SimEngine.State.Movement;

public readonly record struct GroundPoint(double Longitude, double Latitude)
{
    internal Coordinate Coordinate => new(Longitude, Latitude);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Longitude is >= -180 and <= 180 && Latitude is >= -90 and <= 90;
}

/// <summary>Physical land minus authored exclusions. Only mapped links may bypass this mask.</summary>
public sealed class GroundMap
{
    private readonly IPreparedGeometry _land;
    private readonly IPreparedGeometry _blocked;
    private readonly List<(ProvinceId Province, IPreparedGeometry Shape)> _territories = [];
    public Geometry Barriers => _blocked.Geometry;

    public GroundMap(string landJson, IEnumerable<string> barrierGeometries, Stream? provinces = null)
    {
        var reader = new GeoJsonReader();
        _land = PreparedGeometryFactory.Prepare(Read(landJson));
        var areas = barrierGeometries.Select(Read).ToArray();
        _blocked = PreparedGeometryFactory.Prepare(new GeometryCollection(areas).Union());
        if (provinces != null)
            foreach (var feature in GeoJsonFeatureReader.ReadAll(provinces))
                _territories.Add((new ProvinceId(Convert.ToUInt32(feature.Attributes["province_id"],
                    System.Globalization.CultureInfo.InvariantCulture)), PreparedGeometryFactory.Prepare(feature.Geometry)));

        Geometry Read(string json)
        {
            var geometry = reader.Read<Geometry>(json);
            if (geometry is not (Polygon or MultiPolygon) || geometry.IsEmpty || !geometry.IsValid)
                throw new InvalidDataException("Ground masks require valid, non-empty polygons.");
            return geometry;
        }
    }

    public bool IsBlocked(GroundPoint point) => point.IsValid && _blocked.Intersects(new Point(point.Coordinate));

    public bool CanStand(GroundPoint point) => point.IsValid && _land.Covers(new Point(point.Coordinate)) && !IsBlocked(point);

    public IEnumerable<ProvinceId> ProvincesAt(GroundPoint location)
    {
        var point = new Point(location.Coordinate);
        foreach (var territory in _territories)
            if (territory.Shape.Covers(point)) yield return territory.Province;
    }

    public bool CanWalk(GroundPoint from, GroundPoint to)
    {
        if (!from.IsValid || !to.IsValid) return false;
        if (from == to) return CanStand(from);
        var path = new LineString([from.Coordinate, to.Coordinate]);
        return _land.Covers(path) && !_blocked.Intersects(path);
    }
}
