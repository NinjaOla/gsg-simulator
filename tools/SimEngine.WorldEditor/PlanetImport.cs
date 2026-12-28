using System.Collections.Immutable;
using System.Globalization;
using SimEngine.Game.Weather;
using WeatherSim.Geography;
using WeatherSim.Layers;

namespace SimEngine.WorldEditor;

/// <summary>Turns the files of an installed planet into things that can be edited.</summary>
internal static class PlanetImport
{
    /// <param name="project">The copy, with its states and land but not yet a planet.</param>
    public static PlanetSpec Read(WorldProject project, SimulatedWeatherFiles files, int yearDays, bool onlySimulated)
    {
        var planet = files.Planet;
        var settings = files.Settings;
        var features = ImmutableArray.CreateBuilder<PlanetFeature>();
        var names = new HashSet<(FeatureKind, string)>();
        void Add(FeatureKind kind, string name, IEnumerable<MapPoint> points, string? group = null, IEnumerable<double>? along = null, params (string Name, double Value)[] values)
        {
            // Names in tables may repeat, and the editor needs them to tell things apart.
            var unique = name = name.Replace(',', ' ');
            for (var i = 2; !names.Add((kind, unique)); i++) unique = $"{name} {i}";
            features.Add(new(kind, unique, [.. points])
            {
                Group = group, Along = along == null ? default : [.. along],
                Values = values.ToImmutableSortedDictionary(v => v.Name, v => v.Value),
            });
        }

        foreach (var g in planet.GroundTypes)
            for (var i = 0; i < g.Areas.Length; i++) Add(FeatureKind.GroundArea, $"{g.Name} {i + 1}", Points(g.Areas[i]), g.Name);
        foreach (var m in planet.Ranges.Where(m => m.Ridge.Length > 0))
            Add(FeatureKind.Ridge, m.Name, m.Ridge.Select(p => Point(p.Lat, p.Lon)), m.Name, m.Ridge.Select(p => Exact(p.Height)));
        foreach (var l in planet.Lakes) Add(FeatureKind.Lake, l.Name, Points(l.Shore), values: [("surface", Exact(l.Surface)), ("depth", Exact(l.Depth))]);
        foreach (var i in planet.IceSheets) Add(FeatureKind.IceSheet, i.Name, Points(i.Shore), values: ("minElevation", Exact(i.MinElevation)));
        foreach (var s in planet.HurricaneSeas) Add(FeatureKind.HurricaneSea, s.Name, Box(s.South, s.North, s.West, s.East));
        for (var i = 0; i < planet.CurrentFronts.Count; i++) Add(FeatureKind.CurrentFront, $"Front {i + 1}", Points(planet.CurrentFronts[i]));
        if (planet.LandBridges.Count > 0) Add(FeatureKind.LandBridge, "Bridges", Points(planet.LandBridges));
        for (var i = 0; i < planet.SeaWalls.Count; i++)
            Add(FeatureKind.SeaWall, $"Wall {i + 1}", [Point(planet.SeaWalls[i].Latitude, planet.SeaWalls[i].West), Point(planet.SeaWalls[i].Latitude, planet.SeaWalls[i].East)]);
        if (planet.Sinking is { } sea)
            foreach (var (part, boxes) in new (string, SeaBox[])[] { ("sinks", sea.Sinks), ("returns", sea.Returns), ("warmSea", sea.WarmSea), ("salty", sea.Salty) })
                for (var i = 0; i < boxes.Length; i++) Add(FeatureKind.SinkingSea, $"{part} {i + 1}", Box(boxes[i].South, boxes[i].North, boxes[i].West, boxes[i].East), part);
        foreach (var z in planet.Zones)
            Add(FeatureKind.QuakeZone, z.Name, Box(z.South, z.North, z.West, z.East), values:
            [
                ("quakePercent", z.QuakePercent), ("largestQuake", Exact(z.LargestQuake)), ("eruptionPercent", z.EruptionPercent),
                ("largestEruption", z.LargestEruption), ("ringOfFire", z.RingOfFire ? 1 : 0),
            ]);
        // The table has a row for each piece of an edge. A line is easier to edit.
        for (int i = 0, end; i < planet.Edges.Count; i = end)
        {
            for (end = i + 1; end < planet.Edges.Count && planet.Edges[end] is var next && planet.Edges[end - 1] is var last &&
                (next.Lat1, next.Lon1, next.Kind) == (last.Lat2, last.Lon2, last.Kind); end++) { }
            var pieces = planet.Edges.Skip(i).Take(end - i).ToArray();
            Add(FeatureKind.Plate, $"{planet.Edges[i].Zone?.Name ?? "Edge"} {pieces[0].Kind}", pieces.Select(e => Point(e.Lat1, e.Lon1)).Append(Point(pieces[^1].Lat2, pieces[^1].Lon2)),
                pieces[0].Kind, pieces.Select(e => Exact(e.Speed)).Append(Exact(pieces[^1].Speed)));
        }
        foreach (var v in planet.Volcanoes) Add(FeatureKind.Volcano, v.Name, [Point(v.Lat, v.Lon)], v.Zone.Name.Replace(',', ' '), values: ("weight", Exact(v.Weight)));

        // Without a sea of its own the editor would add two belts.
        if (planet.HurricaneSeas.Count == 0) settings = settings with { Hurricanes = false };
        return new()
        {
            YearDays = yearDays, Weather = settings, Grounds = [.. planet.GroundTypes.Select(g => new Ground(g.Name, Exact(g.Reflects), Exact(g.SoilWater), Exact(g.HeatStorage), g.Plants))],
            Mountains = [.. planet.Ranges.Select(m => new MountainLine(m.Name, 0, Exact(m.HalfWidthKm) * project.RadiusKm / 6371, [.. Points(m.Spine)]) { FootM = Exact(m.MinElevation) })],
            Features = features.ToImmutable(), Sinking = planet.Sinking is { } s2 ? new(Exact(s2.Strength), Exact(s2.Contrast)) : null,
            HeightMap = HeightMap.Create(files.Terrain(), PlanetFiles.Land(project.States, onlySimulated ? project.PhysicalLand : null)),
        };
    }

    /// <summary>The number that was in the file: 47.6 and not 47.599998.</summary>
    private static double Exact(float value) => double.Parse(value.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    private static MapPoint Point(float lat, float lon) => new(Exact(lon), Exact(lat));
    private static IEnumerable<MapPoint> Points(IEnumerable<(float Lat, float Lon)> points) => points.Select(p => Point(p.Lat, p.Lon));
    private static MapPoint[] Box(float south, float north, float west, float east) => [Point(south, west), Point(north, east)];
}
