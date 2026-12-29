using System.Collections.Immutable;
using SimEngine.Game.Components;
using SimEngine.Game.Events;
using SimEngine.Game.Packs;
using SimEngine.Game.Worlds;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.Systems;

namespace SimEngine.Game.Population;

internal sealed record AgeProfiles(int GridYear, DateOnly ReferenceDate, string Source,
    Dictionary<string, long[]> National, Dictionary<uint, long[]>? Regional = null,
    Dictionary<string, VitalRates>? Rates = null)
{
    public long[] Allocate(uint province, string country, long residents)
    {
        var weights = Regional?.GetValueOrDefault(province) ?? National.GetValueOrDefault(country);
        if (weights is not { Length: DemographicLedger.AgeCount } ||
            weights.Any(n => n < 0) || !weights.Any(n => n > 0))
            throw new InvalidDataException($"Province {province} ({country}) needs 101 non-negative age weights with a positive total.");
        return DemographicLedger.Share(weights, residents);
    }
}

internal sealed class DemographicState
{
    internal static StateKey Key { get; } = new("game/population/cohorts");
    private DemographicLedger? _ledger;
    internal ImmutableDictionary<int, ResidentCell> Baseline { get; private set; } = ImmutableDictionary<int, ResidentCell>.Empty;
    internal IReadOnlyDictionary<DemographicRegime, int> BaselineProvinces { get; private set; } =
        ImmutableDictionary<DemographicRegime, int>.Empty;
    private Dictionary<string, VitalRates> _rates = [];
    public DemographicLedger Ledger => _ledger ?? throw new InvalidDataException("Missing demographic ledger.");
    public ImmutableArray<long> Ages(uint province)
    {
        ImmutableArray<long> ages = [];
        foreach (var (regime, group) in Ledger.Groups)
        {
            if (regime.Province != province)
                continue;
            if (ages.IsEmpty)
                ages = group.Ages;
            else
                ages = [.. ages.Zip(group.Ages, (a, b) => checked(a + b))];
        }
        return ages;
    }

    public PopulationDistribution Distribution(uint province)
    {
        var parts = Ledger.Groups.Keys.Where(k => k.Province == province).Select(Ledger.Distribution).ToArray();
        return parts.Length switch { 0 => default, 1 => parts[0], _ => new(parts) };
    }

    public static void Initialize(SimulationState state, WorldAssetInfo asset, DemographicSnapshot? saved = null)
    {
        var grid = asset.ReadPopulationGrid();
        var path = asset.AgeProfilesPath!;
        var profiles = PackFiles.Read(path, LayerJson.Default.AgeProfiles);
        if (grid == null || grid.Assignments.Count == 0 || profiles.GridYear != grid.Year ||
            profiles.ReferenceDate == default || string.IsNullOrWhiteSpace(profiles.Source))
            throw new InvalidDataException($"{path}: expected dated age profiles matching an assigned population grid.");

        var countries = state.Entities.Query<CountryComponent>()
            .ToDictionary(e => e.Component.Tag, e => checked((int)e.Id.Value), StringComparer.Ordinal);
        if (profiles.Rates == null)
            throw new InvalidDataException($"{path}: missing demographic rates.");
        foreach (var country in countries.Keys)
        {
            if (!profiles.Rates.TryGetValue(country, out var rates) || rates == null)
                throw new InvalidDataException($"{path}: missing demographic rates for {country}.");
            rates.Validate(country);
        }
        var regimes = new Dictionary<uint, DemographicRegime>();
        var ages = new Dictionary<int, long[]>();
        foreach (var province in grid.Assignments.GroupBy(c => c.ProvinceId))
        {
            var id = checked((int)province.Key);
            if (!asset.Content.Owners.TryGetValue(province.Key, out var owner) || !countries.TryGetValue(owner, out var controller))
                throw new InvalidDataException($"Populated province {id} has no starting country.");
            regimes.Add(province.Key, new(id, id, controller));
            if (saved == null)
                ages.Add(id, profiles.Allocate(province.Key, owner, province.Sum(c => (long)c.Residents)));
        }
        var cells = grid.Assignments.Select(c =>
            new ResidentCell(CellId(c), regimes[c.ProvinceId], c.Residents, (int)c.EastKm, (int)c.NorthKm));
        var baseline = saved == null ? null : cells.ToImmutableDictionary(c => c.Id);
        var ledger = saved == null ? new DemographicLedger(cells, ages) :
            saved.Restore(baseline!, asset.Content.Provinces.ToHashSet(), countries.Values.ToHashSet());
        if (ledger.Cells.Count > grid.Assignments.Count)
            grid.ValidateNewSquares(ledger.Cells.Values.Where(c => c.Id < 0).Select(c => (c.East, c.North)),
                asset.PhysicalLandPath!);
        var demographics = state.GetOrCreateExtension<DemographicState>();
        demographics._ledger = ledger;
        demographics.Baseline = baseline ?? ledger.Cells;
        demographics.BaselineProvinces = regimes.Values.ToDictionary(r => r, r => r.Province);
        demographics._rates = profiles.Rates;
        var totals = ledger.Groups.GroupBy(g => (uint)g.Key.Province).ToDictionary(g => g.Key, g => g.Sum(p => p.Value.Total));
        foreach (var province in asset.Content.Provinces)
        {
            var total = totals.GetValueOrDefault(province);
            state.Entities.GetRef<PopulationComponent>(new EntityId(province)) = new(total, 0) { IsProjection = true };
        }
    }

