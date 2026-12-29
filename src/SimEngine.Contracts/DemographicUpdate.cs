using System.Collections.Immutable;

namespace SimEngine.Contracts;

public sealed record PopulationGroupState(long Id, int? BaselineProvince, int Province, string Owner,
    string Controller, int? IntegrationMonthsRemaining, ImmutableArray<long> Ages);

public readonly record struct PopulationOverride(int Source, long Group, long Weight);

/// <summary>Absolute overrides for one tile. An empty replacement restores the local pack.</summary>
public sealed record PopulationTileUpdate(int East, int North, ImmutableArray<PopulationOverride> Cells);

/// <summary>Base revision zero replaces the entire campaign view. Other revisions are incremental.</summary>
public sealed record DemographicUpdate(long BaseRevision, long Revision, ImmutableArray<PopulationGroupState> Groups,
    ImmutableArray<long> RemovedGroups, ImmutableArray<PopulationTileUpdate> Tiles);
