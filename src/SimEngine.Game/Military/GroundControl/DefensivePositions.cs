using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using SimEngine.Game.Packs;
using SimEngine.State.Movement;

namespace SimEngine.Game.Units;

internal sealed class DefensivePositions(IReadOnlyList<Settlement> places, IReadOnlyList<TransportHub> hubs)
{
    private readonly (string Name, GroundPoint Point, Geometry? Shape)[] _places = places.Select(p =>
        (p.Name, new GroundPoint(p.Longitude, p.Latitude), p.Footprint is { } f ? new GeoJsonReader().Read<Geometry>(f.GetRawText()) : null)).ToArray();

    internal string? At(GroundControl control, GroundPoint position)
    {
        foreach (var hub in hubs)
            if (control.InReach(position, new(hub.Longitude, hub.Latitude), 2))
                return $"{hub.Name} {(hub.Airport ? "airport" : "port")}";
        Point? point = null;
        foreach (var place in _places)
            if (place.Shape?.Covers(point ??= new Point(position.Longitude, position.Latitude)) ??
                control.InReach(position, place.Point, 3))
                return place.Name;
        return null;
    }
}
