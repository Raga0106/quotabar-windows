namespace QuotaBarWin.Core;

/// <summary>Projects a window forward at its average speed so far.</summary>
public static class Pace
{
    /// <summary>How much of the window's time has passed, 0 to 1.</summary>
    public static double? Elapsed(QuotaWindow w, DateTimeOffset now) =>
        w is { ResetsAt: { } reset, Length: { } length } && length > TimeSpan.Zero && reset > now && reset - now <= length
            ? 1 - (reset - now) / length : null;

    /// <summary>When the quota would run out, if that is before it resets. Null while it is too early to tell.</summary>
    public static DateTimeOffset? RunsOutAt(QuotaWindow w, DateTimeOffset now)
    {
        if (w.UsedPercent is < 5 or >= 100 || Elapsed(w, now) is not { } f || f < 0.1) return null;
        var at = now + w.Length!.Value * f * ((100 - w.UsedPercent) / w.UsedPercent);
        return at < w.ResetsAt ? at : null;
    }

    /// <summary>Stricter than the on-screen forecast: a quarter of the window seen, and a real gap before the reset.</summary>
    public static bool IsWorthAnAlert(QuotaWindow w, DateTimeOffset now) =>
        Elapsed(w, now) >= 0.25 && RunsOutAt(w, now) is { } at && w.ResetsAt - at >= w.Length * 0.1;
}
