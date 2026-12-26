using System.Globalization;

namespace QuotaBarWin.Core;

/// <summary>Adds up how much of the weekly quota each day used, from this app's own readings.</summary>
public sealed class UsageLog
{
    const int KeepDays = 30;
    public double Peak { get; set; }
    public DateTimeOffset? ResetsAt { get; set; }
    public Dictionary<string, double> Days { get; set; } = [];

    static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static QuotaWindow? Weekly(ProviderSnapshot s) => s.Windows.FirstOrDefault(w => w.Length == TimeSpan.FromDays(7));

    public void Record(QuotaWindow w, DateTimeOffset now)
    {
        if (w.IsExpired(now)) return;
        var first = Days.Count == 0;
        // Reset times wobble by seconds between reads; only a real move starts a new week.
        var newWeek = ResetsAt is { } a && (w.ResetsAt is { } b ? (b - a).Duration() > TimeSpan.FromMinutes(5) : a <= now);
        if (newWeek) Peak = 0;
        var added = first ? 0 : Math.Max(0, w.UsedPercent - Peak); // use before the first reading has no known day
        Peak = Math.Max(Peak, w.UsedPercent);
        ResetsAt = w.ResetsAt ?? (newWeek ? null : ResetsAt);
        var today = Key(now.LocalDateTime);
        Days[today] = Days.GetValueOrDefault(today) + added;
        var oldest = Key(now.LocalDateTime.AddDays(-KeepDays));
        foreach (var k in Days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList()) Days.Remove(k);
    }

    /// <summary>The last days, oldest first; null for a day with no reading.</summary>
    public List<(DateTime Day, double? Used)> Last(int count, DateTimeOffset now) =>
        Enumerable.Range(0, count).Select(i => now.LocalDateTime.Date.AddDays(i - count + 1))
            .Select(d => (d, Days.TryGetValue(Key(d), out var v) ? v : (double?)null)).ToList();
}
