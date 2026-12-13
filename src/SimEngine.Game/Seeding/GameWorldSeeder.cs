using SimEngine.Game.Components;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Components;
using SimEngine.State.Loading;

namespace SimEngine.Game.Seeding;

/// <summary>
/// Seeds game-layer state (country, population, economy) onto a world that
/// has already been loaded into a <see cref="SimulationState"/> by the engine's
/// geo-JSON loader.
/// </summary>
public static class GameWorldSeeder
{
    public static void Seed(SimulationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var setup = GameSetup.Load();
        var standalone = setup.Standalone;
        var country = CreateCountry(state, standalone.CountryTag, standalone.CountryName, setup);
        foreach (var (provinceId, _) in state.Entities.Query<ProvinceComponent>())
        {
            SeedProvince(state, provinceId, standalone.ProvincePopulation, setup);
            state.Relationships.Add(country, RelationshipLabel.Owns, provinceId);
        }
    }

    public static void Seed(SimulationState state, WorldLoadResult world, string countriesPath) =>
        Seed(state, world, countriesPath, GameSetup.Load());

    internal static void Seed(SimulationState state, WorldLoadResult world, string countriesPath, GameSetup setup)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentException.ThrowIfNullOrWhiteSpace(countriesPath);

        var definitions = CountryDefinitionsLoader.Load(countriesPath);
        if (definitions.Count == 0)
        {
            throw new InvalidDataException($"Countries file '{countriesPath}' contained no countries.");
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

    private static void SeedProvince(SimulationState state, EntityId id, long population, GameSetup setup)
    {
        state.Entities.Attach(id, new PopulationComponent(population, setup.AnnualGrowthRateE6));
        state.Entities.Attach(id, new EconomyComponent(setup.MonthlyProductionE2));
    }

    private static EntityId CreateCountry(SimulationState state, string tag, string name, GameSetup setup)
    {
        var country = state.Entities.Create();
        state.Entities.Attach(country, new CountryComponent(tag, name));
        state.Entities.Attach(country, new ControllableComponent());
        state.Entities.Attach(country, new TreasuryComponent(setup.InitialTreasuryE2));
        return country;
    }

    private static void SeedCountries(SimulationState state, IReadOnlyList<CountryDefinition> definitions, GameSetup setup)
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

            var country = CreateCountry(state, def.Tag, def.DisplayName, setup);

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
