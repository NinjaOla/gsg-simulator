using System.Collections.Immutable;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Quadtree;
using NetTopologySuite.Index.Strtree;
using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

// One writer. A layout shares intersections, never scenario inputs.
public sealed class GridCache
{
    private sealed class Layout(EnvironmentProfile source, int columns)
    {
        public EnvironmentProfile Source { get; set; } = source;
        public EnvironmentProfile? Resolved { get; set; }
        public int Radius { get; set; }
        public HashSet<int> Dirty { get; } = [];
        public STRtree<int> Bounds { get; } = Index(source, columns);

        private static STRtree<int> Index(EnvironmentProfile profile, int columns)
        {
            var tree = new STRtree<int>();
            var cells = profile.Cells;
            var half = 180d / columns;
            double Edge(int i) => (cells[i].LatitudeE6 + cells[i + columns].LatitudeE6) / 2e6;
            for (var i = 0; i < cells.Length; i++)
            {
                var top = i < columns ? 90 : Edge(i - columns);
                var bottom = i >= cells.Length - columns ? -90 : Edge(i);
                var x = Math.IEEERemainder(cells[0].LongitudeE6 / 1e6 + i % columns * 2 * half, 360);
                tree.Insert(new(x - half, x + half, bottom, top), i);
                if (x - half <= -180) tree.Insert(new(x + 360 - half, 180, bottom, top), i);
                if (x + half >= 180) tree.Insert(new(-180, x - 360 + half, bottom, top), i);
            }
            tree.Build();
            return tree;
        }
    }

    private readonly List<Layout> _layouts = [];
    private readonly Quadtree<ClimateGrid.Part> _index = new();
    private readonly Dictionary<uint, ClimateGrid.Part[]> _parts = [];
    private ImmutableArray<StateShape> _states = [];
    private Geometry? _land;
    public int RebuiltCells { get; private set; }
    public int ProjectedStates { get; private set; }

    public EnvironmentProfile? Resolve(WorldProject project, Scenario scenario, EditChanges? edit = null,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(scenario);
        RebuiltCells = ProjectedStates = 0;
        var profile = scenario.Environment;
        if (profile == null || profile.Version == 1 && !project.RebuildGrid && !scenario.RebuildGrid) return profile;
        if (profile.Planet is { } planet && planet.RadiusKm != project.RadiusKm)
            profile = profile with { Planet = planet with { RadiusKm = project.RadiusKm } };
        if (profile.GridColumns is not { } columns)
            throw new InvalidDataException("This fixture has authored intersections. Choose a global grid before editing land.");
        if (columns < 3 || profile.Cells.Length % columns != 0)
            throw new InvalidDataException("Invalid grid dimensions.");

        _layouts.RemoveAll(grid => !project.Scenarios.Any(s => s.Environment is { } e && EditChanges.SameLayout(grid.Source, e)));
        var changes = EditChanges.Shapes(_states, project.States, edit);
        if (!ReferenceEquals(_land, project.PhysicalLand))
        {
            changes = changes.Add(new(0, _land, project.PhysicalLand));
            _land = project.PhysicalLand;
        }
        foreach (var change in changes)
        {
            if (_layouts.Count > 0)
                foreach (var bounds in change.Footprints)
                    foreach (var grid in _layouts)
                        grid.Dirty.UnionWith(grid.Bounds.Query(bounds));
            if (_parts.Remove(change.Id, out var old))
                foreach (var part in old) _index.Remove(part.Shape.EnvelopeInternal, part);
            if (change.After == null) continue;
            var parts = ClimateGrid.Project(change.Id, change.After).ToArray();
            _parts.Add(change.Id, parts);
            foreach (var part in parts) _index.Insert(part.Shape.EnvelopeInternal, part);
            ProjectedStates++;
        }
        _states = project.States;
        var layout = _layouts.FirstOrDefault(g => EditChanges.SameLayout(g.Source, profile));
        if (layout == null)
        {
            layout = new(profile, columns);
            _layouts.Add(layout);
        }
        var previous = layout.Radius == project.RadiusKm ? layout.Resolved : null;
        RebuiltCells = previous == null ? profile.Cells.Length : layout.Dirty.Count;
        var result = ClimateGrid.Compute(profile, columns, project.RadiusKm, _index, layout.Source, previous, layout.Dirty, token);
        layout.Source = profile;
        layout.Resolved = result;
        layout.Radius = project.RadiusKm;
        layout.Dirty.Clear();
        return profile.Version == 2 ? PlanetaryGrid.Compile(result, scenario.Overrides) : result;
    }
}
