namespace QuotaBarWin.Core;

/// <summary>A budget crossing: Level is 80 on the way there, 100 once over.</summary>
public sealed record BudgetAlert(bool Month, int Level, double Spent, double Limit, string Key);

public static class Budget
{
    /// <summary>Each day and each month speaks at most twice, at 80% and once over. Adds what it says to <paramref name="said"/>.</summary>
    /// <param name="day">Spent today, in the budget's currency; null while its exchange rate is unknown.</param>
    public static List<BudgetAlert> Check(double? daily, double? monthly, double? day, double? month, List<string> said, DateTime now)
    {
        var alerts = new List<BudgetAlert>();
        var (d, m) = ($"day|{now:yyyy-MM-dd}|", $"month|{now:yyyy-MM}|");
        said.RemoveAll(k => !k.StartsWith(d) && !k.StartsWith(m));
        foreach (var (isMonth, limit, spent, key) in new[] { (false, daily, day, d), (true, monthly, month, m) })
        {
            if (limit is not > 0 || spent is null) continue;
            var level = spent >= limit ? 100 : spent >= limit * 0.8 ? 80 : 0;
            if (level == 0 || said.Contains(key + "100") || said.Contains(key + level)) continue;
            said.Add(key + level);
            alerts.Add(new(isMonth, level, spent.Value, limit.Value, key + level));
        }
        return alerts;
    }

    /// <summary>True once for each fall below the floor; a top-up arms it again.</summary>
    public static bool FellBelow(string id, double? balance, double? floor, List<string> low)
    {
        if (floor is not > 0) { low.Remove(id); return false; }
        if (balance is null) return false; // unknown changes nothing
        if (balance >= floor) { low.Remove(id); return false; }
        if (low.Contains(id)) return false;
        low.Add(id);
        return true;
    }

    /// <summary>All of a service's balances as one sum in <paramref name="code"/>. Null when it has none or a rate is missing.</summary>
    public static double? Balance(ProviderSnapshot s, string code)
    {
        var all = (s.Facts ?? []).Where(f => f.Amount is not null).Select(f => Currency.Convert(f.Amount!.Value, f.Currency!, code)).ToList();
        return all.Count == 0 || all.Contains(null) ? null : all.Sum();
    }
}

public static class ResetCalendar
{
    public sealed record Entry(ProviderState Provider, QuotaWindow Window, DateTimeOffset At);

    /// <summary>Every coming reset, soonest first, by local day.</summary>
    public static List<(DateTime Day, List<Entry> Entries)> Upcoming(IEnumerable<ProviderState> providers, DateTimeOffset now) =>
        providers.SelectMany(p => (p.Snapshot?.Windows ?? []).Where(w => w.ResetsAt > now).Select(w => new Entry(p, w, w.ResetsAt!.Value)))
            .OrderBy(e => e.At).GroupBy(e => e.At.LocalDateTime.Date).Select(g => (g.Key, g.ToList())).ToList();
}
