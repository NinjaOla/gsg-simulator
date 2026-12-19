using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State.Loading;
using SimEngine.State.Movement;
using SimEngine.State.Pathfinding;
using SimEngine.WorldEditor;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class WorldEditorTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    public void Dispose() => _temp.Delete(true);

    [Theory]
    [InlineData("grid4")]
    [InlineData("climate")]
    [InlineData("valleys")]
    public void ForkRetainsSeedsBordersAndAuthoredWeather(string source)
    {
        var original = StaticWorld.Load(source);
        var project = WorldProject.Fork(source, "fork");
        var path = Path.Combine(_temp.FullName, "project.json");
        project.Save(path);
        var reopened = WorldProject.Load(path);
        var first = PackExporter.Export(project, _temp.FullName);
        var second = PackExporter.Export(reopened, Path.Combine(_temp.FullName, "again"));
        foreach (var file in Directory.EnumerateFiles(first, "*", SearchOption.AllDirectories))
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(second, Path.GetRelativePath(first, file))));
        var asset = WorldCatalog.ValidateStagedPack(first, project.Id);
        var result = WorldCatalog.LoadWorld(asset, out _);
        Assert.Equal(original.Provinces, result.Provinces);
        foreach (var state in result.Provinces)
            Assert.Equal<ProvinceId>(original.Adjacency.NeighborsOf(state.ProvinceId), result.Adjacency.NeighborsOf(state.ProvinceId));
        Assert.Equal(1u, reopened.Scenarios[0].Countries[0].Capital);
        Assert.DoesNotContain(4u, reopened.Scenarios[0].Countries.SelectMany(n => n.Owns));
        if (original.Environment != null)
        {
            var start = new DateOnly(2020, 12, 30);
            var before = new EnvironmentModel(original.Environment, start, 42);
            var after = new EnvironmentModel(asset.LoadEnvironment()!, start, 42);
            before.AdvanceTo(start.AddDays(10));
            after.AdvanceTo(start.AddDays(10));
            foreach (var id in before.Stations) Assert.Equal(before.Weather(id), after.Weather(id));
        }
    }

    [Fact]
    public void PaintedIslandSupportsLakesSharedBordersAndScaledTravel()
    {
        var project = WorldProject.Create("isles", 3000, 36)
            .Paint(ClimateGrid.Brush(0, 0, 15), 1)
            .Paint(ClimateGrid.Brush(-6, 0, 2), null)
            .AddState("East", 125)
            .Paint(ClimateGrid.Brush(11, 0, 8), 2, landOnly: true);
        Assert.Equal(1, ((NetTopologySuite.Geometries.Polygon)project.States[0].Shape!).NumInteriorRings);
        var folder = PackExporter.Export(project, _temp.FullName);
        var asset = WorldCatalog.ValidateStagedPack(folder, project.Id);
        var data = WorldCatalog.LoadWorld(asset, out _);
        var state = WorldLoaders.LoadIntoState(data);
        var map = asset.LoadEnvironment()!;
        Assert.Contains(map.Cells.Values, c => c.Provinces.Length == 2);
        Assert.Contains(map.Cells.Values, c => c.Surface == ThermalSurface.Ocean && c.Provinces.IsEmpty);
        Assert.InRange(Math.Abs(map.Cells.Values.Sum(c => c.AreaM2) - 4 * Math.PI * 3e6 * 3e6), 0, map.Cells.Count);
        Assert.Equal(map.WeatherCellIndex(-179, 45), map.WeatherCellIndex(181, 45));
        var a = new ProvinceId(1);
        var b = new ProvinceId(2);
        (int Distance, int Estimate) Travel(int? radius = null)
        {
            var engine = new SimulationEngine(new SimulationEngineOptions
            {
                StartDate = DateTimeOffset.UnixEpoch, Seed = 123, InitialState = state,
            }, [new MovementSystem(radiusKm: radius)]);
            var networks = engine.State.GetOrCreateExtension<MovementNetworks>();
            return (networks.Land.Start(a, b, 10).CurrentLink.DistanceKm, HaversineHeuristic.Create(state, 1)(a, b));
        }
        var small = Travel();
        var large = Travel(6000);
        Assert.InRange(large.Distance - 2 * small.Distance, -1, 1);
        Assert.InRange(large.Estimate - 2 * small.Estimate, 0, 1);
        Assert.Equal(1, Travel(1).Distance);
    }

    [Fact]
    public void OutlineTakesShortPathAroundGlobeAndRejectsCrossedEdges()
    {
        var area = ClimateGrid.Outline([new(170, 0), new(-170, 0), new(-170, 5), new(170, 5)]);
        Assert.Equal(100, area.Area, 6);
        Assert.Throws<InvalidDataException>(() => ClimateGrid.Outline([new(0, 0), new(1, 1), new(1, 0), new(0, 1)]));
    }

    [Fact]
    public void DateLineIslandAndPolarCapKeepLocalCoverage()
    {
        var project = WorldProject.Create("seam", columns: 24)
            .Paint(ClimateGrid.Brush(180, 0, 4), 1)
            .AddState("North", 1)
            .Paint(ClimateGrid.Brush(0, 90, 3), 2);
        var pack = PackExporter.Export(project, _temp.FullName);
        var asset = WorldCatalog.ValidateStagedPack(pack, project.Id);
        var data = WorldCatalog.LoadWorld(asset, out _);
        Assert.Equal(180_000_000, Math.Abs(data.Provinces[0].CentroidLonE6));
        var map = asset.LoadEnvironment()!;
        Assert.Equal(24, map.Provinces[2].Length);
        Assert.All(map.Provinces[1], link => Assert.True(Math.Abs(map.Cells[link.CellId].LongitudeE6) > 170_000_000));
    }

    [Fact]
    public void OverlappingMasksChangeWeatherOnlyWithinTheirCells()
    {
        var project = WorldProject.Create("masks", columns: 8).Paint(ClimateGrid.Brush(30, 20, 12), 1);
        var scenario = project.Scenarios[0];
        var rule = new PeriodicCurve
        {
            Id = "ice", LabelKey = "environment.glacial", Version = 1, BodyId = 0, Cadence = "yearly",
            InitialPhaseYears = 1, ReferencePhaseYears = 0, PeriodYears = 2,
            Knots = [new(0, 0), new(1, -2000), new(2, 0)], CellIds = [1, 2],
        };
        var profile = scenario.Environment! with { Layers = [rule, rule with { Id = "high", CellIds = [2, 3] }] };
        project = project.SetScenario(0, scenario with { Environment = profile });
        var pack = PackExporter.Export(project, _temp.FullName);
        var map = WorldCatalog.ValidateStagedPack(pack, project.Id).LoadEnvironment()!;
        var model = new EnvironmentModel(map, scenario.StartDate, 1);
        Assert.Equal(-2000, model.Inspect(1).Applied.ShiftMC);
        Assert.Equal(-4000, model.Inspect(2).Applied.ShiftMC);
        Assert.Equal(0, model.Inspect(4).Applied.ShiftMC);
        model.AdvanceTo(scenario.StartDate.AddYears(1));
        Assert.Equal(0, model.Inspect(2).Applied.ShiftMC);
    }

    [Fact]
    public void BrokenCapitalOrScenarioCollisionCannotPublish()
    {
        var fork = WorldProject.Fork("grid4", "broken");
        Assert.Throws<InvalidDataException>(() => PackExporter.Export(fork.Assign(0, 1, 1, false), _temp.FullName));
        Assert.Throws<InvalidDataException>(() => PackExporter.Export(fork.SetScenario(0,
            fork.Scenarios[0] with { Id = "grid4" }), _temp.FullName));
        Assert.Empty(_temp.EnumerateFileSystemInfos());
    }
}
