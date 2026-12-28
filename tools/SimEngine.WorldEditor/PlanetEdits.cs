using System.Collections.Immutable;

namespace SimEngine.WorldEditor;

public sealed partial record WorldProject
{
    /// <summary>Adds a feature. Without a name it gets the next free one, such as Lake 2.</summary>
    public WorldProject AddFeature(PlanetFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        var planet = EditablePlanet(LayerKind.Weather, "draw");
        if (feature.Name.Length == 0)
        {
            var taken = planet.Of(feature.Kind).Select(f => f.Name).ToHashSet();
            var number = 1;
            while (taken.Contains($"{feature.Type.One} {number}")) number++;
            feature = feature with { Name = $"{feature.Type.One} {number}" };
        }
        return Checked(planet with { Features = planet.Features.Add(feature) });
    }

    /// <summary>Replaces the feature with this name. The volcanoes of a zone follow when it gets another one.</summary>
    public WorldProject ChangeFeature(string name, PlanetFeature changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var planet = EditablePlanet(LayerKind.Weather, "change");
        Known(planet, changed.Kind, name);
        return Checked(planet with
        {
            Features = [.. planet.Features.Select(f => f.Kind == changed.Kind && f.Name == name ? changed :
                changed.Kind == FeatureKind.QuakeZone && f.Kind == FeatureKind.Volcano && f.Group == name ? f with { Group = changed.Name } : f)],
        });
    }

    /// <summary>Removes a feature. The volcanoes of a zone go with it.</summary>
    public WorldProject RemoveFeature(FeatureKind kind, string name)
    {
        var planet = EditablePlanet(LayerKind.Weather, "remove");
        Known(planet, kind, name);
        return Checked(planet with
        {
            Features = planet.Features.RemoveAll(f => f.Kind == kind && f.Name == name || kind == FeatureKind.QuakeZone && f.Kind == FeatureKind.Volcano && f.Group == name),
        });
    }

    public WorldProject SetSinking(double strength, double contrast) =>
        Checked(EditablePlanet(LayerKind.Weather, "change the sinking sea") with { Sinking = new(strength, contrast) });

    /// <summary>Its ridges follow when a range gets another name.</summary>
    public WorldProject ChangeRange(string name, MountainLine changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var planet = EditablePlanet(LayerKind.Weather, "change mountains");
        return Checked(planet with
        {
            Mountains = [.. planet.Mountains.Select(m => m.Name == name ? changed : m)],
            Features = [.. planet.Features.Select(f => f.Kind == FeatureKind.Ridge && f.Group == name ? f with { Group = changed.Name } : f)],
        });
    }

    /// <summary>Its ridges go with it.</summary>
    public WorldProject RemoveRange(string name)
    {
        var planet = EditablePlanet(LayerKind.Weather, "remove mountains");
        return Checked(planet with
        {
            Mountains = planet.Mountains.RemoveAll(m => m.Name == name),
            Features = planet.Features.RemoveAll(f => f.Kind == FeatureKind.Ridge && f.Group == name),
        });
    }

    /// <summary>Where it was, the ground is ordinary soil again.</summary>
    public WorldProject RemoveGround(string name)
    {
        var planet = EditablePlanet(LayerKind.Climate, "remove ground");
        return Checked(planet with
        {
            Grounds = planet.Grounds.RemoveAll(g => g.Name == name),
            Cells = [.. planet.Cells.Select(c => c.Ground == name ? c with { Ground = null } : c).Where(c => c.ElevationM != null || c.Ground != null)],
            Features = planet.Features.RemoveAll(f => f.Kind == FeatureKind.GroundArea && f.Group == name),
        });
    }

    private static void Known(PlanetSpec planet, FeatureKind kind, string name)
    {
        if (!planet.Of(kind).Any(f => f.Name == name)) throw new InvalidDataException($"{FeatureType.Of(kind).Title}: there is no '{name}'.");
    }
}
