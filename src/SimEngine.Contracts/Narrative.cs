namespace SimEngine.Contracts;

/// <summary>A public announcement, independent of the capped per-tick event log.</summary>
public sealed record WorldNews(long InstanceId, DateTimeOffset Date, string Message)
{
    public string FormatEvent() => $"{Date:yyyy-MM-dd HH:mm} News: {Message}";
}

/// <summary>Public decision text and option labels only; effects stay on the server.</summary>
public sealed record PendingDecision(
    long InstanceId,
    uint CountryId,
    string Message,
    DateTimeOffset Deadline,
    IReadOnlyDictionary<string, string> Options);
