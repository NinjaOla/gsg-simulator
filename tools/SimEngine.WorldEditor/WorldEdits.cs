using System.Collections.Immutable;
using System.Text.Json.Serialization;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;
using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

[JsonConverter(typeof(JsonStringEnumConverter<LayerKind>))]
public enum LayerKind { Land, States, Ownership, Climate, Weather, Stations, Effect }

public readonly record struct EditLayer(LayerKind Kind, string? Scenario = null, string? Effect = null)
{
    public static IEnumerable<EditLayer> Grid(Scenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        yield return new(LayerKind.Climate, scenario.Id);
        yield return new(LayerKind.Weather, scenario.Id);
        yield return new(LayerKind.Stations, scenario.Id);
        foreach (var rule in scenario.Environment?.Layers ?? [])
            yield return new(LayerKind.Effect, scenario.Id, rule.Id);
        foreach (var (name, _) in scenario.WeatherLayers ?? [])
            yield return new(LayerKind.Effect, scenario.Id, name);
    }

    public override string ToString() => $"{Scenario ?? "World"} / {Effect ?? Kind.ToString()}";
}

public sealed record LayerSetting(EditLayer Layer, bool Visible = true, bool Locked = false, int Opacity = 100);

public sealed record ShapeChange(uint Id, Geometry? Before, Geometry? After)
{
    private readonly Lazy<ImmutableArray<Envelope>> _bounds = new(() => [.. Bounds(Before, After)]);
    public ImmutableArray<Envelope> Footprints => _bounds.Value;

    // Only changed segments contribute bounds. In particular, a remote island of a
    // multi-part province must not invalidate the rectangle between its islands.
    private static IEnumerable<Envelope> Bounds(Geometry? before, Geometry? after)
    {
        var old = Segments(before);
        var next = Segments(after);
        old.SymmetricExceptWith(next);
        // Include the interiors of removed/added loops, not just their edges.
        // Keep the two sides of the seam separate.
        var west = new Envelope();
        var east = new Envelope();
        foreach (var (a, b) in old)
        {
            var bounds = a.X + b.X < 0 ? west : east;
            bounds.ExpandToInclude(a);
            bounds.ExpandToInclude(b);
        }
        if (!west.IsNull && !east.IsNull && east.MaxX - west.MinX < 180)
            west.ExpandToInclude(east);
        else if (!east.IsNull) yield return east;
        if (!west.IsNull) yield return west;

        static HashSet<(Coordinate, Coordinate)> Segments(Geometry? shape)
        {
            HashSet<(Coordinate, Coordinate)> edges = [];
            if (shape == null) return edges;
            for (var i = 0; i < shape.NumGeometries; i++)
            {
                var part = (Polygon)shape.GetGeometryN(i);
                Add(part.ExteriorRing);
                foreach (var hole in part.InteriorRings) Add(hole);
            }
            return edges;

            void Add(LineString ring)
            {
                var points = ring.Coordinates;
                for (var j = 1; j < points.Length; j++)
                {
                    var a = points[j - 1];
                    var b = points[j];
                    edges.Add(a.CompareTo(b) < 0 ? (a, b) : (b, a));
                }
            }
        }
    }
}

