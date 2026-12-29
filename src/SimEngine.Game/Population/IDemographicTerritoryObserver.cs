using System.Collections.Immutable;

namespace SimEngine.Game.Population;

/// <summary>Receives confirmed jurisdiction changes, never unit movement or contested fronts.</summary>
internal interface IDemographicTerritoryObserver
{
    void OnTerritorySettled(SettledTerritoryBatch batch);
}

/// <summary>
/// One contiguous territory revision at a simulation boundary. Each affected demographic
/// cell appears once with its final administrative province, controller and policy.
/// Occupation and liberation change control; annexation changes administration.
/// </summary>
internal sealed record SettledTerritoryBatch(
    long Revision, DateTimeOffset EffectiveAt, ImmutableArray<TerritoryChange> Changes);
