using System.Text.Json;
using SimEngine.Game.Narrative;
using SimEngine.Game.Packs;
using SimEngine.Game.Weather;

namespace SimEngine.Game.Worlds;

/// <summary>Counts what differs between two stacks of packs, for the menus. It does not list the values.</summary>
internal static class PackChanges
{
    public static IReadOnlyList<string> Between(WorldAssetInfo before, WorldAssetInfo after)
    {
        var lines = new List<string>();
        var (old, now) = (before.Content, after.Content);

        Records("event", "events", Events(before), Events(after), gone: "disabled");
        Records("country", "countries", Json(old.Countries, c => JsonSerializer.Serialize(c, LayerJson.Default.CountrySpec)),
            Json(now.Countries, c => JsonSerializer.Serialize(c, LayerJson.Default.CountrySpec)));
        Count(now.Provinces.Except(old.Provinces).Count(), "province", "provinces", "added");
        Count(old.Provinces.Except(now.Provinces).Count(), "province", "provinces", "removed");
        var moved = old.Provinces.Intersect(now.Provinces).Count(p => old.Owners.GetValueOrDefault(p) != now.Owners.GetValueOrDefault(p));
        Count(moved, "province", "provinces", "with another owner");
        var rules = new[]
        {
            old.Rules.StartDate != now.Rules.StartDate, old.Rules.AnnualGrowthRateE6 != now.Rules.AnnualGrowthRateE6,
            old.Rules.MonthlyProductionE2 != now.Rules.MonthlyProductionE2, old.Rules.InitialTreasuryE2 != now.Rules.InitialTreasuryE2,
        };
        Count(rules.Count(changed => changed), "rule", "rules", "changed");

        // File paths differ whenever a pack replaces a file, and get their own lines below.
        Records("body", "bodies", Json(old.Universe.Bodies, Body), Json(now.Universe.Bodies, Body));
        Records("lane", "lanes", Json(old.Universe.Universe.Lanes!, l => l.ToString()), Json(now.Universe.Universe.Lanes!, l => l.ToString()));
        if (before.MapPath != after.MapPath || before.PhysicalLandPath != after.PhysicalLandPath) lines.Add("new map");
        if (before.PopulationGridPath != after.PopulationGridPath) lines.Add("population grid changed");
        if (before.AgeProfilesPath != after.AgeProfilesPath) lines.Add("age profiles changed");
        if (before.EnvironmentPath != after.EnvironmentPath) lines.Add(after.EnvironmentPath == null ? "climate removed" : "new climate");
        Count(now.NormalFiles.Except(old.NormalFiles).SelectMany(f => EnvironmentProfile.ReadNormals(f).Select(n => n.Id)).Distinct().Count(),
            "climate average", "climate averages", "changed");
        Records("climate zone", "climate zones", Json(old.ClimateZones, z => JsonSerializer.Serialize(z)), Json(now.ClimateZones, z => JsonSerializer.Serialize(z)));
        Records("weather layer", "weather layers", Json(old.WeatherLayers, l => JsonSerializer.Serialize(l)), Json(now.WeatherLayers, l => JsonSerializer.Serialize(l)));
        if (now.SimulatedWeather is { } weather)
        {
            if (old.SimulatedWeather?.Settings != weather.Settings) lines.Add("simulated weather changed");
            if (old.SimulatedWeather?.Geography != weather.Geography ||
                old.SimulatedWeather?.Paths.Except([old.SimulatedWeather.Start]).SequenceEqual(weather.Paths.Except([weather.Start])) != true)
                lines.Add("new terrain, ground, lakes or volcanoes");
            if (old.SimulatedWeather?.Start != weather.Start) lines.Add("new starting weather");
        }
        if (before.MarinePath != after.MarinePath) lines.Add("new sea borders");
        if (!before.Rivers.Files.SequenceEqual(after.Rivers.Files)) lines.Add("new river overlay");
        if (!before.Roads.Files.SequenceEqual(after.Roads.Files)) lines.Add("new road overlay");
        if (!before.Cities.Files.SequenceEqual(after.Cities.Files)) lines.Add("new settlement overlay");
        if (!before.Railways.Files.SequenceEqual(after.Railways.Files)) lines.Add("new railway overlay");
        if (!before.Airports.Files.SequenceEqual(after.Airports.Files)) lines.Add("new airport overlay");
        if (!before.Ports.Files.SequenceEqual(after.Ports.Files)) lines.Add("new port overlay");
        if (!before.Impassable.Files.SequenceEqual(after.Impassable.Files)) lines.Add("changed movement barriers");
        Records("settlement type", "settlement types", Json(old.SettlementTypes, t => t.ToString()), Json(now.SettlementTypes, t => t.ToString()));
        Records("unit type", "unit types", Json(old.UnitTypes, t => t.ToString()), Json(now.UnitTypes, t => t.ToString()));
        Records("road type", "road types", Json(old.Infrastructure.Types, t => t.ToString()), Json(now.Infrastructure.Types, t => t.ToString()));
        Records("structure", "structures", Json(old.Infrastructure.Structures, s => s.ToString()), Json(now.Infrastructure.Structures, s => s.ToString()));
        if (!before.LocalizationRoots.SequenceEqual(after.LocalizationRoots)) lines.Add("texts changed");
        return lines;

        void Records(string one, string many, Dictionary<string, string> a, Dictionary<string, string> b, string gone = "removed")
        {
            Count(b.Keys.Count(k => !a.ContainsKey(k)), one, many, "added");
            Count(b.Count(r => a.TryGetValue(r.Key, out var value) && value != r.Value), one, many, "changed");
            Count(a.Keys.Count(k => !b.ContainsKey(k)), one, many, gone);
        }

        void Count(int count, string one, string many, string what)
        {
            if (count > 0) lines.Add($"{count} {(count == 1 ? one : many)} {what}");
        }
    }

    private static string Body(BodySpec body) => JsonSerializer.Serialize(
        body with { Provinces = null, PhysicalLand = null, PopulationGrid = null, AgeProfiles = null, Rivers = null, Roads = null, Cities = null,
            Airports = null, Ports = null, Railways = null, Impassable = null, Climate = null, Marine = null }, LayerJson.Default.BodySpec);

    private static Dictionary<string, string> Events(WorldAssetInfo asset) =>
        Json(EventCatalog.Resolve(asset.EventFiles).ToDictionary(e => e.Key, e => e.Value.Spec),
            spec => JsonSerializer.Serialize(spec, EventJson.Default.EventSpec));

    private static Dictionary<string, string> Json<T>(IEnumerable<KeyValuePair<string, T>> records, Func<T, string> text) =>
        records.ToDictionary(r => r.Key, r => text(r.Value), StringComparer.Ordinal);
}