public sealed record EditChanges(ImmutableArray<EditLayer> Authored, ImmutableArray<string> Scenarios,
    ImmutableArray<uint> States, ImmutableArray<uint> Cells, ImmutableArray<ShapeChange> Geometry,
    ImmutableArray<string> ReplacedGrids, bool RadiusChanged)
{
    private ImmutableArray<StateShape> From { get; init; }
    private ImmutableArray<StateShape> To { get; init; }

    public EditChanges Reverse() => this with
    {
        From = To, To = From,
        Geometry = [.. Geometry.Select(g => new ShapeChange(g.Id, g.After, g.Before))],
    };

    public static ImmutableArray<ShapeChange> Shapes(ImmutableArray<StateShape> before, ImmutableArray<StateShape> after,
        EditChanges? edit = null)
    {
        if (before == after) return [];
        // A worker may have skipped intermediate revisions. Only reuse a delta
        // when its endpoints match the actual cached and requested snapshots.
        if (edit != null && edit.From == before && edit.To == after) return edit.Geometry;
        var previous = before.ToDictionary(s => s.Id);
        var changes = ImmutableArray.CreateBuilder<ShapeChange>();
        foreach (var state in after)
        {
            previous.Remove(state.Id, out var old);
            if (!ReferenceEquals(old?.Shape, state.Shape))
                changes.Add(new(state.Id, old?.Shape, state.Shape));
        }
        foreach (var state in previous.Values)
            if (state.Shape != null) changes.Add(new(state.Id, state.Shape, null));
        return changes.ToImmutable();
    }

    internal static bool SameLand(ImmutableArray<ShapeChange> changes)
    {
        if (changes.IsEmpty) return true;
        var before = changes.Select(g => g.Before).OfType<Geometry>().ToList();
        var after = changes.Select(g => g.After).OfType<Geometry>().ToList();
        if (before.Count == 0 || after.Count == 0) return false;
        if (Math.Abs(before.Sum(g => g.Area) - after.Sum(g => g.Area)) > 1e-11) return false;
        return UnaryUnionOp.Union(before).SymmetricDifference(UnaryUnionOp.Union(after)).Area <= 1e-12;
    }

    internal static EditChanges Between(WorldProject before, WorldProject after)
    {
        HashSet<EditLayer> layers = [];
        HashSet<uint> states = [], cells = [];
        List<string> scenarios = [], grids = [];
        var geometry = Shapes(before.States, after.States);
        if (before.States != after.States)
        {
            var old = before.States.ToDictionary(s => s.Id);
            foreach (var state in after.States)
                if (!old.Remove(state.Id, out var prior) || !ReferenceEquals(prior, state)) states.Add(state.Id);
            states.UnionWith(old.Keys);
            layers.Add(new(LayerKind.States));
            if (!before.Planetary && !SameLand(geometry)) layers.Add(new(LayerKind.Land));
        }
        var landChanged = !ReferenceEquals(before.PhysicalLand, after.PhysicalLand);
        if (landChanged) layers.Add(new(LayerKind.Land));
        var radius = before.RadiusKm != after.RadiusKm;
        var planetChanged = before.Planet != after.Planet;
        foreach (var id in before.Scenarios.Concat(after.Scenarios).Select(s => s.Id).Distinct())
        {
            var a = before.Scenarios.FirstOrDefault(s => s.Id == id);
            var b = after.Scenarios.FirstOrDefault(s => s.Id == id);
            if (!planetChanged && (landChanged || !geometry.IsEmpty || radius || a != b)) scenarios.Add(id);
            if (planetChanged)
            {
                Overview(before.Planet, after.Planet, id);
                scenarios.Add(id);
            }
            if (a?.Countries != b?.Countries && (a == null || b == null || !a.Countries.SequenceEqual(b.Countries)))
            {
                layers.Add(new(LayerKind.Ownership, id));
                var owners = (a?.Countries ?? []).ToDictionary(n => n.Tag);
                foreach (var country in b?.Countries ?? [])
                {
                    owners.Remove(country.Tag, out var old);
                    if (old == country) continue;
                    states.UnionWith(country.Owns.Except(old?.Owns ?? []));
                    states.UnionWith((old?.Owns ?? []).Except(country.Owns));
                    if (old?.Capital != country.Capital)
                    {
                        if (old is { Capital: > 0 }) states.Add(old.Capital);
                        if (country.Capital > 0) states.Add(country.Capital);
                    }
                }
                foreach (var old in owners.Values) states.UnionWith(old.Owns);
            }
            var x = a?.Environment;
            var y = b?.Environment;
            if (a?.WeatherLayers != b?.WeatherLayers)
                foreach (var name in (a?.WeatherLayers ?? []).Concat(b?.WeatherLayers ?? []).Select(l => l.Key).Distinct())
                    if (a?.WeatherLayers?.GetValueOrDefault(name) != b?.WeatherLayers?.GetValueOrDefault(name)) layers.Add(new(LayerKind.Effect, id, name));
            if (ReferenceEquals(x, y) && a?.GridRevision == b?.GridRevision) continue;
            if (x == null || y == null || a?.GridRevision != b?.GridRevision || !SameLayout(x, y))
            {
                grids.Add(id);
                if (a != null) layers.UnionWith(EditLayer.Grid(a));
                if (b != null) layers.UnionWith(EditLayer.Grid(b));
                continue;
            }
            if (x.Normals != y.Normals)
            {
                layers.Add(new(LayerKind.Climate, id));
                var presets = y.Normals.Except(x.Normals).Select(n => n.Id).ToHashSet();
                cells.UnionWith(y.Cells.Where(c => c.Normal != null && presets.Contains(c.Normal)).Select(c => c.CellId));
            }
            if (x.ClimateZones != y.ClimateZones) layers.Add(new(LayerKind.Climate, id));
            if (x.Stations != y.Stations)
            {
                layers.Add(new(LayerKind.Stations, id));
                cells.UnionWith(x.Stations.Except(y.Stations));
                cells.UnionWith(y.Stations.Except(x.Stations));
            }
            foreach (var rule in x.Layers.Concat(y.Layers).DistinctBy(l => l.Id))
            {
                var old = x.Layers.FirstOrDefault(l => l.Id == rule.Id);
                var next = y.Layers.FirstOrDefault(l => l.Id == rule.Id);
                if (old == next && x.Bindings.Where(l => l.LayerId == rule.Id)
                    .SequenceEqual(y.Bindings.Where(l => l.LayerId == rule.Id))) continue;
                layers.Add(new(LayerKind.Effect, id, rule.Id));
                foreach (var item in new[] { old, next })
                {
                    if (item?.CellIds is { } mask) cells.UnionWith(mask);
                    if (item is DecayingField field) cells.UnionWith(field.Initial.Select(d => d.CellId));
                }
            }
            if (x.Cells == y.Cells) continue;
            for (var i = 0; i < x.Cells.Length; i++)
            {
                var c = x.Cells[i];
                var d = y.Cells[i];
                if (c == d) continue;
                cells.Add(c.CellId);
                if (c.Region != d.Region || c.Normal != d.Normal || c.Surface != d.Surface)
                    layers.Add(new(LayerKind.Climate, id));
                if (c.Region != d.Region)
                    foreach (var rule in x.Layers)
                        if (rule.BodyId == c.BodyId && (rule.Region == c.Region || rule.Region == d.Region) &&
                            (rule.CellIds == null || rule.CellIds.Value.Contains(c.CellId)))
                            layers.Add(new(LayerKind.Effect, id, rule.Id));
                if (c.StationName != d.StationName) layers.Add(new(LayerKind.Stations, id));
                if (c.Upwind != d.Upwind || c.Monsoon != d.Monsoon || c.RidgeBlockPercent != d.RidgeBlockPercent ||
                    c.NewWetDayMm10 != d.NewWetDayMm10 || c.Neighbors != d.Neighbors)
                    layers.Add(new(LayerKind.Weather, id));
            }
        }
        return new([.. layers], [.. scenarios], [.. states], [.. cells], geometry, [.. grids], radius)
            { From = before.States, To = after.States };

        void Overview(PlanetSpec? x, PlanetSpec? y, string scenario)
        {
            if (x?.Mountains != y?.Mountains || x?.Features != y?.Features || x?.Sinking != y?.Sinking) layers.Add(new(LayerKind.Weather, scenario));
            if (x == null || y == null || (x with { Mountains = y.Mountains, Features = y.Features, Sinking = y.Sinking }) != y) layers.Add(new(LayerKind.Climate, scenario));
            cells.UnionWith((x?.Cells ?? []).Except(y?.Cells ?? []).Concat((y?.Cells ?? []).Except(x?.Cells ?? [])).Select(c => c.CellId));
        }
    }

    public static bool SameLayout(EnvironmentProfile a, EnvironmentProfile b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.GridColumns != b.GridColumns || a.Cells.Length != b.Cells.Length) return false;
        if (a.Cells == b.Cells) return true;
        for (var i = 0; i < a.Cells.Length; i++)
        {
            var x = a.Cells[i];
            var y = b.Cells[i];
            if (x.CellId != y.CellId || x.LatitudeE6 != y.LatitudeE6 || x.LongitudeE6 != y.LongitudeE6 ||
                x.BodyId != y.BodyId) return false;
        }
        return true;
    }
}

