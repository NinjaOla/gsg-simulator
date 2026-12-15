using System.Diagnostics;

namespace SimEngine.Telemetry;

/// <summary>Records discrete client actions without capturing user-entered values.</summary>
public static class UiTelemetry
{
    private static readonly ActivitySource Source = new("SimEngine.UI");

    public static void RecordAction(string client, string action)
    {
        using var activity = Source.StartActivity("ui.action");
        activity?.SetTag("simengine.client", client);
        activity?.SetTag("simengine.action", action);
    }
}
