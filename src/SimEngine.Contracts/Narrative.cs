namespace SimEngine.Contracts;

/// <summary>A public announcement, independent of the capped per-tick event log.</summary>
public sealed record WorldNews(long InstanceId, DateTimeOffset Date, string Key, LocalizationArguments Arguments);

public sealed record LocalizationArguments(string Tag, string Country, long FundsE2, long Population);

/// <summary>Public decision and option keys share one snapshot of their arguments.</summary>
public sealed record PendingDecision(
    long InstanceId,
    uint CountryId,
    string Key,
    DateTimeOffset Deadline,
    IReadOnlyDictionary<string, string> Options,
    LocalizationArguments Arguments);
