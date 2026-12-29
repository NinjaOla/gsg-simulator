using SimEngine.Client;
using SimEngine.Contracts;
using SimEngine.Contracts.Wire;
using SimEngine.Game.Population;
using SimEngine.Game.Seeding;
using SimEngine.Game.Worlds;
using SimEngine.Server.Actors;
using SimEngine.State.Loading;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class DemographicMapTests
{
    [Fact]
    public void SplitMigrationAnnexationAndIntegrationMatchTheLocalGridAndLateSnapshots()
    {
        var asset = WorldCatalog.Find("earth-demo")!;
        var world = WorldCatalog.LoadWorld(asset);
        var state = WorldLoaders.LoadIntoState(world);
        GameWorldSeeder.Seed(state, world, asset);
        var ledger = state.GetOrCreateExtension<DemographicState>().Ledger;
        var projection = new DemographicProjection(state);
        var cache = new SessionStateCache(new SessionSnapshot { Demographics = projection.Refresh() });
        var grid = asset.ReadPopulationGrid()!;
        var map = new CampaignPopulation(grid);
        map.Update(cache.Demographics!);
        var home = ledger.Groups.Keys.Single(k => k.Province == 1062);
        var destination = ledger.Groups.Keys.First(k => k.Controller != home.Controller);
        var cells = ledger.Cells.Values.Where(c => c.Regime == home).OrderByDescending(c => c.Residents)
            .DistinctBy(c => (c.East, c.North)).Take(2).ToArray();
        var source = cells[0];
        var location = PopulationGrid.Unproject(source.East + 0.5, source.North + 0.5);
        var key = (source.East, source.North);

        string Publish()
        {
            var changes = Assert.IsType<DemographicUpdate>(projection.Refresh());
            var bytes = WireCodec.Encode(new ServerMessages.StreamUpdatePush(new SessionStreamUpdate
            {
                Sequence = cache.Sequence + 1, DemographicRevision = changes.Revision, Demographics = changes
            }));
            cache.Apply(Assert.IsType<ServerMessages.StreamUpdatePush>(WireCodec.DecodeServer(bytes)).Update);
            map.Update(cache.Demographics!);
            Assert.Equal(ledger.Groups.Values.Sum(g => g.Total), map.Counts.Values.Sum());
            Assert.Equal(ledger.Groups.Keys.Sum(r => ledger.Distribution(r).ResidentsAt(key.East, key.North)), map.Counts[key]);
            var late = new SessionStateCache(new SessionSnapshot { Demographics = projection.Snapshot });
            var fresh = new CampaignPopulation(grid);
            fresh.Update(late.Demographics!);
            var inspection = map.Inspect(location.Longitude, location.Latitude);
            Assert.Equal(inspection, fresh.Inspect(location.Longitude, location.Latitude));
            Assert.Null(projection.Refresh());
            return inspection;
        }

        ledger.ApplyTerritory(1, 1, [new(source.Id, home.Province, destination.Controller)]);
        Assert.Contains("occupied", Publish());
        ledger.MoveResidents(source.Id, cells[1].Id, 5);
        Assert.Contains("age estimate", Publish());
        Assert.Equal(grid.Cells[key] - 5, map.Counts[key]);
        ledger.ApplyTerritory(2, 2, [new(source.Id, destination.Province, destination.Controller)]);
        Assert.Contains("60 months left", Publish());
        ledger.CompleteIntegration(ledger.Cells[source.Id].Regime);
        Assert.DoesNotContain("months left", Publish());
        Assert.Equal(grid.Cells[key] - 5, map.Counts[key]);
    }
}
