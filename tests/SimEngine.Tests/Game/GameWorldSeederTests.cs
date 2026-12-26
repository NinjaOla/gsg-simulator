using SimEngine.Game.Components;
using SimEngine.Game.Packs;
using SimEngine.Game.Seeding;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Loading;
using Xunit;

namespace SimEngine.Tests.Game;

public sealed class GameWorldSeederTests
{
    private static readonly WorldAssetInfo Grid4 = WorldCatalog.Find("grid4")!;

    [Fact]
    public void Seed_UsesRulesWithoutReplacingAuthoredPopulation()
    {
        var world = WorldCatalog.LoadWorld(Grid4);
        var state = WorldLoaders.LoadIntoState(world);
        GameWorldSeeder.Seed(state, world, [.. Grid4.Countries.Select(c => c with { TreasuryE2 = c.Tag == "BET" ? 7 : null })],
            new GameRules(new DateOnly(1900, 1, 1), 1250, 375, 50000));

        var province = new ProvinceId(1).AsEntity();
        Assert.Equal(new PopulationComponent(100_000, 1250), state.Entities.GetRef<PopulationComponent>(province));
        Assert.Equal(375, state.Entities.GetRef<EconomyComponent>(province).ProductionE2);
        Assert.All(state.Entities.Query<CountryComponent>(), country =>
            Assert.Equal(country.Component.Tag == "BET" ? 7 : 50000, state.Entities.GetRef<TreasuryComponent>(country.Id).FundsE2));
    }

    [Fact]
    public void Seed_FromWorldAndCountries_AppliesPopulationAndOwnership()
    {
        var world = WorldCatalog.LoadWorld(Grid4);
        var state = WorldLoaders.LoadIntoState(world);

        GameWorldSeeder.Seed(state, world, Grid4);

        Assert.True(state.Entities.TryGet<PopulationComponent>(new ProvinceId(1).AsEntity(), out var p1));
        Assert.True(state.Entities.TryGet<PopulationComponent>(new ProvinceId(2).AsEntity(), out var p2));
        Assert.True(state.Entities.TryGet<PopulationComponent>(new ProvinceId(3).AsEntity(), out var p3));
        Assert.True(state.Entities.TryGet<PopulationComponent>(new ProvinceId(4).AsEntity(), out var p4));
        Assert.Equal(100_000, p1.Population);
        Assert.Equal(200_000, p2.Population);
        Assert.Equal(300_000, p3.Population);
        Assert.Equal(400_000, p4.Population);

        var countries = state.Entities.Query<CountryComponent>().ToArray();
        Assert.Equal(2, countries.Length);

        var alpha = countries.Single(c => c.Component.Tag == "ALP");
        var beta = countries.Single(c => c.Component.Tag == "BET");

        Assert.Equal(
            [new ProvinceId(1).AsEntity(), new ProvinceId(2).AsEntity()],
            state.Relationships.GetOutbound(alpha.Id, RelationshipLabel.Owns).ToArray());
        Assert.Equal(
            [new ProvinceId(3).AsEntity()],
            state.Relationships.GetOutbound(beta.Id, RelationshipLabel.Owns).ToArray());

        Assert.Equal(
            [new ProvinceId(1).AsEntity()],
            state.Relationships.GetOutbound(alpha.Id, RelationshipLabel.HasCapital).ToArray());
        Assert.Equal(
            [new ProvinceId(3).AsEntity()],
            state.Relationships.GetOutbound(beta.Id, RelationshipLabel.HasCapital).ToArray());
    }
}


