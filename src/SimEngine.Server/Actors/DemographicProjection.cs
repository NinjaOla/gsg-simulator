using System.Collections.Immutable;
using SimEngine.Contracts;
using SimEngine.Game.Components;
using SimEngine.Game.Population;
using SimEngine.Ids;
using SimEngine.State;

namespace SimEngine.Server.Actors;

internal sealed class DemographicProjection(SimulationState state)
{
    private readonly DemographicState _source = state.GetOrCreateExtension<DemographicState>();
    private ImmutableDictionary<DemographicRegime, DemographicGroup>? _groups;
    private ImmutableDictionary<int, ResidentCell>? _cells;
    public DemographicUpdate? Snapshot { get; private set; }

    public DemographicUpdate? Refresh()
    {
        var ledger = _source.Ledger;
        if (ReferenceEquals(_groups, ledger.Groups) && ReferenceEquals(_cells, ledger.Cells))
            return null;

        var before = Snapshot;
        var previous = before?.Groups.ToDictionary(g => g.Id) ?? [];
        var groups = ImmutableArray.CreateBuilder<PopulationGroupState>();
        var changed = ImmutableArray.CreateBuilder<PopulationGroupState>();
        foreach (var (key, group) in ledger.Groups.OrderBy(p => p.Value.Id))
        {
            var owner = state.Relationships.GetInbound(new EntityId((uint)key.Province), RelationshipLabel.Owns).Single();
            var current = new PopulationGroupState(group.Id,
                _source.BaselineProvinces.TryGetValue(key, out var province) ? province : null, key.Province,
                state.Entities.GetRef<CountryComponent>(owner).Tag,
                state.Entities.GetRef<CountryComponent>(new EntityId((uint)key.Controller)).Tag,
                key.IntakeMonth == null ? null : DemographicLedger.IntegrationMonths - group.IntegratedMonths, group.Ages);
            groups.Add(current);
            if (!previous.Remove(group.Id, out var old) || old with { Ages = current.Ages } != current ||
                !old.Ages.AsSpan().SequenceEqual(current.Ages.AsSpan()))
                changed.Add(current);
        }

        var tiles = before?.Tiles ?? [];
        var replacements = ImmutableArray.CreateBuilder<PopulationTileUpdate>();
        if (!ReferenceEquals(_cells, ledger.Cells))
        {
            var oldTiles = tiles.ToDictionary(t => (t.East, t.North));
            tiles = ReferenceEquals(_source.Baseline, ledger.Cells) ? [] :
                [.. ledger.Cells.Values.Where(c => !_source.Baseline.TryGetValue(c.Id, out var original) || original != c)
                    .GroupBy(DemographicTile.Key).OrderBy(t => t.Key)
                    .Select(t => new PopulationTileUpdate(t.Key.East, t.Key.North,
                        [.. t.OrderBy(c => c.Id).Select(c => new PopulationOverride(c.Id,
                            ledger.Groups.GetValueOrDefault(c.Regime)?.Id ?? 0, c.Residents))]))];
            foreach (var tile in tiles)
                if (!oldTiles.Remove((tile.East, tile.North), out var old) ||
                    !old.Cells.AsSpan().SequenceEqual(tile.Cells.AsSpan()))
                    replacements.Add(tile);
            foreach (var old in oldTiles.Values)
                replacements.Add(old with { Cells = [] });
        }
        _cells = ledger.Cells;
        _groups = ledger.Groups;
        if (before != null && changed.Count == 0 && previous.Count == 0 && replacements.Count == 0)
            return null;
        Snapshot = new(0, (before?.Revision ?? 0) + 1, groups.ToImmutable(), [], tiles);
        return before == null ? Snapshot :
            new(before.Revision, Snapshot.Revision, changed.ToImmutable(), [.. previous.Keys], replacements.ToImmutable());
    }
}
