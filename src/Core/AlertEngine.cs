namespace QuotaBarWin.Core;

public enum AlertKind { Warning = 1, Critical = 2, Reset = 3, Pace = 4 }
/// <param name="Before">For a reset: how much had been used when the old period ended.</param>
public sealed record Alert(AlertKind Kind, string Provider, QuotaWindow Window, double Before = 0);
public sealed record AlertMemory(DateTimeOffset? ResetsAt, double Used, int Level, bool PaceSent = false);

/// <summary>Raises each threshold once per reset period.</summary>
public sealed class AlertEngine(Dictionary<string, AlertMemory>? memory = null)
{
    // Services report the same reset moment with small differences between reads.
    static readonly TimeSpan Jitter = TimeSpan.FromMinutes(5);
    public Dictionary<string, AlertMemory> Memory { get; } = memory ?? [];

    public List<Alert> Evaluate(string provider, ProviderSnapshot snap, double warn, double critical, DateTimeOffset now)
    {
        var alerts = new List<Alert>();
        foreach (var w in snap.Windows)
        {
            if (w.IsExpired(now)) continue;
            var key = provider + "|" + w.Key;
            Memory.TryGetValue(key, out var old);
            var ended = old?.ResetsAt is { } r && r <= now;
            var newPeriod = old is not null && (ended ||
                old.ResetsAt is { } a && w.ResetsAt is { } b && (b - a).Duration() > Jitter);
            // Only a period that really ran out counts: an unused window's reset time slides forward on every read.
            if (ended && old!.Used > 0) alerts.Add(new(AlertKind.Reset, provider, w, old.Used));

            var level = w.UsedPercent >= critical ? 2 : w.UsedPercent >= warn ? 1 : 0;
            var known = newPeriod ? 0 : old?.Level ?? 0;
            if (level > known) alerts.Add(new((AlertKind)level, provider, w));
            var paceSent = !newPeriod && old?.PaceSent == true;
            if (!paceSent && level < 2 && Pace.IsWorthAnAlert(w, now)) { alerts.Add(new(AlertKind.Pace, provider, w)); paceSent = true; }
            Memory[key] = new(w.ResetsAt ?? (newPeriod ? null : old?.ResetsAt), w.UsedPercent, Math.Max(level, known), paceSent);
        }
        return alerts;
    }
}
