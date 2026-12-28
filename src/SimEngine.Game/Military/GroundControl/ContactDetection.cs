using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using SimEngine.Ids;
using SimEngine.State.Movement;

namespace SimEngine.Game.Units;

internal static class ContactDetection
{
    private const double ContactKm = 20;

    internal static void FindFronts(GroundControl control, (EntityId Id, GroundUnit Component)[] units)
    {
        if (units.Length < 2) return;
        var index = new STRtree<int>();
        for (var i = 0; i < units.Length; i++)
        {
            var p = units[i].Component.Position;
            index.Insert(new Envelope(p.Longitude, p.Longitude, p.Latitude, p.Latitude), i);
        }

        var latitudeRange = ContactKm / control.KmPerDegree;
        for (var i = 1; i < units.Length; i++)
        {
            var (id, unit) = units[i];
            var p = unit.Position;
            // Bound longitude conservatively at the poleward edge, then check exact reach.
            var latitude = Math.Min(90, Math.Abs(p.Latitude) + latitudeRange);
            var longitudeRange = latitudeRange / Math.Cos(latitude * Math.PI / 180);
            var bounds = new Envelope(p.Longitude - longitudeRange, p.Longitude + longitudeRange,
                p.Latitude - latitudeRange, p.Latitude + latitudeRange);
            var start = control.Fronts.Count;
            foreach (var j in index.Query(bounds))
                if (j < i && HostilityRules.AreEnemies(units[j].Component.Owner, unit.Owner) &&
                    control.InReach(p, units[j].Component.Position, ContactKm))
                    control.Fronts.Add((units[j].Id, id));

            // First-contact targeting must not depend on spatial index traversal order.
            if (control.Fronts.Count - start > 1)
                control.Fronts.Sort(start, control.Fronts.Count - start, Comparer<(EntityId, EntityId)>.Default);
        }
    }
}