public sealed class WorldEdits(WorldProject project)
{
    private sealed record Entry(WorldProject Before, WorldProject After, EditChanges Changes);
    private readonly Stack<Entry> _undo = [], _redo = [];
    public WorldProject Current { get; private set; } = project;
    public EditChanges? LastChange { get; private set; }
    public long Revision { get; private set; }

    public void SetDisplay(LayerSetting setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentOutOfRangeException.ThrowIfNegative(setting.Opacity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(setting.Opacity, 100);
        Current = Current with { Layers = Current.Layers.RemoveAll(s => s.Layer == setting.Layer).Add(setting) };
    }

    public static void Require(WorldProject project, EditLayer layer, string reason)
    {
        ArgumentNullException.ThrowIfNull(project);
        var setting = project.Display(layer);
        if (setting.Locked || !setting.Visible)
            throw new InvalidDataException($"{layer} is {(setting.Locked ? "locked" : "hidden")}: cannot {reason}. Use Layers to {(setting.Locked ? "unlock" : "show")} it.");
    }

    public static void CheckGeography(WorldProject project, bool coast)
    {
        Require(project, new(LayerKind.States), "edit shapes");
        if (coast) Require(project, new(LayerKind.Land), "edit coast or lake");
        foreach (var s in project.Scenarios)
            if (s.Environment is { GridColumns: null })
                throw new InvalidDataException($"{s.Id}: replace the authored fixture grid before editing geography.");
    }

    public void Apply(WorldProject proposed)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        if (Current == proposed) return;
        if (proposed.Scenarios.DistinctBy(s => s.Id, StringComparer.OrdinalIgnoreCase).Count() != proposed.Scenarios.Length)
            throw new InvalidDataException("Choose a unique scenario ID.");
        proposed.Planet?.Validate(proposed.Id, proposed.Scenarios[0].Environment!, proposed.RadiusKm);
        var changes = EditChanges.Between(Current, proposed);
        if (changes.RadiusChanged || !changes.Geometry.IsEmpty)
            proposed = proposed with { RebuildGrid = true };
        var entry = new Entry(Current, proposed, changes);
        Accept(proposed, changes, "apply edit");
        _undo.Push(entry);
        _redo.Clear();
    }

