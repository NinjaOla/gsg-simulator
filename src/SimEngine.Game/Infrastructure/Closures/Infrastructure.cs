using System.Text.Json;
using SimEngine.Ids;
using SimEngine.State;
using SimEngine.State.Movement;
using SimEngine.State.Serialization;

namespace SimEngine.Game.Units;

public sealed record SetLinkClosedCommand(EntityId Issuer, string LinkId, bool Closed) : IEntityCommand
{
    public string? Validate(SimulationState state)
    {
        var router = state.GetOrCreateExtension<GroundNavigation>().Router;
        if (router == null || string.IsNullOrEmpty(LinkId) || !router.Links.TryGetValue(LinkId, out var link) || !link.CanDisable)
            return "Choose a transport crossing, rail or hub.";
        return link.Points.SelectMany(router.Map.ProvincesAt)
            .Any(p => state.Relationships.Contains(Issuer, RelationshipLabel.Owns, p.AsEntity()))
            ? null : "Infrastructure must be in your territory.";
    }

    public void Apply(SimulationState state) => state.GetOrCreateExtension<GroundNavigation>().SetClosed(state, LinkId, Closed);
}

internal sealed class InfrastructureCodec(GroundRouter router) : IStateSectionCodec
{
    public string SectionType => "SimEngine.Game.Infrastructure.v1";
    public bool IsRequired => true;
    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options) =>
        JsonSerializer.SerializeToElement(state.GetOrCreateExtension<GroundNavigation>().Closed, options);

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        var closed = state.GetOrCreateExtension<GroundNavigation>().Closed;
        foreach (var id in payload.Deserialize<string[]>(options) ?? throw new InvalidDataException("Missing infrastructure."))
            if (!router.Links.TryGetValue(id, out var link) || !link.CanDisable || !closed.Add(id))
                throw new InvalidDataException($"Invalid closed infrastructure: {id}.");
    }
}
