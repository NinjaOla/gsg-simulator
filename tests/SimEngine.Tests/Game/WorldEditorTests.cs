using System.Text.Json;
using NetTopologySuite.Geometries;
using SimEngine.Game.Weather;
using SimEngine.Game.Worlds;
using SimEngine.Contracts;
using SimEngine.Contracts.Wire;
using SimEngine.Ids;
using SimEngine.Server;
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

    [Fact]
    public void PlanetaryPhysicsIgnoresProvinceSplitsAndReferenceAvailabilityAcrossReload()
    {
        var land = ClimateGrid.Outline([new(-79, -20), new(70, -20), new(70, 35), new(-79, 35)]);
        var world = WorldProject.CreatePlanetary("tiny", columns: 8).Paint(land, 1)
            .Paint(ClimateGrid.Brush(116, 25, 6), null, unassigned: true);
        var scenario = world.Scenarios[0];
        var source = scenario.Environment!;
        var forest = SurfaceMaterial.EarthLike[0] with { Id = "mod.forest", SoilCapacityMm = 220, EvaporationFactor = 0.3 };
        world = world.SetScenario(0, scenario with { Environment = source with { Materials = source.Materials.Add(forest) } })
            .PaintSurface(0, [11], forest.Id, 700).ToggleStation(0, 12);
        var file = Path.Combine(_temp.FullName, "tiny.world.json");
        world.Save(file);
        var reopened = WorldProject.Load(file);
        var pack = PackExporter.Export(reopened, _temp.FullName);
        var map = WorldCatalog.ValidateStagedPack(pack, "tiny").LoadEnvironment()!;
        Assert.False(map.HasNormals);
        Assert.Equal(forest.Id, map.Cell(12).Physical!.MaterialId);
        Assert.Contains(map.Cells.Values, c => c.Physical!.LandFractionE6 > 0 && c.Provinces.IsEmpty);
        var split = reopened.AddState("East", 500).Paint(ClimateGrid.Brush(25, 20, 18), 2, landOnly: true);
        var profile = ClimateGrid.Resolve(split, split.Scenarios[0])!;
        Assert.Contains(profile.Cells, c => c.Provinces.Length == 2);
        var reference = new EnvironmentMap(profile with
        {
            Normals = [ClimateGrid.Preset("zero", 0, 0)],
            Cells = [.. profile.Cells.Select(c => c with { Normal = "zero", Monsoon = true,
                LouisianaCoast = true, AtlanticExposurePercent = 100, Upwind = c.Neighbors[0].CellId })],
        });
        Assert.Equal(new MonthlyNormal(0, 0), reference.ProvinceNormal(2, 1));
        var original = new EnvironmentModel(map, scenario.StartDate, 42);
        var other = new EnvironmentModel(reference, scenario.StartDate, 42);
        Assert.Null(original.Inspect(12).Observation.NormalC10);
        Assert.Equal(0, other.Inspect(12).Observation.NormalC10);
        Assert.Null(Station(original).ReferenceDepartureC10);
        Assert.Equal(other.Weather(12).TemperatureC10, Station(other).ReferenceDepartureC10);
        var resumed = original;
        for (var day = 1; day <= 366; day++)
        {
            var date = scenario.StartDate.AddDays(day);
            original.AdvanceTo(date);
            other.AdvanceTo(date);
            if (day == 31) resumed = Reload(map, scenario.StartDate, day);
            resumed.AdvanceTo(date);
            foreach (var id in map.WeatherCells)
            {
                Assert.Equal(original.Weather(id), other.Weather(id));
                Assert.Equal(original.Weather(id), resumed.Weather(id));
            }
        }
        Assert.NotEqual(original.Exposure(1), other.Exposure(1));
        Assert.Equal(original.Exposure(1), resumed.Exposure(1));
        var saved = EnvironmentSnapshot.Capture(original);
        var comparison = EnvironmentSnapshot.Capture(other);
        var continued = EnvironmentSnapshot.Capture(resumed);
        Assert.Equal(saved.Bodies[0].VapourMm10, comparison.Bodies[0].VapourMm10);
        Assert.Equal(saved.Bodies[0].VapourRemainder, comparison.Bodies[0].VapourRemainder);
        Assert.Equal(saved.Bodies[0].VapourRemainder, continued.Bodies[0].VapourRemainder);
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(reference, scenario.StartDate, 42, saved));

        static StationReading Station(EnvironmentModel model)
        {
            var update = new SessionStreamUpdate { Weather = WeatherProjection.Project(model) };
            var bytes = WireCodec.Encode(new ServerMessages.StreamUpdatePush(update));
            return Assert.Single(Assert.IsType<ServerMessages.StreamUpdatePush>(WireCodec.DecodeServer(bytes)).Update.Weather!.Stations);
        }
    }

    internal static EnvironmentModel Reload(EnvironmentMap map, DateOnly start, int days)
    {
        var options = new SimulationEngineOptions
        {
            StartDate = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            Seed = 42, StateSectionCodecs = [new EnvironmentCodec(map)],
        };
        var engine = new SimulationEngine(options, [new EnvironmentSystem(map)]);
        engine.Step(TimeSpan.FromDays(days));
        using var stream = new MemoryStream();
        engine.Save(stream);
        stream.Position = 0;
        var loaded = SimulationEngine.Load(stream, [new EnvironmentSystem(map)], options.ComponentCodecs,
            options.StateSectionCodecs, options.SaveMetadata);
        return Assert.IsType<EnvironmentModel>(EnvironmentState.For(loaded.State));
    }

    [Fact]
    public async Task WarmedExportMatchesPreviewAndReloadDoesNotResetTheClimate()
    {
        var project = Divide.Create();
        var scenario = project.Scenarios.Single();
        var start = scenario.StartDate;
        using var builder = new PreviewBuilder();
        builder.Schedule(project, scenario, new(42, 0, true) { SpinUpCycles = 12 });
        PreviewResult? preview = null;
        while (builder.Busy)
        {
            preview = builder.Poll();
            await Task.Yield();
        }
        var result = Assert.IsType<SpinUpResult>(preview!.SpinUp);
        Assert.True(result.Converged);
        Assert.InRange(result.HeatDifferenceMJm2, 0, 25);
        Assert.InRange(result.StorageDifferenceMm, 0, 5);
        Assert.InRange(result.WindDifferenceMs, 0, 0.25);
        var pack = PackExporter.ExportWarmed(project, _temp.FullName, scenario.Id, result);
        var profile = WorldCatalog.ValidateStagedPack(pack, scenario.Id).ReadEnvironment()!;
        var map = new EnvironmentMap(profile);
        var campaign = new EnvironmentModel(map, start, 42);
        var cold = new EnvironmentModel(new(profile with { InitialClimate = null }), start, 42);
        Assert.Contains(map.WeatherCells, id => campaign.Weather(id) != cold.Weather(id));
        Assert.Equal(map.WeatherCells.Select(preview.Model!.Weather), map.WeatherCells.Select(campaign.Weather));
        Assert.Equal(map.Stations.Select(preview.Model.Heat), map.Stations.Select(campaign.Heat));
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(map, start, 43));
        Assert.Throws<InvalidDataException>(() => new EnvironmentModel(map, start.AddDays(1), 42));
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with { Planet = profile.Planet! with { AxialTilt = 0 } }));

        var resumed = Reload(map, start, 31);
        campaign.AdvanceTo(start.AddDays(213));
        resumed.AdvanceTo(start.AddDays(213));
        Assert.Equal(map.WeatherCells.Select(campaign.Weather), map.WeatherCells.Select(resumed.Weather));
        Assert.Equal(map.WeatherCells.Select(campaign.Heat), map.WeatherCells.Select(resumed.Heat));
    }

    [Fact]
    public void SpinUpReportsTheRunLimitAndRespectsCustomSolarCycles()
    {
        var project = Divide.Create();
        var scenario = project.Scenarios.Single();
        var profile = ClimateGrid.Resolve(project, scenario)! with { Planet = new(DayHours: 30, YearDays: 400) };
        var result = ClimateSpinUp.Run(profile, scenario.StartDate, 42, 2);
        Assert.Equal(500, result.DaysPerCycle);
        Assert.False(result.Converged);
        Assert.Throws<InvalidDataException>(() => PackExporter.ExportWarmed(project, _temp.FullName, scenario.Id, result));
        Assert.Throws<OperationCanceledException>(() => ClimateSpinUp.Run(profile, scenario.StartDate, 42, 12, new(true)));
    }

    [Fact]
    public async Task DivideExportsReproduciblyWithDirectionalReliefAndUnassignedIsland()
    {
        var project = Divide.Create();
        var path = Path.Combine(_temp.FullName, "divide.world.json");
        project.Save(path);
        var reopened = WorldProject.Load(path);
        var pack = PackExporter.Export(reopened, _temp.FullName);
        var shipped = Path.Combine(AppContext.BaseDirectory, "Worlds", "mods", "divide");
        foreach (var file in Directory.EnumerateFiles(pack, "*", SearchOption.AllDirectories))
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(shipped, Path.GetRelativePath(pack, file))));
        var asset = WorldCatalog.ValidateStagedPack(pack, "divide");
        var map = asset.LoadEnvironment()!;
        Assert.Equal(114u, Assert.Single(map.Cells.Values.Where(c => c.Physical!.LandFractionE6 > 0 && c.Provinces.IsEmpty)).CellId);
        Assert.Single(map.Provinces);
        var edge = Assert.Single(map.Crossings, e => e.A == 84 && e.B == 85);
        Assert.Equal(1800, edge.Ascent(map.Cell(84).Physical!.ElevationM));
        Assert.Equal(0, edge.Ascent(map.Cell(85).Physical!.ElevationM));
        Assert.DoesNotContain(map.Crossings, e => e.A == 85 && e.B == 86);
        var edited = reopened.DrawRange(0, [new(0, 31), new(0, 44)], 3000, 75)
            .PaintSurface(0, [84], null, 2000);
        var manual = Assert.Single(ClimateGrid.Resolve(edited, edited.Scenarios[0])!.Crossings, e => e.A == 84 && e.B == 85);
        Assert.Equal(1000, manual.Ascent(2000));
        var reset = edited.DrawRange(0, [new(0, 31), new(0, 44)], 0, 0);
        Assert.Equal(2000, Assert.Single(ClimateGrid.Resolve(reset, reset.Scenarios[0])!.Crossings,
            e => e.A == 84 && e.B == 85).CrestM);
        var live = Reload(map, asset.StartDate, 31);
        using var builder = new PreviewBuilder();
        foreach (var days in new[] { 31, 213 })
        {
            builder.Schedule(reopened, reopened.Scenarios[0], new(42, days, true));
            PreviewResult? result = null;
            while (builder.Busy)
            {
                result = builder.Poll();
                await Task.Yield();
            }
            var preview = Assert.IsType<EnvironmentModel>(result!.Model);
            live.AdvanceTo(asset.StartDate.AddDays(days));
            var update = new SessionStreamUpdate { Weather = WeatherProjection.Project(live) };
            var bytes = WireCodec.Encode(new ServerMessages.StreamUpdatePush(update));
            var summary = Assert.IsType<ServerMessages.StreamUpdatePush>(WireCodec.DecodeServer(bytes)).Update.Weather!;
            Assert.Equal(preview.LastSettledDate, summary.Date);
            var air = summary.Grid!.Thermal!.Atmosphere!;
            Assert.Equal(preview.CrossingFlows.ToArray().Select(f => f.FromAToBPermille), air.CrossingPermille);
            Assert.Equal(preview.CrossingFlows.ToArray().Select(f => f.UpliftMm10), air.CrossingUpliftMm10);
            for (int i = 0; i < map.WeatherCells.Length; i++)
            {
                var id = map.WeatherCells[i];
                var expected = preview.Heat(id)!.Value;
                Assert.Equal(preview.Weather(id), live.Weather(id));
                Assert.Equal(preview.Weather(id).SnowpackMm10, air.SnowpackMm10[i]);
                Assert.Equal(expected.Air, new AirReading(air.EastMs10[i], air.NorthMs10[i], air.PressureHpa10[i], air.UpliftMm10[i]));
                Assert.Equal(expected.Water, live.Heat(id)!.Value.Water);
            }
            foreach (var s in summary.Stations)
            {
                var water = preview.Heat(s.CellId)!.Value.Water;
                Assert.Equal(water.ClosingLandMm10, s.Water!.ClosingLandMm10);
                Assert.Equal(water.MarineEvaporationMm10, s.Water.MarineEvaporationMm10);
            }
        }
        Assert.NotEqual(live.Weather(81), live.Weather(85));
    }

    [Fact]
    public void WorldMaterialIsSharedButOnlyPaintedScenariosUseItAfterExport()
    {
        var world = WorldProject.CreatePlanetary("biomes", columns: 8)
            .Paint(ClimateGrid.Outline([new(-60, -5), new(15, -5), new(15, 55), new(-60, 55)]), 1)
            .CloneScenario(0, "control");
        var material = SurfaceMaterial.EarthLike[0] with
        {
            Id = "white.sand", LabelKey = "material.white.sand", Albedo = 0.8, SoilCapacityMm = 45,
            HeatCapacityJm2K = 4_000_000, RootAccessFactor = 0.1, EvaporationFactor = 0.25, WindDrag = 0.2,
        };
        var edits = new WorldEdits(world);
        edits.Apply(world.AddMaterial(material));
        Assert.True(edits.Undo());
        Assert.Throws<InvalidDataException>(() => edits.Current.PaintSurface(0, [11], material.Id, null));
        Assert.True(edits.Redo());
        edits.Apply(edits.Current.PaintSurface(0, [11], material.Id, null));
        var path = Path.Combine(_temp.FullName, "biomes.world.json");
        edits.Current.Save(path);
        var reopened = WorldProject.Load(path);
        var pack = PackExporter.Export(reopened, _temp.FullName);
        foreach (var scenario in reopened.Scenarios)
        {
            var asset = WorldCatalog.ValidateStagedPack(pack, scenario.Id);
            Assert.Contains(material, asset.ReadEnvironment()!.Materials);
            var map = asset.LoadEnvironment()!;
            var expected = scenario.Id == "control" ? SurfaceMaterial.EarthLike[0] : material;
            Assert.Equal(expected.Id, map.Cell(12).Physical!.MaterialId);
            var model = new EnvironmentModel(map, scenario.StartDate, 42, detailedHeat: true);
            model.AdvanceTo(scenario.StartDate.AddDays(1));
            Assert.Equal(expected.HeatCapacityJm2K, model.Heat(12)!.Value.Budget!.Value.CapacityJm2K, 5);
        }
    }

    [Fact]
    public void WorldMaterialCreationRejectsInvalidOrConflictingDefinitionsBeforeEditing()
    {
        var material = SurfaceMaterial.EarthLike[0] with { Id = "forest" };
        var world = WorldProject.CreatePlanetary("first", columns: 8).CloneScenario(0, "second");
        Assert.Throws<InvalidDataException>(() => WorldProject.Create("legacy").AddMaterial(material));
        Assert.Throws<InvalidDataException>(() => world.AddMaterial(SurfaceMaterial.EarthLike[1]));
        Assert.Throws<InvalidDataException>(() => world.AddMaterial(material with { Id = "bad id" }));
        Assert.Throws<InvalidDataException>(() => world.AddMaterial(material with { WindDrag = double.NaN }));
        Assert.Throws<InvalidDataException>(() => world.AddMaterial(material with { HeatCapacityJm2K = 1000 }));
        var second = world.Scenarios[1];
        var conflict = world.SetScenario(1, second with { Environment = second.Environment!.AddLandMaterials([material]) });
        Assert.Throws<InvalidDataException>(() => conflict.AddMaterial(material));
        Assert.DoesNotContain(material, conflict.Scenarios[0].Environment!.Materials);
        var edits = new WorldEdits(world);
        edits.SetDisplay(new(new(LayerKind.Climate, second.Id), Locked: true));
        Assert.Throws<InvalidDataException>(() => edits.Current.AddMaterial(material));
    }

    [Fact]
    public void ActivePackMaterialsParticipateInValidationAndTheContentHash()
    {
        var project = WorldProject.CreatePlanetary("materials", columns: 8)
            .Paint(ClimateGrid.Brush(20, 20, 10), 1);
        var pack = PackExporter.Export(project, _temp.FullName);
        var before = WorldCatalog.ValidateStagedPack(pack, project.Id);
        var hash = WorldCatalog.ComputeContentHash(before);
        var path = Path.Combine(pack, "materials.json");
        var forest = SurfaceMaterial.EarthLike[0] with { Id = "mod.forest" };
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { forest }, JsonSerializerOptions.Web));
        var after = WorldCatalog.ValidateStagedPack(pack, project.Id);
        Assert.NotEqual(hash, WorldCatalog.ComputeContentHash(after));
        Assert.Contains(forest, after.ReadEnvironment()!.Materials);
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { SurfaceMaterial.EarthLike[0] }, JsonSerializerOptions.Web));
        Assert.Contains("land", Assert.Throws<InvalidDataException>(() => after.LoadEnvironment()).Message);
        File.WriteAllText(path, """[{"id":"mod.forest","unsupportedFlux":1}]""");
        Assert.Contains("unsupportedFlux", Assert.Throws<InvalidDataException>(() => after.LoadEnvironment()).Message);
    }

    [Fact]
    public void PlanetaryProfileRejectsPartialReferencesAndInvalidMaterialsAndWrapsRange()
    {
        var project = WorldProject.CreatePlanetary("seam", columns: 8)
            .DrawRange(0, [new(179, 2), new(-179, 35)], 2200, 45);
        var profile = ClimateGrid.Resolve(project, project.Scenarios[0])!;
        var edge = Assert.Single(profile.Crossings);
        Assert.Equal((9u, 16u), (edge.A, edge.B));
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with { Simulation = new() }));
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with
        {
            Normals = [ClimateGrid.Preset("zero", 0, 0)],
            Cells = profile.Cells.SetItem(0, profile.Cells[0] with { Normal = "zero" }),
        }));
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with { Materials = profile.Materials.Add(profile.Materials[0]) }));
        Assert.Throws<InvalidDataException>(() => new EnvironmentMap(profile with
        {
            Materials = profile.Materials.SetItem(0, profile.Materials[0] with { Albedo = double.NaN }),
        }));
    }

    [Fact]
    public void CrossingBrushWrapsAtDateLineAndOnlyErasesTheSelectedEdge()
    {
        var world = WorldProject.Create("ridge", columns: 8)
            .PaintWeather(0, [15], WindInput.EastEdge, 45, 1200)
            .PaintWeather(0, [15], WindInput.NorthEdge, 70, 3000);
        var path = Path.Combine(_temp.FullName, "ridge.json");
        world.Save(path);
        var reopened = WorldProject.Load(path);
        Assert.Contains(new AirCrossing(16, 9, 45, 1200), reopened.Scenarios[0].Environment!.Crossings);
        var erased = reopened.PaintWeather(0, [15], WindInput.EastEdge, 0, 0);
        Assert.Equal(new AirCrossing(16, 8, 70, 3000), Assert.Single(erased.Scenarios[0].Environment!.Crossings));
    }

    [Fact]
    public void BrowserRescansAndCopiesDoNotRequireAddOns()
    {
        var root = _temp.FullName;
        Write("packs/core/pack.json", """{"id":"core","version":"1.0"}""");
        Write("packs/core/rules.json", """{"startDate":"2000-01-01","annualGrowthRateE6":0,"monthlyProductionE2":0,"initialTreasuryE2":0}""");
        Write("packs/first/pack.json", """{"id":"first","version":"1.0","playable":true}""");
        Write("packs/first/universe.json", """{"home":"globe","bodies":["globe"]}""");
        Write("packs/first/bodies/globe/body.json", """{"name":"Globe","radiusKm":6371,"provinces":"map.geojson"}""");
        var map = WorldCatalog.Find("grid4")!.MapPath;
        Write("packs/first/bodies/globe/map.geojson", File.ReadAllText(map));
        Write("packs/first/bodies/globe/provinces.json", File.ReadAllText(Path.ChangeExtension(map, ".json")));
        Write("packs/first/countries/ALP.json", """{"name":"Alpha","capital":1,"treasuryE2":5}""");
        Write("packs/first/countries/BET.json", """{"name":"Beta","capital":3}""");
        Write("packs/first/ownership.json", """{"1":"ALP","3":"BET"}""");
        Directory.CreateDirectory(Path.Combine(root, "packs", "stale", "countries"));
        Assert.Empty(Assert.Single(WorldCatalog.Browse(root)).AddOns);
        Write("mods/season/pack.json", """{"id":"season","version":"1.0","targets":["first"]}""");
        Assert.Equal("first", Assert.Single(WorldCatalog.Browse(root)).WorldId);
        var asset = new GameCatalog(root).Find("first", ["season"])!;
        var copy = WorldProject.Fork(asset, "second");
        Assert.Equal("first", Assert.Single(copy.Requires));
        copy = copy.SetScenario(0, copy.Scenarios[0] with { Countries = [copy.Scenarios[0].Countries[0]] });
        var exported = WorldCatalog.ValidateStagedPack(PackExporter.Export(copy, Path.Combine(root, "out"), root), "second", root);
        Assert.Equal("second", exported.WorldId);
        // The country that was removed in the editor must not come back from the pack below.
        Assert.Equal(("ALP", 5L), (Assert.Single(exported.Countries).Tag, exported.Countries[0].TreasuryE2!.Value));
        Write("packs/stale/countries/ALP.json", "{}");
        Assert.Equal("first", Assert.Single(WorldCatalog.Browse(root)).WorldId); // a broken pack does not hide the others

        void Write(string file, string contents)
        {
            var path = Path.Combine(root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, contents);
        }
    }

    [Fact]
    public void TwoStatesWithTheSameIdAreCaught()
    {
        var path = Path.Combine(_temp.FullName, "twice.world.json");
        var project = WorldProject.Create("twice", columns: 0).AddState("Second", 7);
        (project with { States = [project.States[0], project.States[1] with { Id = 1 }] }).Save(path);
        Assert.Contains("state ID 1 is used by Island and Second", Assert.Throws<InvalidDataException>(() => WorldProject.Load(path)).Message);
    }

    [Fact]
    public void MalformedMapReportsTheSourceInsteadOfCrashingDuringCopy()
    {
        var path = Path.Combine(_temp.FullName, "invalid.geojson");
        File.WriteAllText(path, """{"features":[{"properties":{}}]}""");
        var asset = WorldCatalog.Find("grid4")! with { MapPath = path };
        var error = Assert.Throws<InvalidDataException>(() => WorldProject.Fork(asset, "copy"));
        Assert.Contains(path, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BrowseFindsProjectsAndAutosavesAndCopiesCannotOverwriteEither()
    {
        var path = Path.Combine(_temp.FullName, "original.world.json");
        var backup = Path.Combine(_temp.FullName, "unsaved.world.json");
        var folder = _temp.CreateSubdirectory("nested");
        var original = WorldProject.Create("original", columns: 0);
        original.Save(path);
        original.Save(backup + ".autosave");
        File.WriteAllText(Path.Combine(_temp.FullName, "scenario.json"), "{}");
        var entries = WorldProject.Browse(_temp);
        Assert.Equal([_temp.Parent!.FullName, path, backup + ".autosave", folder.FullName], entries.Select(e => e.FullName));
        var copy = WorldProject.Create("copy", columns: 0);
        Assert.Throws<IOException>(() => copy.SaveCopy(path));
        Assert.Throws<IOException>(() => copy.SaveCopy(backup));
        Assert.False(File.Exists(backup));
        Assert.Equal("original", WorldProject.Load(path).Id);
        Assert.Equal("original", WorldProject.Load(backup + ".autosave").Id);
    }

    [Fact]
    public void ScenarioDeletionRespectsLocksAndRestoresItsLayersOnUndo()
    {
        var project = WorldProject.Create("first", columns: 8).CloneScenario(0, "second");
        var edits = new WorldEdits(project);
        var weather = new EditLayer(LayerKind.Weather, "first");
        edits.SetDisplay(new(weather, Locked: true));
        Assert.Throws<InvalidDataException>(() => edits.Apply(edits.Current.DeleteScenario(0)));
        edits.SetDisplay(new(weather, Opacity: 50));
        edits.Apply(edits.Current.DeleteScenario(0));
        Assert.Equal("second", Assert.Single(edits.Current.Scenarios).Id);
        Assert.Empty(edits.Current.Layers);
        Assert.Throws<InvalidDataException>(() => edits.Current.DeleteScenario(0));
        var land = new EditLayer(LayerKind.Land);
        edits.SetDisplay(new(land, Opacity: 75));
        Assert.True(edits.Undo());
        Assert.Equal(50, edits.Current.Display(weather).Opacity);
        Assert.Equal(75, edits.Current.Display(land).Opacity);
        Assert.True(edits.Redo());
        var path = Path.Combine(_temp.FullName, "first.world.json");
        edits.Current.Save(path);
        var reopened = WorldProject.Load(path);
        Assert.Equal("second", Assert.Single(reopened.Scenarios).Id);
        Assert.Equal(land, Assert.Single(reopened.Layers).Layer);
    }

    [Fact]
    public void ProjectDeletionIsRecoverableAndProtectsOpenProjectsAndBackups()
    {
        var open = Path.Combine(_temp.FullName, "active.world.json");
        var path = Path.Combine(_temp.FullName, "copy.world.json");
        WorldProject.Create("active", columns: 0).Save(open);
        WorldProject.Create("copy", columns: 0).Save(path);
        WorldProject.Create("backup", columns: 0).Save(path + ".autosave");
        Assert.Throws<InvalidDataException>(() => WorldProject.DeleteProject(open, open));
        Assert.Throws<InvalidDataException>(() => WorldProject.DeleteProject(path + ".autosave", open));
        WorldProject.DeleteProject(path, open);
        Assert.DoesNotContain(WorldProject.Browse(_temp), entry => entry.FullName == path);
        Assert.Equal("backup", WorldProject.Load(path + ".autosave").Id);
        WorldProject.Create("replacement", columns: 0).Save(path);
        Assert.Throws<IOException>(() => WorldProject.DeleteProject(path, open));
        Assert.Equal("copy", WorldProject.Load(path + ".deleted").Id);
        Assert.Equal("replacement", WorldProject.Load(path).Id);
    }

    [Fact]
    public void DeleteAutosaveProtectsMainProjectAndEarlierRecoveryCopies()
    {
        var path = Path.Combine(_temp.FullName, "main.world.json");
        var backup = path + ".autosave";
        WorldProject.Create("main", columns: 0).Save(path);
        WorldProject.Create("unsaved", columns: 0).Save(backup);
        Assert.Throws<InvalidDataException>(() => WorldProject.DeleteAutosave(path, backup));
        Assert.Throws<InvalidDataException>(() => WorldProject.DeleteAutosave(backup, backup));
        WorldProject.DeleteAutosave(backup, path);
        Assert.Equal(path, Assert.Single(WorldProject.Browse(_temp).OfType<FileInfo>()).FullName);
        File.WriteAllText(backup, "truncated");
        WorldProject.DeleteAutosave(backup, path);
        Assert.False(File.Exists(backup));
        Assert.Equal("unsaved", WorldProject.Load(backup + ".deleted").Id);
        Assert.Equal("main", WorldProject.Load(path).Id);
    }

    [Fact]
    public void LoadRejectsAmbiguousOwnershipAndMissingClimatePresetsBeforeRendering()
    {
        var path = Path.Combine(_temp.FullName, "broken.world.json");
        var project = WorldProject.Create("broken", columns: 8);
        var scenario = project.Scenarios[0];
        project.SetScenario(0, scenario with { Countries = scenario.Countries.Add(new("BET", "Beta", 1, [1])) }).Save(path);
        Assert.Throws<InvalidDataException>(() => WorldProject.Load(path));
        var profile = scenario.Environment!;
        project.SetScenario(0, scenario with { Environment = profile with { Normals = profile.Normals.RemoveAt(0) } }).Save(path);
        Assert.Throws<InvalidDataException>(() => WorldProject.Load(path));
    }

    [Fact]
    public void ClonedScenariosKeepIndependentWeatherAndOwnershipAfterReload()
    {
        var project = WorldProject.Fork("grid4", "first").ReplaceGrid(0, 8);
        Assert.Throws<InvalidDataException>(() => project.CloneScenario(0, "FIRST"));
        var edits = new WorldEdits(project);
        edits.Apply(project.CloneScenario(0, "second"));
        Assert.True(edits.Undo());
        Assert.Single(edits.Current.Scenarios);
        Assert.True(edits.Redo());
        var path = Path.Combine(_temp.FullName, "shared.world.json");
        edits.Current.Assign(1, 2, 1, false).ToggleStation(1, 2).SaveCopy(path);
        var reopened = WorldProject.Load(path);
        var first = reopened.Scenarios[0];
        var second = reopened.Scenarios[1];
        Assert.Contains(2u, first.Countries[0].Owns);
        Assert.Contains(2u, second.Countries[1].Owns);
        Assert.Empty(first.Environment!.Stations);
        Assert.Contains(2u, second.Environment!.Stations);
        Assert.Equal(second.Id, second.Environment.WorldId);
        Assert.Equal(first.StartDate, second.StartDate);
    }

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
        var result = WorldCatalog.LoadWorld(asset);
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
        var data = WorldCatalog.LoadWorld(asset);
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
        var data = WorldCatalog.LoadWorld(asset);
        Assert.Equal(180_000_000, Math.Abs(data.Provinces[0].CentroidLonE6));
        var map = asset.LoadEnvironment()!;
        Assert.Equal(24, map.Provinces[2].Length);
        Assert.All(map.Provinces[1], link => Assert.True(Math.Abs(map.Cells[link.CellId].LongitudeE6) > 170_000_000));
    }

    [Fact]
    public async Task PredefinedWeatherPreservesPaintedLayersAcrossPreviewAndExport()
    {
        var project = WorldProject.Create("presets", columns: 8).Paint(ClimateGrid.Brush(30, 20, 12), 1)
            .PaintClimate(0, [12], 1).PaintWeather(0, [12], WindInput.RainShadow)
            .PaintWeather(0, [12], WindInput.EastEdge).ToggleStation(0, 13);
        var scenario = project.Scenarios[0];
        var effect = new PeriodicCurve
        {
            Id = "ice", LabelKey = "environment.glacial", Version = 1, BodyId = 0, Cadence = "yearly",
            InitialPhaseYears = 1, ReferencePhaseYears = 0, PeriodYears = 2,
            Knots = [new(0, 0), new(1, -2000), new(2, 0)], CellIds = [13],
        };
        var dual = scenario.Environment! with { Simulation = new() { PhysicsFirst = true }, Layers = [effect] };
        var edits = new WorldEdits(project.SetScenario(0, scenario with { Environment = dual }));
        edits.Apply(edits.Current.UsePredefinedWeather(0));
        Assert.True(edits.Undo());
        Assert.Same(dual, edits.Current.Scenarios[0].Environment);
        Assert.True(edits.Redo());

        var path = Path.Combine(_temp.FullName, "presets.world.json");
        edits.Current.Save(path);
        var reopened = WorldProject.Load(path);
        using var builder = new PreviewBuilder();
        builder.Schedule(reopened, reopened.Scenarios[0], new(7, 31, true));
        PreviewResult? result = null;
        while (builder.Busy)
        {
            result = builder.Poll();
            await Task.Yield();
        }
        var preview = Assert.IsType<EnvironmentModel>(result!.Model);
        Assert.False(preview.HasComparison);
        Assert.Throws<InvalidOperationException>(preview.EnableMoistureTracking);
        Assert.Equal(-2000, preview.Inspect(13).Applied.ShiftMC);
        Assert.Equal(0, preview.Inspect(14).Applied.ShiftMC);

        var pack = PackExporter.Export(reopened, _temp.FullName);
        var map = WorldCatalog.ValidateStagedPack(pack, reopened.Id).LoadEnvironment()!;
        Assert.True(map.Simulation.ClimateBaseline);
        Assert.False(map.Simulation.PhysicsFirst);
        Assert.Equal("Hot desert", map.Cell(13).Normal);
        Assert.Equal(85, map.Cell(13).RidgeBlockPercent);
        Assert.Equal(13u, Assert.Single(map.Stations));
        Assert.Equal(Assert.Single(dual.Crossings), Assert.Single(map.Crossings));
        var campaign = new EnvironmentModel(map, scenario.StartDate, 7);
        campaign.AdvanceTo(preview.LastSettledDate);
        Assert.Equal(map.WeatherCells.Select(preview.Weather), map.WeatherCells.Select(campaign.Weather));
    }

    [Fact]
    public void PredefinedSwitchRespectsClimateLocksAndRejectsPlanetaryGrids()
    {
        var project = WorldProject.Create("locked", columns: 8);
        var scenario = project.Scenarios[0];
        var physics = scenario.Environment! with { Simulation = new() { ClimateBaseline = false, PhysicsFirst = true } };
        var edits = new WorldEdits(project.SetScenario(0, scenario with { Environment = physics }));
        var predefined = edits.Current.UsePredefinedWeather(0);
        edits.SetDisplay(new(new(LayerKind.Climate, scenario.Id), Locked: true));
        Assert.Throws<InvalidDataException>(() => edits.Apply(predefined));
        Assert.Throws<InvalidDataException>(() => WorldProject.CreatePlanetary("planet").UsePredefinedWeather(0));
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

    [Fact]
    public void ReportCellsToggleIndependentlyOfWeatherAndSurviveUndoAndSave()
    {
        var world = WorldProject.Create("reports", 6371, 12);
        var profile = world.Scenarios[0].Environment!;
        var id = profile.Cells.First(c => !profile.Stations.Contains(c.CellId)).CellId;
        var edits = new WorldEdits(world);
        edits.Apply(world.ToggleStation(0, id));
        var marked = edits.Current.Scenarios[0].Environment!;
        Assert.Contains(id, marked.Stations);
        Assert.Equal(profile, marked with { Stations = profile.Stations });
        edits.Apply(edits.Current.ToggleStation(0, id));
        Assert.DoesNotContain(id, edits.Current.Scenarios[0].Environment!.Stations);
        Assert.True(edits.Undo());
        var path = Path.Combine(_temp.FullName, "reports.world.json");
        edits.Current.Save(path);
        Assert.Contains(id, WorldProject.Load(path).Scenarios[0].Environment!.Stations);
    }

    [Fact]
    public void LayerSettingsAreLocalAndRejectedHistoryIsAtomic()
    {
        var original = WorldProject.Fork("grid4", "locks").ReplaceGrid(0, 12);
        var edits = new WorldEdits(original);
        var stations = new EditLayer(LayerKind.Stations, "locks");
        edits.Apply(original.ReplaceGrid(0, 24));
        edits.SetDisplay(new(stations, Locked: true, Opacity: 50));
        var locked = edits.Current;
        Assert.Throws<InvalidDataException>(() => edits.Undo());
        Assert.Throws<InvalidDataException>(() => locked.ReplaceGrid(0, 12));
        Assert.Same(locked, edits.Current);
        Assert.Equal(1, edits.Revision);
        edits.SetDisplay(new(stations, Visible: false));
        Assert.Throws<InvalidDataException>(() => edits.Undo());
        edits.SetDisplay(new(stations, Opacity: 75));
        Assert.True(edits.Undo());
        Assert.Equal(75, edits.Current.Display(stations).Opacity);
        edits.SetDisplay(new(stations, Locked: true));
        Assert.Throws<InvalidDataException>(() => edits.Redo());
        var path = Path.Combine(_temp.FullName, "settings.json");
        edits.Current.Save(path);
        var reopened = WorldProject.Load(path);
        Assert.True(reopened.Display(stations).Locked);
        var first = PackExporter.Export(original, _temp.FullName);
        var second = PackExporter.Export(reopened, Path.Combine(_temp.FullName, "settings"));
        foreach (var file in Directory.EnumerateFiles(first, "*", SearchOption.AllDirectories))
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(second, Path.GetRelativePath(first, file))));
    }

    [Fact]
    public void SharedVertexAndJunctionKeepLandAndLoaderAdjacency()
    {
        var initial = WorldProject.Fork("grid4", "borders");
        var edits = new WorldEdits(initial);
        edits.SetDisplay(new(new(LayerKind.Land), Locked: true));
        var index = new VertexIndex(initial);
        void Move(double x, double y, double lon, double lat)
        {
            index.Refresh(edits.Current, edits.LastChange);
            edits.Apply(index.Edit(edits.Current, index.Select(new(x, y)), new(lon, lat)));
        }
        Move(1, 1.5, 1, 1.5);
        var inserted = edits.Current;
        Move(1, 1.5, 1.2, 1.6);
        Assert.Equal(2, edits.LastChange!.Geometry.Length);
        Assert.True(edits.Undo());
        Assert.Equal(inserted, edits.Current);
        Assert.True(edits.Redo());
        Move(1, 1, 0.9, 0.8);
        Assert.Equal(4, edits.LastChange!.Geometry.Length);
        var before = edits.Current;
        Assert.Throws<InvalidDataException>(() => Move(1, 2, 1, 2.2));
        Assert.Same(before, edits.Current);
        Assert.Equal(4, before.States.Sum(s => s.Shape!.Area), 9);
        var world = WorldCatalog.LoadWorld(WorldCatalog.ValidateStagedPack(
            PackExporter.Export(before, _temp.FullName), before.Id));
        var original = StaticWorld.Load("grid4");
        foreach (var state in world.Provinces)
            Assert.Equal<ProvinceId>(original.Adjacency.NeighborsOf(state.ProvinceId), world.Adjacency.NeighborsOf(state.ProvinceId));
    }

    [Fact]
    public void UnequalSegmentsAreSplitAtTheThreeStateJunction()
    {
        var project = WorldProject.Fork("grid4", "tee");
        var states = project.States;
        var left = ClimateGrid.Outline([new(0, 0), new(1, 0), new(1, 2), new(0, 2)]);
        project = project with { States = [states[0] with { Shape = left }, states[1], states[3]] };
        var index = new VertexIndex(project);
        var tee = index.Select(new(1, 1));
        Assert.False(tee.Coastal);
        var next = index.Edit(project, tee, new(0.8, 1.2));
        Assert.All(next.States, s => Assert.Contains(s.Shape!.Coordinates, v => v.Equals2D(new(0.8, 1.2))));
        Assert.Equal(4, next.States.Sum(s => s.Shape!.Area), 9);
        Assert.Throws<InvalidDataException>(() => index.Edit(project, tee, new(3, 1)));
    }

    [Fact]
    public void HolesIslandsAndPairedSeamVerticesStayValid()
    {
        var project = WorldProject.Create("lake")
            .Paint(ClimateGrid.Outline([new(170, 0), new(-170, 0), new(-170, 8), new(170, 8)]), 1)
            .Paint(ClimateGrid.Outline([new(172, 2), new(175, 2), new(175, 5), new(172, 5)]), null);
        var index = new VertexIndex(project);
        var lake = index.Select(new(172, 2));
        Assert.All(lake.Segments, s => Assert.Equal(0, s.Ring.Hole));
        Assert.Throws<InvalidDataException>(() => index.Edit(project, lake, new(165, 0)));
        project = index.Edit(project, lake, null);
        index = new(project);
        var seam = index.Select(new(180, 8));
        project = index.Edit(project, seam, new(180, 9));
        var result = project.States[0].Shape!;
        Assert.True(result.IsValid);
        Assert.Contains(result.Coordinates, c => c.Equals2D(new(180, 9)));
        Assert.Contains(result.Coordinates, c => c.Equals2D(new(-180, 9)));
        index.Refresh(project);
        var across = index.Edit(project, index.Select(new(180, 9)), new(-179, 10)).States[0].Shape!;
        Assert.True(across.IsValid);
        Assert.All(across.Coordinates, c => Assert.InRange(c.X, -180, 180));
        Assert.Contains(across.Coordinates, c => c.Equals2D(new(-179, 10)));
    }

    [Fact]
    public void LockedRegionAndOtherScenarioOwnershipBlockIndirectEdits()
    {
        var project = WorldProject.Create("primary", columns: 8).Paint(ClimateGrid.Brush(0, 0, 2), 1);
        var scenario = project.Scenarios[0];
        var profile = scenario.Environment! with { Layers = [new PeriodicCurve
        {
            Id = "ice", Region = "Oceanic", LabelKey = "ice", Version = 1, BodyId = 0, Cadence = "yearly",
            InitialPhaseYears = 1, ReferencePhaseYears = 0, PeriodYears = 2, Knots = [new(0, 0), new(2, 0)],
        }] };
        var edits = new WorldEdits(project with { Scenarios = [scenario with { Environment = profile }, scenario with { Id = "other" }] });
        edits.SetDisplay(new(new(LayerKind.Ownership, "other"), Locked: true));
        edits.SetDisplay(new(new(LayerKind.Effect, "primary", "ice"), Locked: true));
        var locked = edits.Current;
        Assert.Throws<InvalidDataException>(() => edits.Apply(locked.PaintClimate(0, [0], 1)));
        Assert.Throws<InvalidDataException>(() => edits.Apply(locked.Paint(ClimateGrid.Brush(0, 0, 3), null)));
        Assert.Same(locked, edits.Current);
        Assert.False(edits.Undo());
    }

    [Fact]
    public void SharedLayoutReusesIntersectionsWithoutSharingWeatherOrResettingOtherScenarios()
    {
        var project = WorldProject.Create("south", columns: 18).Paint(ClimateGrid.Brush(45, -25, 9), 1);
        var scenario = project.Scenarios[0];
        var second = scenario with { Id = "north", Environment = scenario.Environment! with { WorldId = "north" } };
        var edits = new WorldEdits(project with { Scenarios = [scenario, second] });
        var cache = new GridCache();
        var original = cache.Resolve(edits.Current, scenario)!;
        edits.Apply(edits.Current.PaintWeather(1, [0], WindInput.Monsoon));
        var other = cache.Resolve(edits.Current, edits.Current.Scenarios[1], edits.LastChange)!;
        Assert.Equal(0, cache.RebuiltCells);
        Assert.Equal(0, cache.ProjectedStates);
        Assert.True(other.Cells[0].Monsoon);
        Assert.False(original.Cells[0].Monsoon);
        Assert.Same(original.Cells[1], other.Cells[1]);
        edits.SetDisplay(new(new(LayerKind.Stations, "south"), Locked: true));
        edits.Apply(edits.Current.ReplaceGrid(1, 12));
        var unchanged = cache.Resolve(edits.Current, edits.Current.Scenarios[0], edits.LastChange)!;
        Assert.Equal(0, cache.RebuiltCells);
        Assert.False(unchanged.Cells[0].Monsoon);
        Assert.Same(original.Cells[1], unchanged.Cells[1]);
    }

    [Fact]
    public void IncrementalCellsMatchCleanBuildAfterRemovalUndoAndReopen()
    {
        var project = WorldProject.Create("island", columns: 36).Paint(ClimateGrid.Brush(180, -25, 12), 1)
            .AddState("Far", 10).Paint(ClimateGrid.Brush(130, -25, 8), 2);
        var cache = new GridCache();
        var edits = new WorldEdits(project);
        void Compare(WorldProject p)
        {
            var scenario = p.Scenarios[0];
            var full = ClimateGrid.Resolve(p, scenario)!;
            var local = cache.Resolve(p, scenario)!;
            for (var i = 0; i < full.Cells.Length; i++)
            {
                Assert.Equal(full.Cells[i].Provinces.AsSpan(), local.Cells[i].Provinces.AsSpan());
                Assert.Equal(full.Cells[i] with { Provinces = local.Cells[i].Provinces }, local.Cells[i]);
            }
            var a = new EnvironmentModel(new EnvironmentMap(full), scenario.StartDate, 7);
            var b = new EnvironmentModel(new EnvironmentMap(local), scenario.StartDate, 7);
            a.AdvanceTo(scenario.StartDate.AddDays(4));
            b.AdvanceTo(scenario.StartDate.AddDays(4));
            foreach (var cell in full.Cells) Assert.Equal(a.Weather(cell.CellId), b.Weather(cell.CellId));
        }
        Compare(project);
        edits.Apply(project.Paint(ClimateGrid.Brush(180, -25, 6), null));
        Compare(edits.Current);
        Assert.Equal(1, cache.ProjectedStates);
        Assert.InRange(cache.RebuiltCells, 1, 16);
        Assert.True(edits.Undo());
        Compare(edits.Current);
        Assert.True(edits.Redo());
        Compare(edits.Current);
        var path = Path.Combine(_temp.FullName, "incremental.json");
        edits.Current.Save(path);
        Compare(WorldProject.Load(path));
        Compare(edits.Current with { RadiusKm = 8000 });
        Assert.Equal(project.Scenarios[0].Environment!.Cells.Length, cache.RebuiltCells);
    }

    [Fact]
    public async Task SupersededPreviewCannotPublishAnOldResult()
    {
        using var builder = new PreviewBuilder();
        var project = WorldProject.Create("async", columns: 12).Paint(ClimateGrid.Brush(10, 10, 6), 1);
        var scenario = project.Scenarios[0];
        builder.Schedule(project, scenario, new(1, 100, true));
        Assert.Null(builder.Poll());
        builder.Schedule(project, scenario, new(2, 3, false));
        PreviewResult? latest = null;
        while (builder.Busy)
        {
            if (builder.Poll() is { } result)
            {
                Assert.Null(latest);
                latest = result;
            }
            await Task.Yield();
        }
        Assert.Equal(scenario.StartDate.AddDays(3), latest!.Model!.LastSettledDate);
    }
}