    public bool Undo() => Restore(_undo, _redo, true);
    public bool Redo() => Restore(_redo, _undo, false);

    private bool Restore(Stack<Entry> from, Stack<Entry> to, bool undo)
    {
        if (!from.TryPeek(out var entry)) return false;
        Accept(undo ? entry.Before : entry.After, undo ? entry.Changes.Reverse() : entry.Changes, undo ? "undo" : "redo");
        to.Push(from.Pop());
        return true;
    }

    private void Accept(WorldProject value, EditChanges changes, string reason)
    {
        foreach (var layer in changes.Authored) Require(Current, layer, reason);
        if (!changes.Geometry.IsEmpty) CheckGeography(Current, false);
        foreach (var change in changes.Geometry)
            if (change.After == null)
                foreach (var scenario in Current.Scenarios)
                    if (scenario.Countries.Any(n => n.Capital == change.Id || n.Owns.Contains(change.Id)))
                        Require(Current, new(LayerKind.Ownership, scenario.Id), $"erase state {change.Id}");
        if (changes.RadiusChanged && value.Scenarios.FirstOrDefault(s => s.Environment is { GridColumns: null }) is { } fixture)
            throw new InvalidDataException($"{fixture.Id}: replace the authored fixture grid before resizing.");
        // Keep live display settings for surviving scenarios; restore a deleted scenario's own settings on undo.
        var layers = Current.Layers;
        if (value.Scenarios.Length != Current.Scenarios.Length)
        {
            layers = layers.RemoveAll(l => l.Layer.Scenario is { } id && !value.Scenarios.Any(s => s.Id == id));
            layers = layers.AddRange(value.Layers.Where(l => l.Layer.Scenario is { } id && !Current.Scenarios.Any(s => s.Id == id)));
        }
        Current = value with { Layers = layers };
        LastChange = changes;
        Revision++;
    }
}
