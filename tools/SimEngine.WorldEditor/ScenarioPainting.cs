using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

public enum WindInput { FromWest, FromEast, Monsoon, RainShadow, EastEdge, NorthEdge }

public sealed partial record WorldProject
{
    public WorldProject AddMaterial(SurfaceMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (!Planetary) throw new InvalidDataException("Surface materials require a planetary world.");
        var scenarios = Scenarios.ToBuilder();
        for (var i = 0; i < scenarios.Count; i++)
        {
            var profile = EditableProfile(i, LayerKind.Climate);
            scenarios[i] = scenarios[i] with { Environment = profile.AddLandMaterials([material]) };
        }
        return this with { Scenarios = scenarios.MoveToImmutable() };
    }

    public WorldProject PaintSurface(int scenario, IEnumerable<int> indices, string? materialId, int? elevationM)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var profile = EditableProfile(scenario, LayerKind.Climate);
        if (profile.Version != 2 || elevationM is < 0 or > 9000 ||
            materialId != null && !profile.Materials.Any(m => !m.Ocean && m.Id == materialId))
            throw new InvalidDataException("Choose a planetary land material and elevation in 0..9000 m.");
        var current = Scenarios[scenario];
        var edits = current.Overrides.ToDictionary(o => o.CellId);
        foreach (var i in indices)
        {
            var id = profile.Cells[i].CellId;
            if (materialId == null && elevationM == null) edits.Remove(id);
            else
            {
                var prior = edits.GetValueOrDefault(id);
                edits[id] = new(id, materialId ?? prior?.MaterialId, elevationM ?? prior?.ElevationM);
            }
        }
        return SetScenario(scenario, current with { Overrides = [.. edits.Values.OrderBy(o => o.CellId)] });
    }

    public WorldProject DrawRange(int scenario, IReadOnlyList<Coordinate> path, int crestM, int blockPercent)
    {
        var profile = EditableProfile(scenario, LayerKind.Weather);
        if (profile.Version != 2 || crestM is < 0 or > 9000 || blockPercent is < 0 or > 100)
            throw new InvalidDataException("Use a planetary grid, 0..9000 m crest and 0..100% blocking.");
        var links = PlanetaryGrid.CrossedLinks(profile, path);
        if (links.Count == 0) throw new InvalidDataException("The line did not cross any neighbour links.");
        var edges = profile.Crossings.ToDictionary(e => PlanetaryGrid.Pair(e.A, e.B));
        foreach (var (a, b) in links)
        {
            if (crestM == 0 && blockPercent == 0) edges.Remove((a, b));
            else edges[(a, b)] = new(a, b, blockPercent, 0) { CrestM = crestM };
        }
        return SetScenario(scenario, Scenarios[scenario] with
        {
            Environment = profile with { Crossings = [.. edges.OrderBy(e => e.Key).Select(e => e.Value)] },
        });
    }

    public WorldProject ToggleStation(int scenario, uint id)
    {
        var profile = EditableProfile(scenario, LayerKind.Stations);
        if (!profile.Cells.Any(c => c.CellId == id)) throw new InvalidDataException($"Unknown station cell {id}.");
        var stations = profile.Stations.Contains(id) ? profile.Stations.Remove(id) : profile.Stations.Add(id);
        return SetScenario(scenario, Scenarios[scenario] with { Environment = profile with { Stations = stations } });
    }

    public WorldProject UsePredefinedWeather(int scenario)
    {
        var current = Scenarios[scenario];
        if (current.Environment is not { Version: 1, Normals.IsDefaultOrEmpty: false } profile)
            throw new InvalidDataException("Predefined weather requires a v1 climate with monthly normals.");
        WorldEdits.Require(this, new(LayerKind.Climate, current.Id), "switch to predefined weather");
        return SetScenario(scenario, current with { Environment = profile with { Simulation = new() } });
    }

    public WorldProject PaintClimate(int scenario, IEnumerable<int> indices, int normal)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var profile = EditableProfile(scenario, LayerKind.Climate);
        if (profile.Version == 2) throw new InvalidDataException("Use the planetary surface brush.");
        var preset = profile.Normals[normal].Id;
        var region = profile.Cells.FirstOrDefault(sample => sample.Normal == preset)?.Region ?? preset;
        var cells = profile.Cells.ToBuilder();
        foreach (var i in indices)
            cells[i] = cells[i] with
            {
                Normal = preset, Region = region,
                Surface = profile.ClimateZones?.GetValueOrDefault(region)?.Surface ?? ThermalSurface.Grassland,
            };
        return SetScenario(scenario, Scenarios[scenario] with
        {
            Environment = profile with { Cells = cells.MoveToImmutable() }, RebuildGrid = true,
        });
    }

    public WorldProject PaintWeather(int scenario, IEnumerable<int> indices, WindInput wind,
        int blockPercent = 50, int liftMetres = 1500)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var profile = EditableProfile(scenario, LayerKind.Weather);
        if (profile.Version == 2) throw new InvalidDataException("Use the planetary range tool.");
        var columns = profile.GridColumns!.Value;
        if (wind is WindInput.EastEdge or WindInput.NorthEdge)
        {
            if (blockPercent is < 0 or > 100 || liftMetres is < 0 or > 9000)
                throw new InvalidDataException("Use 0-100% blocking and 0-9000 metres of lift.");
            static (uint, uint) Key(uint a, uint b) => (Math.Min(a, b), Math.Max(a, b));
            var edges = profile.Crossings.ToDictionary(e => Key(e.A, e.B));
            foreach (var i in indices)
            {
                var j = wind == WindInput.NorthEdge ? i - columns : i - i % columns + (i + 1) % columns;
                if (j < 0) throw new InvalidDataException("No northern neighbour at the pole.");
                var a = profile.Cells[i].CellId;
                var b = profile.Cells[j].CellId;
                if (blockPercent == 0 && liftMetres == 0) edges.Remove(Key(a, b));
                else edges[Key(a, b)] = new(a, b, blockPercent, liftMetres);
            }
            return SetScenario(scenario, Scenarios[scenario] with
            {
                Environment = profile with { Crossings = [.. edges.Values.OrderBy(e => e.A).ThenBy(e => e.B)] },
            });
        }
        var cells = profile.Cells.ToBuilder();
        foreach (var i in indices)
        {
            var upwind = i - i % columns + (i % columns + columns + (wind == WindInput.FromEast ? 1 : -1)) % columns;
            cells[i] = cells[i] with { Monsoon = wind == WindInput.Monsoon,
                RidgeBlockPercent = wind == WindInput.RainShadow ? 85 : 0, Upwind = cells[upwind].CellId };
        }
        return SetScenario(scenario, Scenarios[scenario] with { Environment = profile with { Cells = cells.MoveToImmutable() } });
    }

    public WorldProject PaintEffect(int scenario, IEnumerable<int> indices, int layer, bool mask, bool erase)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var profile = EditableProfile(scenario, LayerKind.Effect, layer);
        var rule = profile.Layers[layer];
        if (mask || rule is not DecayingField field)
        {
            var ids = rule.CellIds?.ToHashSet() ?? [];
            foreach (var i in indices)
            {
                var cell = profile.Cells[i];
                if (rule.Region != null && cell.Region != rule.Region)
                    throw new InvalidDataException($"Paint inside {rule.Region} or clear the layer's region.");
                if (erase) ids.Remove(cell.CellId);
                else ids.Add(cell.CellId);
            }
            if (ids.Count == 0) throw new InvalidDataException("Use Clear mask to return to the full scope.");
            rule = rule with { CellIds = [.. ids.Order()] };
            if (rule is TimedForce timed) rule = timed with { StrengthsE6 = null };
        }
        else
        {
            var deposits = field.Initial.ToDictionary(d => d.CellId);
            foreach (var i in indices)
            {
                var id = profile.Cells[i].CellId;
                if (!erase && field.CellIds is { } scope && !scope.Contains(id))
                    throw new InvalidDataException("Paint deposits within the layer mask.");
                if (erase) deposits.Remove(id);
                else deposits[id] = new(id, field.CapacityUnitsPerCell);
            }
            rule = field with { Initial = [.. deposits.Values.OrderBy(d => d.CellId)] };
        }
        return SetScenario(scenario, Scenarios[scenario] with { Environment = profile with { Layers = profile.Layers.SetItem(layer, rule) } });
    }

    private EnvironmentProfile EditableProfile(int scenario, LayerKind kind, int layer = 0)
    {
        var current = Scenarios[scenario];
        if (current.Environment is not { GridColumns: not null } profile)
            throw new InvalidDataException("Create a global grid first.");
        var effect = kind == LayerKind.Effect
            ? profile.Layers.ElementAtOrDefault(layer)?.Id ?? throw new InvalidDataException("Add a layer first.") : null;
        WorldEdits.Require(this, new(kind, current.Id, effect), "paint");
        return profile;
    }
}
