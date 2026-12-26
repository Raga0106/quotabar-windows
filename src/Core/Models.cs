namespace QuotaBarWin.Core;

public sealed record QuotaWindow(string Key, string Label, double UsedPercent, DateTimeOffset? ResetsAt, TimeSpan? Length = null, string? Detail = null)
{
    /// <summary>The window has reset since it was read, so its number no longer applies.</summary>
    public bool IsExpired(DateTimeOffset now) => ResetsAt is { } r && r <= now;
}

/// <summary>A figure with no limit to measure against, such as a balance.</summary>
/// <param name="Amount">Set only for money left in an account, for the low balance alert.</param>
public sealed record Fact(string Label, string Value, double? Amount = null, string? Currency = null);

public sealed record ProviderSnapshot(string Plan, IReadOnlyList<QuotaWindow> Windows, DateTimeOffset FetchedAt, IReadOnlyList<Fact>? Facts = null);

public enum Fix { None, Login, Install, Key }

/// <summary>A failure whose message is written for the user, and what they can do about it.</summary>
public sealed class QuotaException(string message, Fix fix = Fix.None) : Exception(message)
{
    public Fix Fix { get; } = fix;
}

public sealed class ProviderState(ProviderDef def)
{
    public ProviderDef Def { get; } = def;
    public string Id => Def.Id;
    public string Name => Def.Name;
    public ProviderSnapshot? Snapshot { get; set; }
    public string? Error { get; set; }
    public Fix Fix { get; set; }
    public ServiceStatus? Status { get; set; }
    /// <summary>Windows that reset lately, and when that was seen.</summary>
    public Dictionary<string, DateTimeOffset> Resets { get; } = [];
    public bool JustReset(string key, DateTimeOffset now) => Resets.TryGetValue(key, out var at) && now - at < TimeSpan.FromMinutes(10);

    /// <summary>Highest usage among windows that are still current; null when nothing is known.</summary>
    public double? Highest(DateTimeOffset now) => Tightest(now)?.UsedPercent;
    public QuotaWindow? Tightest(DateTimeOffset now) => Snapshot?.Windows.Where(w => !w.IsExpired(now)).MaxBy(w => w.UsedPercent);
}