    public void Settle(in SimulationContext ctx)
    {
        var boundary = new DateTimeOffset(ctx.TickStart.Year, ctx.TickStart.Month, 1, 0, 0, 0, ctx.TickStart.Offset);
        while (boundary.Year != ctx.TickEnd.Year || boundary.Month != ctx.TickEnd.Month)
        {
            boundary = boundary.AddMonths(1);
            var groups = Ledger.Groups.ToBuilder();
            var completed = new List<DemographicRegime>();
            foreach (var province in Ledger.Groups.Keys.GroupBy(k => k.Province).OrderBy(g => g.Key))
            {
                var id = new EntityId((uint)province.Key);
                var owner = ctx.State.Relationships.GetInbound(id, RelationshipLabel.Owns).Single();
                var tag = ctx.State.Entities.GetRef<CountryComponent>(owner).Tag;
                long total = 0, births = 0, deaths = 0;
                foreach (var regime in province.OrderBy(k => groups[k].Id))
                {
                    var group = _rates[tag].Settle(groups[regime], boundary.Month == 1, out var born, out var lost);
                    if (regime.IntakeMonth != null && regime.Controller == owner.Value)
                    {
                        group = group with { IntegratedMonths = group.IntegratedMonths + 1 };
                        if (group.IntegratedMonths == DemographicLedger.IntegrationMonths)
                            completed.Add(regime);
                    }
                    groups[regime] = group;
                    total = checked(total + group.Total);
                    births = checked(births + born);
                    deaths = checked(deaths + lost);
                }
                ref var component = ref ctx.State.Entities.GetRef<PopulationComponent>(id);
                component = component with { Population = total };
                ctx.Events.Publish(new VitalStatisticsEvent(id, births, deaths, component.Population, boundary));
                if (births != deaths)
                    ctx.Events.Publish(new PopulationChangedEvent(id, births - deaths, component.Population, boundary));
            }
            Ledger.ReplaceGroups(groups.ToImmutable());
            foreach (var regime in completed)
                Ledger.CompleteIntegration(regime);
        }
    }

    // Source corners are unique even when multiple anchors share a display square.
    internal static int CellId(PopulationAssignment cell)
    {
        if (cell.SourceEast is < 0 or > short.MaxValue || cell.SourceNorth is < 0 or > ushort.MaxValue)
            throw new InvalidDataException("Regional population cell outside the supported coordinate range.");
        return (cell.SourceEast << 16) | cell.SourceNorth;
    }
}
