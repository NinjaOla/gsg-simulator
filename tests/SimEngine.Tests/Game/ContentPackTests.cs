using SimEngine.Game.Narrative;
using SimEngine.Game.Worlds;
using Xunit;

namespace SimEngine.Tests.Game;

/// <summary>Choosing add-ons for a game, on a small installation of its own.</summary>
public sealed class ContentPackTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    public void Dispose() => _root.Delete(true);

    public ContentPackTests()
    {
        Write("packs/core/pack.json", """{"id":"core","version":"1.0"}""");
        Write("packs/core/rules.json", """{"startDate":"2000-01-01","annualGrowthRateE6":0,"monthlyProductionE2":0,"initialTreasuryE2":0}""");
        Write("packs/grid/pack.json", """{"id":"grid","version":"1.0"}""");
        Write("packs/grid/universe.json", """{"home":"globe","bodies":["globe"]}""");
        Write("packs/grid/bodies/globe/body.json", """{"name":"Globe","radiusKm":6371,"provinces":"map.geojson"}""");
        Write("packs/grid/bodies/globe/map.geojson", File.ReadAllText(WorldCatalog.Find("test-square")!.MapPath));
        Write("packs/grid/countries/ONE.json", """{"name":"One","capital":1}""");
        Write("packs/grid/ownership.json", """{"1":"ONE","2":"ONE"}""");
        Write("packs/a/pack.json", """{"id":"a","version":"1.0","requires":["grid"],"playable":true}""");
        Write("packs/b/pack.json", """{"id":"b","version":"1.0","requires":["grid"],"playable":true}""");
        Write("packs/grid/events/base.json", """
            {"schemaVersion":1,"events":[
              {"id":"fair","trigger":{"type":"yearly"},"effects":[{"type":"event.publish_news","text":"fair"}]},
              {"id":"race","trigger":{"type":"yearly"},"effects":[{"type":"event.publish_news","text":"race"}]}]}
            """);
        Write("mods/fairs/pack.json", """{"id":"fairs","name":"More Fairs","version":"1.2","targets":["a"]}""");
        Write("mods/fairs/events/changes.json", """
            {"schemaVersion":1,"events":[],"disable":["race"],"replace":[
              {"id":"fair","trigger":{"type":"monthly"},"effects":[{"type":"event.publish_news","text":"fair"}]}]}
            """);
        Write("mods/two/pack.json", """{"id":"two","version":"1.0","targets":["grid"],"order":5}""");
        Write("mods/two/countries/TWO.json", """{"name":"Two","capital":2}""");
        Write("mods/two/countries/ONE.json", """{"name":"First"}""");
        Write("mods/two/ownership.json", """{"2":"TWO"}""");
        Write("mods/two/rules.json", """{"startDate":"1900-01-01"}""");
        Write("mods/renamed/pack.json", """{"id":"renamed","version":"1.0","targets":["two"]}""");
        Write("mods/renamed/countries/ONE.json", """{"name":"Uno"}""");
    }

    private GameCatalog Catalog => new(_root.FullName);

    [Fact]
    public void UnitOverridesAffectOnlyWorldsWithGroundUnits()
    {
        Write("packs/core/units/types.json", """
            {"infantry":{"roadSpeed":1,"offRoadSpeed":1,"attack":3,"defense":4,"supplyDemand":1}}
            """);
        Write("packs/a/bodies/globe/body.json", """{"groundUnits":true}""");
        string Hash(string id) => WorldCatalog.ComputeContentHash(Catalog.Find(id, ["two"])!);
        var enabled = Hash("a");
        var disabled = Hash("b");
        Write("mods/two/units/types.json", """{"infantry":{"supplyDemand":2}}""");
        var infantry = Catalog.Find("a", ["two"])!.UnitTypes["infantry"];
        Assert.Equal((3, 2), (infantry.Attack, infantry.SupplyDemand));
        Assert.NotEqual(enabled, Hash("a"));
        Assert.Equal(disabled, Hash("b"));
        Write("mods/two/units/types.json", """{"infantry":{"offRoadSpeed":0}}""");
        Assert.Throws<InvalidDataException>(() => Catalog.Find("a", ["two"]));
    }

    [Theory]
    [InlineData("ports", "industrial", true)]
    [InlineData("airports", "dual", true)]
    [InlineData("airports", "domestic", false)]
    [InlineData("ports", "passenger", false)]
    public void TransportHubsCheckRoleByLayer(string layer, string role, bool allowed)
    {
        Write($"mods/two/bodies/globe/{layer}/region/test.geojson", $$$"""
            {"type":"FeatureCollection","features":[
              {"type":"Feature","id":"hub","properties":{"name":"Hub","role":"{{{role}}}"},
               "geometry":{"type":"Point","coordinates":[10,60]}}
            ]}
            """);
        var world = Catalog.Find("a", ["two"])!;
        if (allowed) Assert.Equal(layer == "airports", Assert.Single(world.ReadHubs()).Airport);
        else Assert.Throws<InvalidDataException>(() => world.ReadHubs());
    }

    [Fact]
    public void SettlementMarkersUseLayeredTypesWithoutChangingProvincePopulation()
    {
        Write("packs/core/settlements/types.json", """{"town":{"size":7,"color":"#AABBCC","minZoom":5}}""");
        Write("mods/two/settlements/types.json", """{"town":{"size":9}}""");
        Write("mods/two/bodies/globe/cities/region/towns.geojson", """
            {"type":"FeatureCollection","features":[
              {"type":"Feature","id":"port","properties":{"name":"Harbour","type":"town","population":4200},
               "geometry":{"type":"Point","coordinates":[13.2,68.5]}}
            ]}
            """);
        var world = Catalog.Find("a", ["two"])!;
        var marker = Assert.Single(world.ReadSettlements());
        Assert.Equal(("port", "Harbour", 4200L, 13.2, 68.5),
            (marker.Id, marker.Name, marker.Population, marker.Longitude, marker.Latitude));
        Assert.Equal((9, "#AABBCC", 5f), (marker.Style.Size, marker.Style.Color, marker.Style.MinZoom));
        Assert.All(WorldCatalog.LoadWorld(world).Provinces, p => Assert.Equal(0, p.InitialPopulation));
    }

    [Fact]
    public void NamedCentreSharesItsUrbanAreasPopulation()
    {
        Write("packs/core/settlements/types.json", """{"town":{"size":7,"color":"#AABBCC","minZoom":5}}""");
        Write("mods/two/bodies/globe/cities/area.geojson", """
            {"type":"FeatureCollection","features":[
              {"type":"Feature","id":"port","properties":{"name":"Port","type":"town","populationIncludedIn":"area"},
               "geometry":{"type":"Point","coordinates":[1,1]}},
              {"type":"Feature","id":"area","properties":{"name":"Area","type":"town","population":4200,"anchor":[2,2]},
               "geometry":{"type":"Polygon","coordinates":[[[0,0],[3,0],[3,3],[0,3],[0,0]]]}}
            ]}
            """);
        var places = Catalog.Find("a", ["two"])!.ReadSettlements();
        var area = places.Single(p => p.Footprint != null);
        Assert.Equal(2, area.Longitude);
        var port = places.Single(p => p.PopulationIncludedIn == area.Id);
        Assert.Null(port.Population);
        Assert.Equal(4200L, places.Sum(p => p.Population));
    }

    [Theory]
    [InlineData("unknown", 60, "unknown type")]
    [InlineData("town", 91, "coordinates")]
    public void InvalidSettlementMarkersIdentifyTheirSource(string type, int latitude, string problem)
    {
        Write("packs/core/settlements/types.json", """{"town":{"size":7,"color":"#AABBCC","minZoom":5}}""");
        Write("mods/two/bodies/globe/cities/towns.geojson", $$$"""
            {"type":"FeatureCollection","features":[
              {"type":"Feature","id":"port","properties":{"name":"Harbour","type":"{{{type}}}","population":4200},
               "geometry":{"type":"Point","coordinates":[13,{{{latitude}}}]}}
            ]}
            """);
        var error = Assert.Throws<InvalidDataException>(() => Catalog.Find("a", ["two"])!.ReadSettlements());
        Assert.Contains("towns.geojson", error.Message);
        Assert.Contains(problem, error.Message);
    }

    [Fact]
    public void RoadDefinitionsMergeByFieldAndRoutesAreOptional()
    {
        Write("packs/core/infrastructure/road-types.json",
            """{"paved":{"speedMultiplier":0.8,"capacity":60,"color":"#F8B952"}}""");
        Write("packs/core/infrastructure/structures.json", """{"normal":{}}""");
        Write("mods/two/infrastructure/road-types.json",
            """{"paved":{"capacity":75},"trail":{"speedMultiplier":0.3,"capacity":5,"color":"#765432"}}""");
        Write("mods/two/infrastructure/structures.json",
            """{"pontoon":{"crossesWater":true,"destructible":true,"color":"#ABCDEF","width":4}}""");
        Write("mods/two/bodies/globe/roads/pass.geojson", """
            {"type":"FeatureCollection","features":[
              {"type":"Feature","id":"a","properties":{},"geometry":{"type":"LineString","coordinates":[[0,0],[1,1]]}},
              {"type":"Feature","id":"b","properties":{"route":"E6","type":"trail","structure":"pontoon"},
               "geometry":{"type":"LineString","coordinates":[[1,1],[2,2]]}}
            ]}
            """);
        var roads = Catalog.Find("a", ["two"])!.ReadRoads();
        Assert.Null(roads[0].Route);
        Assert.Equal((0.8m, 75, "#F8B952"), (roads[0].Type.SpeedMultiplier, roads[0].Type.Capacity, roads[0].Type.Color));
        Assert.Null(roads[0].Structure.Color);
        Assert.Equal("E6", roads[1].Route);
        Assert.Equal(5, roads[1].Type.Capacity);
        Assert.True(roads[1].Structure.CrossesWater);
        Assert.Equal(("#ABCDEF", 4), (roads[1].Structure.Color, roads[1].Structure.Width));
    }

    [Theory]
    [InlineData("type")]
    [InlineData("structure")]
    public void UnknownRoadDefinitionsIdentifyTheSource(string field)
    {
        Write("packs/core/infrastructure/road-types.json",
            """{"paved":{"speedMultiplier":0.8,"capacity":60,"color":"#F8B952"}}""");
        Write("packs/core/infrastructure/structures.json", """{"normal":{}}""");
        Write("mods/two/bodies/globe/roads/pass.geojson", $$$"""
            {"type":"FeatureCollection","features":[
              {"type":"Feature","properties":{"{{{field}}}":"missing"},"geometry":{"type":"LineString","coordinates":[[0,0],[1,1]]}}
            ]}
            """);
        var error = Assert.Throws<InvalidDataException>(() => Catalog.Find("a", ["two"])!.ReadRoads());
        Assert.Contains("pass.geojson", error.Message);
        Assert.Contains($"unknown road {field} 'missing'", error.Message);
    }

    [Fact]
    public void AddOnsBelongToOneGame()
    {
        var catalog = Catalog;
        var (plain, with, other) = (catalog.Find("a")!, catalog.Find("a", ["fairs"])!, catalog.Find("b")!);
        Assert.Equal(plain.MapPath, with.MapPath);
        Assert.NotEqual(WorldCatalog.ComputeContentHash(plain), WorldCatalog.ComputeContentHash(with));
        Assert.Equal("monthly", Assert.Single(EventCatalog.Load(with.EventFiles).Stories).Value.Spec.Trigger.Type);
        Assert.Equal("yearly", EventCatalog.Load(plain.EventFiles).Stories["fair"].Spec.Trigger.Type);
        Assert.Contains("race", EventCatalog.Load(other.EventFiles).Stories.Keys);
        Assert.Contains("does not fit", Assert.Throws<InvalidDataException>(() => catalog.Find("b", ["fairs"])).Message);
        Assert.Contains("not installed", Assert.Throws<InvalidDataException>(() => catalog.Find("a", ["gone"])).Message);
        Assert.Throws<InvalidDataException>(() => catalog.Find("a", ["two", "two"]));
        Assert.Null(catalog.Find("nothing", ["two"]));
    }

    [Fact]
    public void ThePlayersOrderDecides()
    {
        Write("mods/third/pack.json", """{"id":"third","version":"1.0","targets":["grid"]}""");
        Write("mods/third/countries/ONE.json", """{"name":"Primus"}""");
        var catalog = Catalog;
        var (first, second) = (catalog.Find("a", ["two", "third"])!, catalog.Find("a", ["third", "two"])!);
        Assert.Equal("Primus", first.Countries.Single(c => c.Tag == "ONE").DisplayName);
        Assert.Equal("First", second.Countries.Single(c => c.Tag == "ONE").DisplayName);
        Assert.NotEqual(WorldCatalog.ComputeContentHash(first), WorldCatalog.ComputeContentHash(second));
        Assert.Equal(["third", "two"], second.AddOns);
    }

    [Fact]
    public void MenuOffersOnlyWhatFits()
    {
        var catalog = Catalog;
        Assert.Equal([new("two", "two", "1.0"), new AddOnInfo("fairs", "More Fairs", "1.2")], catalog.AddOnsFor("a", []));
        Assert.Equal(["two"], catalog.AddOnsFor("b", []).Select(a => a.Id));
        Assert.Equal(["two", "renamed"], catalog.AddOnsFor("b", ["two"]).Select(a => a.Id)); // an add-on for an add-on
        // Remembered choices: one was uninstalled, and another needs it.
        Assert.Equal(["fairs"], catalog.Usable("a", ["gone", "renamed", "fairs", "fairs"]));
    }

    [Fact]
    public void SummaryCountsWhatEachAddOnChanges()
    {
        var catalog = Catalog;
        Assert.Equal(["1 event changed", "1 event disabled"], catalog.ChangesBy("a", [], "fairs"));
        Assert.Equal(["1 country added", "1 country changed", "1 province with another owner", "1 rule changed"],
            catalog.ChangesBy("a", ["fairs"], "two"));
        Assert.Equal(["1 country changed"], catalog.ChangesBy("a", ["two", "renamed"], "renamed"));

        Write("mods/world/pack.json", """{"id":"world","version":"1.0","targets":["grid"]}""");
        Write("mods/world/universe.json", """{"addBodies":["moon"],"lanes":{"up":{"from":"globe","to":"moon","distanceKm":9,"zones":1}}}""");
        Write("mods/world/bodies/moon/body.json",
            """{"name":"Moon","radiusKm":1737,"look":{"position":[36,0,0],"low":"#444444","high":"#FFFFFF"}}""");
        Write("mods/world/bodies/globe/body.json", """{"provinces":"map.geojson"}""");
        Write("mods/world/bodies/globe/map.geojson", File.ReadAllText(WorldCatalog.Find("test-square")!.MapPath));
        Write("mods/world/localization/en/ui.json", "{}");
        Assert.Equal(["1 body added", "1 lane added", "new map", "texts changed"], Catalog.ChangesBy("a", [], "world"));
    }

    [Fact]
    public void MissingPacksAreAllNamed()
    {
        var catalog = Catalog;
        catalog.Require(catalog.Find("a", ["fairs"])!.PackVersions);
        var error = Assert.Throws<InvalidDataException>(() => catalog.Require(["core@1.0", "fairs@2.0", "gone@1.0"])).Message;
        Assert.Contains("fairs 2.0 (you have 1.2)", error);
        Assert.Contains("gone 1.0 (not installed)", error);
        Assert.DoesNotContain("core", error);
    }

    private void Write(string name, string contents)
    {
        var path = Path.Combine(_root.FullName, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }
}
