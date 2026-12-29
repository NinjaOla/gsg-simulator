using System.Collections.Immutable;
using SimEngine.Contracts;

namespace SimEngine.Client;

/// <summary>One immutable campaign revision. Geography is supplied separately by the local pack.</summary>
public sealed record DemographicView
{
    public long Revision { get; private init; }
    public ImmutableDictionary<long, PopulationGroupState> Groups { get; private init; } =
        ImmutableDictionary<long, PopulationGroupState>.Empty;
    public ImmutableDictionary<(int East, int North), PopulationTileUpdate> Tiles { get; private init; } =
        ImmutableDictionary<(int, int), PopulationTileUpdate>.Empty;

    internal static DemographicView? Apply(DemographicView? previous, DemographicUpdate update)
    {
        if (update.BaseRevision == 0)
            previous = new();
        if (previous == null || previous.Revision != update.BaseRevision || update.Revision <= update.BaseRevision)
            return null;

        var groups = previous.Groups.ToBuilder();
        foreach (var id in update.RemovedGroups)
            groups.Remove(id);
        foreach (var group in update.Groups)
            groups[group.Id] = group;
        var tiles = previous.Tiles.ToBuilder();
        foreach (var tile in update.Tiles)
        {
            var key = (tile.East, tile.North);
            if (tile.Cells.IsEmpty)
                tiles.Remove(key);
            else
                tiles[key] = tile;
        }
        return new() { Revision = update.Revision, Groups = groups.ToImmutable(), Tiles = tiles.ToImmutable() };
    }
}
