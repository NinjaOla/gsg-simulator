using SimEngine.Game.Components;
using SimEngine.Game.Packs;
using SimEngine.Game.Population;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.State.Loading;
using SimEngine.State.Movement;

namespace SimEngine.Game.Seeding;

/// <summary>
/// Seeds game-layer state (country, population, economy) onto a world that
/// has already been loaded into a <see cref="SimulationState"/> by the engine's
/// geo-JSON loader.
/// </summary>
public static class GameWorldSeeder
{
    public static void Seed(SimulationState state, WorldLoadResult world, WorldAssetInfo asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        Seed(state, world, asset.Countries, asset.Content.Rules);
        if (asset.AgeProfilesPath != null)
            DemographicState.Initialize(state, asset);
        if (!asset.GroundUnits || asset.Content.Countries.Values.All(c => c.GuardSettlement == null)) return;
        var places = asset.ReadSettlements().ToDictionary(p => p.Id);
        using var provinces = File.OpenRead(asset.MapPath);
        var map = asset.LoadGround(provinces) ?? throw new InvalidDataException("Garrisons need a ground map.");
        foreach (var (country, tag) in state.Entities.Query<CountryComponent>().ToArray())
        {
            if (asset.Content.Countries[tag.Tag].GuardSettlement is not { } id) continue;
            if (!places.TryGetValue(id, out var place)) throw new InvalidDataException($"Missing garrison settlement '{id}'.");
            var point = new GroundPoint(place.Longitude, place.Latitude);
            if (!map.CanStand(point) || !map.ProvincesAt(point).Any(p => state.Relationships.Contains(country, RelationshipLabel.Owns, p.AsEntity())))
                throw new InvalidDataException($"Garrison '{id}' must be on owned passable land.");
            state.Entities.Attach(state.Entities.Create(), new GroundUnit(country, point, []));
        }
    }

    internal static void Seed(SimulationState state, WorldLoadResult world, IReadOnlyList<CountryDefinition> definitions, GameRules setup)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(world);
        if (definitions.Count == 0)
        {
            throw new InvalidDataException("A game needs at least one country.");
        }

        foreach (var seed in world.Provinces)
        {
            var provinceEntityId = seed.ProvinceId.AsEntity();
            if (!state.Entities.Exists(provinceEntityId))
            {
                throw new InvalidDataException(
                    $"Province {seed.ProvinceId} from world seed did not exist in SimulationState.");
            }

            SeedProvince(state, provinceEntityId, seed.InitialPopulation, setup);
        }

        SeedCountries(state, definitions, setup);
    }

    private static void SeedProvince(SimulationState state, EntityId id, long population, GameRules setup)
    {
        state.Entities.Attach(id, new PopulationComponent(population, setup.AnnualGrowthRateE6));
        state.Entities.Attach(id, new EconomyComponent(setup.MonthlyProductionE2));
    }

    private static EntityId CreateCountry(SimulationState state, CountryDefinition definition, GameRules setup)
    {
        var country = state.Entities.Create();
        state.Entities.Attach(country, new CountryComponent(definition.Tag, definition.DisplayName));
        state.Entities.Attach(country, new ControllableComponent());
        state.Entities.Attach(country, new TreasuryComponent(definition.TreasuryE2 ?? setup.InitialTreasuryE2));
        return country;
    }

    private static void SeedCountries(SimulationState state, IReadOnlyList<CountryDefinition> definitions, GameRules setup)
    {
        var provinceEntityIds = state.Entities.Query<ProvinceComponent>()
            .Select(static x => x.Id)
            .ToHashSet();
        var ownedByCountry = new Dictionary<ProvinceId, string>();

        foreach (var def in definitions)
        {
            if (string.IsNullOrWhiteSpace(def.Tag))
            {
                throw new InvalidDataException("Country definition had an empty tag.");
            }

            if (string.IsNullOrWhiteSpace(def.DisplayName))
            {
                throw new InvalidDataException($"Country '{def.Tag}' had an empty display name.");
            }

            if (def.CapitalProvinceId == ProvinceId.None)
            {
                throw new InvalidDataException($"Country '{def.Tag}' is missing required capital province id.");
            }

            if (def.OwnedProvinceIds.Count == 0)
            {
                throw new InvalidDataException($"Country '{def.Tag}' must own at least one province.");
            }

            if (!def.OwnedProvinceIds.Contains(def.CapitalProvinceId))
            {
                throw new InvalidDataException(
                    $"Country '{def.Tag}' capital {def.CapitalProvinceId} must be listed in owns[].");
            }

            var country = CreateCountry(state, def, setup);

            foreach (var provinceId in def.OwnedProvinceIds)
            {
                var provinceEntity = provinceId.AsEntity();
                if (!provinceEntityIds.Contains(provinceEntity))
                {
                    throw new InvalidDataException(
                        $"Country '{def.Tag}' references unknown province {provinceId}.");
                }

                if (ownedByCountry.TryGetValue(provinceId, out var previousOwnerTag))
                {
                    throw new InvalidDataException(
                        $"Province {provinceId} is owned by both '{previousOwnerTag}' and '{def.Tag}'.");
                }

                ownedByCountry.Add(provinceId, def.Tag);
                state.Relationships.Add(country, RelationshipLabel.Owns, provinceEntity);
            }

            state.Relationships.Add(country, RelationshipLabel.HasCapital, def.CapitalProvinceId.AsEntity());
        }
    }
}
