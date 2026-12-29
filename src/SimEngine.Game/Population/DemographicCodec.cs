using System.Text.Json;
using SimEngine.Game.Worlds;
using SimEngine.State;
using SimEngine.State.Serialization;

namespace SimEngine.Game.Population;

internal sealed class DemographicCodec(WorldAssetInfo asset) : IStateSectionCodec
{
    public string SectionType => "SimEngine.Game.Demographics.v3";
    public bool IsRequired => true;

    public JsonElement WriteSection(SimulationState state, JsonSerializerOptions options)
    {
        var demographics = state.GetOrCreateExtension<DemographicState>();
        var snapshot = DemographicSnapshot.Capture(asset.Parts["start"], demographics.Ledger, demographics.Baseline);
        return JsonSerializer.SerializeToElement(snapshot, DemographicJson.Default.DemographicSnapshot);
    }

    public void ReadSection(SimulationState state, JsonElement payload, JsonSerializerOptions options)
    {
        try
        {
            var snapshot = payload.Deserialize(DemographicJson.Default.DemographicSnapshot);
            if (snapshot == null || snapshot.Baseline != asset.Parts["start"])
                throw new InvalidDataException("Demographic save does not match the installed baseline.");
            DemographicState.Initialize(state, asset, snapshot);
        }
        catch (Exception ex) when (ex is OverflowException or JsonException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("Invalid demographic snapshot.", ex);
        }
    }
}
