using SimEngine.Game.Weather;

namespace SimEngine.WorldEditor;

public enum WindInput { FromWest, FromEast, Monsoon, RainShadow }

public sealed partial record WorldProject
{
    public WorldProject ToggleStation(int scenario, uint id)
    {
        var profile = EditableProfile(scenario, LayerKind.Stations);
        if (!profile.Cells.Any(c => c.CellId == id)) throw new InvalidDataException($"Unknown station cell {id}.");
        var stations = profile.Stations.Contains(id) ? profile.Stations.Remove(id) : profile.Stations.Add(id);
        return SetScenario(scenario, Scenarios[scenario] with { Environment = profile with { Stations = stations } });
    }

    public WorldProject PaintClimate(int scenario, IEnumerable<int> indices, int normal)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var profile = EditableProfile(scenario, LayerKind.Climate);
        var preset = profile.Normals[normal].Id;
        var region = profile.Cells.FirstOrDefault(sample => sample.Normal == preset)?.Region ?? preset;
        var cells = profile.Cells.ToBuilder();
        foreach (var i in indices)
            cells[i] = cells[i] with
            {
                Normal = preset, Region = region,
                Surface = region switch { "Desert" => ThermalSurface.Desert, "Tropical rainforest" => ThermalSurface.Forest,
                    _ => ThermalSurface.Grassland },
            };
        return SetScenario(scenario, Scenarios[scenario] with
        {
            Environment = profile with { Cells = cells.MoveToImmutable() }, RebuildGrid = true,
        });
    }

    public WorldProject PaintWeather(int scenario, IEnumerable<int> indices, WindInput wind)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var profile = EditableProfile(scenario, LayerKind.Weather);
        var columns = profile.GridColumns!.Value;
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
