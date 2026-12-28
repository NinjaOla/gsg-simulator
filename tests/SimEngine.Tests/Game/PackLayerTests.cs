using SimEngine.Game.Packs;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class PackLayerTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    public void Dispose() => _root.Delete(true);

    public PackLayerTests()
    {
        Write("packs/core/pack.json", """{"id":"core","version":"1.0"}""");
        Write("packs/core/rules.json", """{"annualGrowthRateE6":5000,"monthlyProductionE2":100,"initialTreasuryE2":0}""");
        Write("packs/earth/pack.json", """{"id":"earth","version":"1.0","playable":true}""");
        Write("packs/earth/rules.json", """{"startDate":"2000-01-01"}""");
        Write("packs/earth/universe.json", """
            {"home":"earth","bodies":["earth","moon"],"lanes":{"earth-moon":{"from":"earth","to":"moon","distanceKm":384400,"zones":3}}}
            """);
        Write("packs/earth/bodies/earth/body.json", """{"name":"Earth","radiusKm":6371,"gateway":1,"provinces":"map.geojson"}""");
        Write("packs/earth/bodies/earth/map.geojson", "{}");
        Write("packs/earth/bodies/earth/provinces.json", """{"1":{"population":1},"2":{"population":2},"3":{"population":3},"4":{"population":4}}""");
        Write("packs/earth/bodies/moon/body.json", Body("Moon"));
        Write("packs/earth/countries/ARG.json", """{"name":"Argentina","capital":1}""");
        Write("packs/earth/countries/CHL.json", """{"name":"Chile","capital":3}""");
        Write("packs/earth/ownership.json", """{"1":"ARG","2":"ARG","3":"CHL"}""");
    }

    [Fact]
    public void BasePacksCombine()
    {
        var game = Load();
        Assert.Equal(new GameRules(new DateOnly(2000, 1, 1), 5000, 100, 0), game.Rules);
        Assert.Equal(["ARG", "CHL"], game.Countries.Keys);
        Assert.Equal(["earth", "moon"], game.Universe.Universe.Bodies);
        Assert.Equal(PathOf("packs/earth/bodies/earth/map.geojson"), game.Universe.Bodies["earth"].Provinces);
    }

    [Fact]
    public void GeographyCombinesNestedFilesAndAppliesAddOnsByFeatureId()
    {
        const string body = "bodies/earth";
        Write($"packs/earth/{body}/body.json",
            """{"name":"Earth","radiusKm":6371,"provinces":"map.geojson","roads":"roads/","rivers":"river.geojson"}""");
        Write($"packs/earth/{body}/roads/z.geojson", Collection(Line("keep")));
        Write($"packs/earth/{body}/roads/europe/norway/a.geojson", Collection(Line("edit"), Line("gone")));
        Write($"packs/earth/{body}/rivers.geojson", "{}"); // not an implicit folder
        Write($"packs/earth/{body}/river.geojson", Collection(Line("edit")));
        AddOn("pass");
        Write($"mods/pass/{body}/roads/new.geojson", Collection(Line("edit"), Line("new"),
            """{"type":"Feature","id":"gone","properties":{"remove":true},"geometry":null}"""));
        var game = Load("pass").Layers;
        var roads = game.Roads.ReadFeatures();
        Assert.Equal(["edit", "keep", "new"], roads.Select(r => r.Feature.GetProperty("id").GetString()));
        Assert.Equal(PathOf($"mods/pass/{body}/roads/new.geojson"), roads[0].File);
        Assert.Equal(PathOf($"packs/earth/{body}/river.geojson"), Assert.Single(game.Rivers.ReadFeatures()).File);

        AddOn("reset");
        Write($"mods/reset/{body}/body.json", """{"roads":"historical.geojson","rivers":null}""");
        Write($"mods/reset/{body}/historical.geojson", Collection(Line("old")));
        var reset = Load("pass", "reset").Layers;
        Assert.Equal("old", Assert.Single(reset.Roads.ReadFeatures()).Feature.GetProperty("id").GetString());
        Assert.Empty(reset.Rivers.ReadFeatures());
    }

    [Fact]
    public void DuplicateGeographyIdsNameBothFilesInTheSamePack()
    {
        Write("packs/earth/bodies/earth/roads/a.geojson", Collection(Line("pass")));
        Write("packs/earth/bodies/earth/roads/region/b.geojson", Collection(Line("pass")));
        var error = Assert.Throws<InvalidDataException>(() => Load().Layers.Roads.ReadFeatures());
        Assert.Contains("a.geojson", error.Message);
        Assert.Contains("b.geojson", error.Message);
        Assert.Contains("pass", error.Message);
    }

    private static string Collection(params string[] features) =>
        $$"""{"type":"FeatureCollection","features":[{{string.Join(",", features)}}]}""";

    private static string Line(string id) =>
        $$$"""{"type":"Feature","id":"{{{id}}}","properties":{},"geometry":{"type":"LineString","coordinates":[[1,2],[3,4]]}}""";

    [Fact]
    public void AddOnChangesOnlyWhatItMentions()
    {
        AddOn("tweak");
        Write("mods/tweak/rules.json", """{"monthlyProductionE2":250}""");
        Write("mods/tweak/countries/ARG.json", """{"capital":2}""");
        Write("mods/tweak/countries/URY.json", """{"name":"Uruguay","capital":4,"treasuryE2":900}""");
        Write("mods/tweak/ownership.json", """{"1":"CHL","4":"URY"}""");
        Write("mods/tweak/bodies/moon/body.json", """{"look":{"low":"#000000"}}""");
        var game = Load("tweak");
        Assert.Equal((250, 5000), (game.Rules.MonthlyProductionE2, game.Rules.AnnualGrowthRateE6));
        Assert.Equal(new CountrySpec("Argentina", 2), game.Countries["ARG"]);
        Assert.Equal(900, game.Countries["URY"].TreasuryE2);
        Assert.Equal(["CHL", "ARG", "CHL", "URY"], game.Owners.Values);
        Assert.Equal(("#000000", "#FFFFFF"), (game.Universe.Bodies["moon"].Look!.Low, game.Universe.Bodies["moon"].Look!.High));
        Assert.Equal(100, Load().Rules.MonthlyProductionE2); // nothing on disk changed
    }

    [Fact]
    public void SimulatedWeatherCombinesFieldByField()
    {
        const string climate = "bodies/earth/climate";
        Write("packs/earth/bodies/earth/body.json",
            """{"name":"Earth","radiusKm":6371,"provinces":"map.geojson","climate":"climate/cells.json","simulatedWeather":true}""");
        Write($"packs/earth/{climate}/cells.json", "{}");
        Write($"packs/earth/{climate}/regional/normals.json", "{}");
        Assert.Contains("simulation.json", Assert.Throws<InvalidDataException>(() => Load()).Message);
        Write($"packs/earth/{climate}/simulated/simulation.json", """
            {"gravity":9.81,"dayHours":24,"eccentricity":0.0167,"perihelionDay":3,"axialTilt":23.44,"sunlightWm2":1361,"co2Ppm":420,"rotation":true,"oceanCurrents":true,
             "atlanticSinking":true,"hurricanes":true,"quakes":true,"quakeRate":1}
            """);
        Assert.Contains("terrain.bin.gz", Assert.Throws<InvalidDataException>(() => Load()).Message);
        Write($"packs/earth/{climate}/simulated/terrain.bin.gz", "");
        Write($"packs/earth/{climate}/simulated/geography.json", """{"lakes":{"Aral":{"depth":10},"Chad":{"depth":3}}}""");
        Write($"packs/earth/{climate}/simulated/plates.csv", "low");
        Write($"packs/earth/{climate}/simulated/start.state", "");
        AddOn("ice"); // one small file and no body.json
        Write($"mods/ice/{climate}/simulated/simulation.json", """{"co2Ppm":180}""");
        AddOn("tilt");
        Write($"mods/tilt/{climate}/simulated/simulation.json", """{"axialTilt":24.5}""");
        var normal = Load().SimulatedWeather!;
        Assert.Equal(normal.Settings with { Co2Ppm = 180, AxialTilt = 24.5 }, Load("ice", "tilt").SimulatedWeather!.Settings);

        AddOn("ground"); // lakes combine, tables and starting weather are replaced
        Write($"mods/ground/{climate}/simulated/geography.json", """{"lakes":{"Aral":null,"Chad":{"depth":30}}}""");
        Write($"mods/ground/{climate}/simulated/plates.csv", "high");
        Write($"mods/ground/{climate}/simulated/start.state", "");
        var ground = Load("ground").SimulatedWeather!;
        Assert.Equal("""{"lakes":{"Chad":{"depth":30}}}""", ground.Geography);
        Assert.Contains(PathOf($"mods/ground/{climate}/simulated/plates.csv"), ground.Paths);
        Assert.Contains(PathOf($"packs/earth/{climate}/simulated/terrain.bin.gz"), ground.Paths);
        Assert.Equal(PathOf($"mods/ground/{climate}/simulated/start.state"), ground.Start);
        Write($"mods/ground/{climate}/simulated/start/07.state", "");
        Assert.Contains("no folders", Assert.Throws<InvalidDataException>(() => Load("ground")).Message);

        // Averages stack, until a pack brings its own grid.
        AddOn("warm");
        Write($"mods/warm/{climate}/regional/normals.json", "{}");
        Assert.Equal([PathOf($"packs/earth/{climate}/regional/normals.json"), PathOf($"mods/warm/{climate}/regional/normals.json")], Load("warm").NormalFiles);
        AddOn("grid");
        Write("mods/grid/bodies/earth/body.json", """{"climate":"climate/cells.json"}""");
        Write($"mods/grid/{climate}/cells.json", "{}");
        Assert.Empty(Load("warm", "grid").NormalFiles);
        Assert.Equal([PathOf($"mods/warm/{climate}/regional/normals.json")], Load("grid", "warm").NormalFiles);

        AddOn("lost");
        Write($"mods/lost/{climate}/simulation.json", "{}");
        Assert.Contains($"belongs in {PathOf($"mods/lost/{climate}/simulated")}", Assert.Throws<InvalidDataException>(() => Load("lost")).Message);
        AddOn("other");
        Write($"mods/other/{climate}/simulation/simulation.json", "{}");
        Assert.Contains("Folders: regional, simulated", Assert.Throws<InvalidDataException>(() => Load("other")).Message);

        Write($"mods/ice/{climate}/simulated/simulation.json", """{"co2Ppm":18}""");
        var error = Assert.Throws<InvalidDataException>(() => Load("ice")).Message;
        Assert.Contains(PathOf($"mods/ice/{climate}/simulated/simulation.json"), error);
        Assert.Contains("co2Ppm must be 100 to 5000", error);
        Write($"mods/ice/{climate}/simulated/simulation.json", """{"co2":180}""");
        Assert.Throws<InvalidDataException>(() => Load("ice"));
        File.Move(PathOf($"mods/ice/{climate}/simulated/simulation.json"), PathOf($"mods/ice/{climate}/simulated/simulations.json"));
        Assert.Contains("not part of a climate", Assert.Throws<InvalidDataException>(() => Load("ice")).Message);
    }

    [Fact]
    public void TwoAddOnsCombineAndTheLastOneWins()
    {
        AddOn("a");
        AddOn("b");
        Write("mods/a/countries/ARG.json", """{"name":"A","capital":2}""");
        Write("mods/b/countries/ARG.json", """{"name":"B"}""");
        Assert.Equal(new CountrySpec("B", 2), Load("a", "b").Countries["ARG"]);
        Assert.Equal(new CountrySpec("A", 2), Load("b", "a").Countries["ARG"]);

        Write("mods/a/universe.json", """{"addBodies":["venus"]}""");
        Write("mods/a/bodies/venus/body.json", Body("Venus"));
        Write("mods/b/universe.json", """{"addBodies":["mars"]}""");
        Write("mods/b/bodies/mars/body.json", Body("Mars"));
        Assert.Equal(["earth", "moon", "venus", "mars"], Load("a", "b").Universe.Universe.Bodies);
    }

    [Fact]
    public void BodiesAndLanesCanBeRemoved()
    {
        AddOn("alone");
        Write("mods/alone/universe.json", """{"bodies":["earth"]}""");
        var game = Load("alone");
        Assert.Equal(["earth"], game.Universe.Bodies.Keys);
        Assert.Empty(game.Universe.Universe.Lanes!);

        Write("mods/alone/universe.json", """{"lanes":{"earth-moon":null}}""");
        Assert.Empty(Load("alone").Universe.Universe.Lanes!);
        Assert.Equal(2, Load("alone").Universe.Bodies.Count);
    }

    [Fact]
    public void DisabledCountryLeavesItsProvincesUnowned()
    {
        AddOn("a", ""","disable":{"countries":["ARG"]}""");
        AddOn("b", ""","disable":{"countries":["ARG"]}"""); // two add-ons may agree
        var game = Load("a", "b");
        Assert.Equal(["CHL"], game.Countries.Keys);
        Assert.Equal([3u], game.Owners.Keys);
    }

    [Fact]
    public void PlayablePackCanStartFromAnEmptyMap()
    {
        Write("mods/empire/pack.json", """{"id":"empire","version":"1.0","playable":true,"requires":["earth"],"clear":["countries"]}""");
        Write("mods/empire/rules.json", """{"startDate":"1200-01-01"}""");
        Write("mods/empire/countries/INC.json", """{"name":"Inca","capital":2}""");
        Write("mods/empire/ownership.json", """{"2":"INC","3":"INC"}""");
        AddOn("tweak"); // made for earth, which is below empire
        Write("mods/tweak/rules.json", """{"initialTreasuryE2":7}""");
        var library = PackLibrary.Scan(_root.FullName);
        var stack = library.Resolve("empire", "tweak");
        Assert.Equal(["core", "earth", "empire", "tweak"], stack.Select(p => p.Id));
        var game = PackContent.Load(stack);
        Assert.Equal(["INC"], game.Countries.Keys);
        Assert.Equal([2u, 3u], game.Owners.Keys);
        Assert.Equal((1200, 7), (game.Rules.StartDate.Year, game.Rules.InitialTreasuryE2));
        Assert.Equal(2, game.Universe.Bodies.Count);
    }

    [Fact]
    public void NewMapComesFromThePackThatNamesIt()
    {
        AddOn("map");
        Write("mods/map/bodies/earth/body.json", """{"provinces":"map.geojson"}""");
        Write("mods/map/bodies/earth/map.geojson", "{}");
        Assert.Equal(PathOf("mods/map/bodies/earth/map.geojson"), Load("map").Universe.Bodies["earth"].Provinces);
    }

    [Fact]
    public void ProvincesAreLayersToo()
    {
        AddOn("split");
        // No body.json needed to change only this.
        Write("mods/split/bodies/earth/provinces.json", """{"1":{"population":9},"2":null,"25":{"population":1}}""");
        AddOn("late");
        Write("mods/late/ownership.json", """{"2":"CHL"}"""); // made for the old map
        var game = Load("split", "late");
        Assert.Equal([1u, 3u, 4u, 25u], game.Provinces.Keys);
        Assert.Equal(9, game.Provinces[1].Population);
        Assert.Equal([1u, 3u], game.Owners.Keys);
        Assert.Equal([2u], game.RemovedProvinces);
        Assert.Contains("province 9", Assert.Throws<InvalidDataException>(() =>
        {
            Write("mods/late/ownership.json", """{"9":"CHL"}""");
            Load("split", "late");
        }).Message);
    }

    [Fact]
    public void TwoPacksCannotAddTheSameProvinceId()
    {
        Write("mods/a/pack.json", """{"id":"a","version":"1.0","targets":["earth","b"]}"""); // targeting each other must not confuse the check
        Write("mods/b/pack.json", """{"id":"b","version":"1.0","targets":["earth","a"]}""");
        AddOn("c");
        Write("mods/patch/pack.json", """{"id":"patch","version":"1.0","targets":["a"]}""");
        Write("mods/a/bodies/earth/provinces.json", """{"50":{"population":1}}""");
        Write("mods/c/bodies/earth/provinces.json", """{"50":{"population":2}}""");
        Write("mods/patch/bodies/earth/provinces.json", """{"50":{"population":3},"1":{"population":4}}""");
        var error = Assert.Throws<InvalidDataException>(() => Load("a", "c")).Message;
        Assert.Contains("50 is already used by the pack 'a'", error);
        Assert.Contains("mods/c", error);
        var game = Load("a", "b", "patch"); // made for a, so this is a change
        Assert.Equal((3, 4), (game.Provinces[50].Population, game.Provinces[1].Population));
    }

    [Theory]
    [InlineData("bodies/earth/provinces.json", """{"7":null}""", "7")]
    [InlineData("bodies/earth/provinces.json", """{"1000000":{"population":1}}""", "1000000")]
    [InlineData("bodies/earth/provinces.json", """{"north":{"population":1}}""", "north")]
    [InlineData("bodies/earth/provinces.json", """{"7":{}}""", "population")]
    [InlineData("bodies/earth/provinces.json", """{"1":{"population":-1}}""", "population")]
    [InlineData("bodies/earth/provinces.json", """{"3":null}""", "capital")]
    [InlineData("bodies/earth/provinces.json", """{"1":null}""", "gateway")]
    [InlineData("countries/ARG.json", """{"captial":2}""", "captial")]
    [InlineData("countries/ARG.json", """{"capital":"two"}""", "capital")]
    [InlineData("countries/ARG.json", """{"capital":3}""", "CHL")]
    [InlineData("countries/ARG.json", """{"capital":null}""", "capital")]
    [InlineData("countries/ARG.json", """{"treasuryE2":null}""", "treasuryE2")]
    [InlineData("countries/ARG.json", """{"name":"A","name":"B"}""", "name")]
    [InlineData("countries/ARH.json", """{"capital":2}""", "name")]
    [InlineData("countries/arg.json", """{"capital":2}""", "ARG")]
    [InlineData("ownership.json", """{"2":"CHI"}""", "CHI")]
    [InlineData("ownership.json", """{"02":"CHL"}""", "02")]
    [InlineData("ownership.json", """{"2":5}""", "tag")]
    [InlineData("rules.json", """{"monthlyProductionE2":-1}""", "monthlyProductionE2")]
    [InlineData("universe.json", """{"addBodies":["pluto"]}""", "pluto")]
    [InlineData("universe.json", """{"addBodies":"moon"}""", "addBodies")]
    [InlineData("universe.json", """{"lanes":{"earth-mon":null}}""", "earth-mon")]
    [InlineData("bodies/moom/body.json", """{"radiusKm":5}""", "name")]
    [InlineData("bodies/moon/body.json", """{"look":{"low":"red"}}""", "#RRGGBB")]
    [InlineData("bodies/earth/body.json", """{"provinces":"../map.geojson"}""", "map.geojson")]
    [InlineData("bodies/earth/body.json", """{"roads":"../roads/"}""", "roads")]
    [InlineData("infrastructure/road-types.json", """{"dirt":{"speedMultiplier":0,"capacity":1,"color":"#AAAABB"}}""", "dirt.speedMultiplier")]
    [InlineData("infrastructure/structures.json", """{"bridge":{"color":"bad"}}""", "bridge.color")]
    [InlineData("rule.json", "{}", "rules.json")]
    [InlineData("country/ARG.json", "{}", "countries")]
    [InlineData("countries/ARG.json", "[]", "object")]
    public void MistakesNameTheFileAndTheField(string file, string json, string expected)
    {
        AddOn("oops");
        Write($"mods/oops/{file}", json);
        var error = Assert.Throws<InvalidDataException>(() => Load("oops")).Message;
        Assert.Contains(Path.Combine("mods", "oops"), error);
        Assert.Contains(expected, error);
    }

    [Fact]
    public void MissingRuleDoesNotBecomeZero()
    {
        Write("packs/earth/rules.json", "{}");
        Assert.Contains("startDate", Assert.Throws<InvalidDataException>(() => Load()).Message);
    }

    [Theory]
    [InlineData(""","disable":{"countries":["AGR"]}""", "AGR")]
    [InlineData(""","clear":["country"]""", "country")]
    public void ManifestMistakesAreNamed(string extra, string expected)
    {
        AddOn("oops", extra);
        Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => Load("oops")).Message);
    }

    [Fact]
    public void BrokenPackDoesNotHideOthers()
    {
        Write("mods/broken/pack.json", """{"id":"other","version":"1.0"}""");
        Write("mods/earth/pack.json", """{"id":"earth","version":"9.0"}""");
        Directory.CreateDirectory(PathOf("mods/leftover"));
        var library = PackLibrary.Scan(_root.FullName);
        Assert.Equal(["core", "earth"], library.Packs.Keys);
        Assert.Equal("1.0", library.Packs["earth"].Manifest.Version);
        Assert.Equal(["broken", "earth"], library.Broken.Select(b => Path.GetFileName(b.Folder)));
        Assert.Contains("broken:", Assert.Throws<InvalidDataException>(() => library.Resolve("broken")).Message);
    }

    [Fact]
    public void OnlyFittingPacksCanBeCombined()
    {
        Write("mods/realms/pack.json", """{"id":"realms","version":"1.0","playable":true}""");
        Write("mods/library/pack.json", """{"id":"library","version":"1.0"}""");
        Write("mods/uses/pack.json", """{"id":"uses","version":"1.0","targets":["earth"],"requires":["library"]}""");
        Write("mods/smuggler/pack.json", """{"id":"smuggler","version":"1.0","targets":["earth"],"requires":["realms"]}""");
        Write("mods/x/pack.json", """{"id":"x","version":"1.0","targets":["earth"],"requires":["y"]}""");
        Write("mods/y/pack.json", """{"id":"y","version":"1.0","requires":["x"]}""");
        var library = PackLibrary.Scan(_root.FullName);
        Assert.Equal(["core", "earth", "library", "uses"], library.Resolve("earth", "uses").Select(p => p.Id));
        Fails("not playable", "library");
        Fails("does not fit", "realms", "uses");
        Fails("not an add-on", "earth", "library");
        Fails("game of its own", "earth", "smuggler");
        Fails("requires itself", "earth", "x");
        Fails("not installed", "earth", "missing");

        void Fails(string expected, string playable, params string[] addOns) =>
            Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => library.Resolve(playable, addOns)).Message);
    }

    private PackContent Load(params string[] addOns) =>
        PackContent.Load(PackLibrary.Scan(_root.FullName).Resolve("earth", addOns));

    private void AddOn(string id, string extra = "") =>
        Write($"mods/{id}/pack.json", $$"""{"id":"{{id}}","version":"1.0","targets":["earth"]{{extra}}}""");

    private static string Body(string name) =>
        $$$"""{"name":"{{{name}}}","radiusKm":1737,"look":{"position":[36,0,0],"low":"#444444","high":"#FFFFFF"}}""";

    private string PathOf(string name) => Path.GetFullPath(name.Replace('/', Path.DirectorySeparatorChar), _root.FullName);

    private void Write(string name, string contents)
    {
        var path = PathOf(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }
}
