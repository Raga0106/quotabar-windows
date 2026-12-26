using System.Globalization;
using System.Text.Json;

namespace QuotaBarWin.Core;

static class Json
{
    /// <summary>A number, or a number written as text; some services use both.</summary>
    public static double? Loose(this JsonElement e, params string[] names)
    {
        foreach (var n in names)
            if (e.Num(n) is { } v || double.TryParse(e.Str(n), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v)) return v;
        return null;
    }
    public static IEnumerable<JsonElement> List(this JsonElement e, string name) =>
        e.Get(name) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];
    /// <summary>ISO text, or Unix seconds or milliseconds.</summary>
    public static DateTimeOffset? Date(this JsonElement e, params string[] names)
    {
        foreach (var n in names)
        {
            if (e.Num(n) is > 0 and < 1e14 and var v) return v > 1e11 ? DateTimeOffset.FromUnixTimeMilliseconds((long)v) : DateTimeOffset.FromUnixTimeSeconds((long)v);
            if (DateTimeOffset.TryParse(e.Str(n), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)) return t;
        }
        return null;
    }
    public static JsonElement? Get(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;
    public static double? Num(this JsonElement e, string name) =>
        e.Get(name) is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : null;
    public static string? Str(this JsonElement e, string name) =>
        e.Get(name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
}

public static class CodexParser
{
    /// <param name="result">Result of the app-server's account/rateLimits/read.</param>
    public static ProviderSnapshot Parse(JsonElement result, DateTimeOffset now)
    {
        var main = result.Get("rateLimits") ?? throw new QuotaException(L.T("Codex 沒有回傳額度資料", "Codex 没有返回额度数据", "Codex returned no quota data"));
        var mainId = main.Str("limitId") ?? "codex";
        var windows = new List<QuotaWindow>();
        Add(windows, main, mainId, "");
        if (result.Get("rateLimitsByLimitId") is { ValueKind: JsonValueKind.Object } all)
            foreach (var p in all.EnumerateObject())
                if (p.Name != mainId && p.Value.ValueKind == JsonValueKind.Object)
                    Add(windows, p.Value, p.Name, (p.Value.Str("limitName") ?? p.Name) + " · ");
        if (windows.Count == 0) throw new QuotaException(L.T("Codex 沒有回傳額度資料", "Codex 没有返回额度数据", "Codex returned no quota data"));
        return new((main.Str("planType") ?? "").ToUpperInvariant(), windows, now);
    }

    static void Add(List<QuotaWindow> into, JsonElement limit, string id, string prefix)
    {
        foreach (var slot in new[] { "primary", "secondary" })
        {
            if (limit.Get(slot) is not { } w || w.Num("usedPercent") is not { } used) continue;
            DateTimeOffset? reset = w.Num("resetsAt") is { } s ? DateTimeOffset.FromUnixTimeSeconds((long)s) : null;
            var mins = w.Num("windowDurationMins");
            into.Add(new($"{id}.{slot}", prefix + L.Window(mins > 0 ? TimeSpan.FromMinutes(mins.Value) : null), Math.Clamp(used, 0, 100), reset,
                mins > 0 ? TimeSpan.FromMinutes(mins.Value) : null));
        }
    }
}

public static class ClaudeParser
{
    /// <param name="response">Inner response of Claude Code's get_usage control request.</param>
    public static ProviderSnapshot Parse(JsonElement response, DateTimeOffset now)
    {
        var plan = response.Str("subscription_type");
        if (response.Get("rate_limits") is not { } limits)
            throw new QuotaException(plan is null
                ? L.T("尚未登入 Claude Code。請按下方的「登入」", "尚未登录 Claude Code。请按下方的「登录」", "Claude Code is not signed in. Choose Sign in below.")
                : L.T("Claude 暫時沒有回傳額度，稍後會再試", "Claude 暂时没有返回额度，稍后会再试", "Claude returned no quota this time. It will be tried again."), plan is null ? Fix.Login : Fix.None);

        var week = L.Window(TimeSpan.FromDays(7));
        var windows = new List<QuotaWindow>();
        Add(windows, limits.Get("five_hour"), "five_hour", L.Window(TimeSpan.FromHours(5)));
        Add(windows, limits.Get("seven_day"), "seven_day", week);
        var before = windows.Count;
        if (limits.Get("model_scoped") is { ValueKind: JsonValueKind.Array } scoped)
            foreach (var m in scoped.EnumerateArray())
                if (m.Str("display_name") is { } name) Add(windows, m, "model." + name, week + " · " + name);
        if (windows.Count == before)
        {
            Add(windows, limits.Get("seven_day_opus"), "seven_day_opus", week + " · Opus");
            Add(windows, limits.Get("seven_day_sonnet"), "seven_day_sonnet", week + " · Sonnet");
        }
        if (windows.Count == 0) throw new QuotaException(L.T("Claude 暫時沒有回傳額度，稍後會再試", "Claude 暂时没有返回额度，稍后会再试", "Claude returned no quota this time. It will be tried again."));
        return new((plan ?? "").ToUpperInvariant(), windows, now);
    }

    static void Add(List<QuotaWindow> into, JsonElement? w, string key, string label)
    {
        if (w is not { } e || e.Num("utilization") is not { } used) return;
        DateTimeOffset? reset = DateTimeOffset.TryParse(e.Str("resets_at"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var t) ? t : null;
        into.Add(new(key, label, Math.Clamp(used, 0, 100), reset, key == "five_hour" ? TimeSpan.FromHours(5) : TimeSpan.FromDays(7)));
    }
}
