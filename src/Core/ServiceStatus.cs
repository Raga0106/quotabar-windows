using System.Net.Http;
using System.Text.Json;

namespace QuotaBarWin.Core;

public enum StatusLevel { Ok, Maintenance, Minor, Major, Critical }

/// <summary>What a service's own public status page says about the parts used for coding.</summary>
public sealed record ServiceStatus(StatusLevel Level, string Text, string Page)
{
    enum Kind { Statuspage, Instatus, BetterStack, Google }
    sealed record Feed(Kind Kind, string Url, string Page, string[] Parts, string[]? Words = null);

    static Feed Page1(string site, params string[] parts) => new(Kind.Statuspage, site + "/api/v2/summary.json", site, parts);

    /// <summary>Services whose page a program may read without signing in. The rest publish none, or refuse.</summary>
    static Feed? For(string id) => id switch
    {
        "claude" => Page1("https://status.claude.com", "Claude Code", "Claude API"),
        "anthropic" => Page1("https://status.claude.com", "Claude API"),
        "codex" => Page1("https://status.openai.com", "CLI", "VS Code extension", "Codex API", "Codex on Web") with { Words = ["Codex"] },
        "openai" => Page1("https://status.openai.com"),
        "cursor" => new(Kind.Statuspage, "https://status.x.ai/api/compat/summary.json", "https://status.x.ai", ["IDE"], ["Cursor"]),
        "grok" => new(Kind.Statuspage, "https://status.x.ai/api/compat/summary.json", "https://status.x.ai", ["Grok Build: Terminal UI"], ["Grok Build"]),
        "copilot" => Page1("https://www.githubstatus.com", "Copilot"),
        "manus" => Page1("https://status.manus.im"),
        "kimi" => Page1("https://status.moonshot.cn", "Open API", "API Service"),
        "deepseek" => new(Kind.Statuspage, "https://deepseek.statuspage.io/api/v2/summary.json", "https://status.deepseek.com", ["API Service"]),
        "windsurf" => Page1("https://status.windsurf.com", "Cascade", "Windsurf Tab"),
        "kilo" => Page1("https://status.kilo.ai", "Kilo AI Gateway", "Kilo Cloud Platform"),
        "warp" => Page1("https://status.warp.dev", "Warp agent harness", "Cloud agent execution", "Warp Client"),
        "factory" => Page1("https://status.factory.ai", "api.factory.ai", "CLI"),
        "amp" => Page1("https://ampcodestatus.com", "Amp Agent"),
        "zed" => new(Kind.Instatus, "https://status.zed.dev/v2/components.json", "https://status.zed.dev", ["Agent", "Edit Prediction"]),
        "nous" => new(Kind.BetterStack, "https://status.nousresearch.com/index.json", "https://status.nousresearch.com", ["Inference availability", "Paid inference success"]),
        "antigravity" => new(Kind.Google, "https://status.cloud.google.com/incidents.json", "https://status.cloud.google.com", ["Gemini"]),
        _ => null,
    };

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20), DefaultRequestHeaders = { { "User-Agent", "QuotaBarWin/0.5" } } };

    /// <summary>Null when the service has no readable page, or it could not be read: that says nothing about the service.</summary>
    public static async Task<ServiceStatus?> Fetch(string id)
    {
        if (For(id) is not { } f) return null;
        try { return Read(id, await Http.GetStringAsync(f.Url)); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    public static ServiceStatus? Read(string id, string json)
    {
        if (For(id) is not { } f) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            return f.Kind switch
            {
                Kind.Statuspage => r.Get("components") is null ? null : Judge(f, Band(r.Get("status")?.Str("indicator")),
                    r.List("components").Where(c => c.Get("group")?.ValueKind != JsonValueKind.True).Select(c => (c.Str("name") ?? "", Band(c.Str("status")))),
                    r.List("incidents").Select(i => (i.Str("name") ?? "", i.List("components").Select(c => c.Str("name") ?? "").ToList()))),
                Kind.Instatus => r.Get("components") is null ? null : Judge(f, StatusLevel.Ok, r.List("components").Select(c => (c.Str("name") ?? "", Band(c.Str("status")))), []),
                Kind.BetterStack => r.Get("data")?.Get("attributes")?.Str("aggregate_state") is not { } s ? null : Judge(f, Band(s),
                    r.List("included").Where(i => i.Str("type") == "status_page_resource").Select(i => (i.Get("attributes")?.Str("public_name") ?? "", Band(i.Get("attributes")?.Str("status")))), []),
                _ => r.ValueKind == JsonValueKind.Array ? Google(f, r) : null,
            };
        }
        catch (JsonException) { return null; }
    }

    static StatusLevel Band(string? word) => word?.ToLowerInvariant() switch
    {
        "minor" or "degraded_performance" or "degradedperformance" or "degraded" => StatusLevel.Minor,
        "major" or "partial_outage" or "partialoutage" => StatusLevel.Major,
        "critical" or "major_outage" or "majoroutage" or "downtime" => StatusLevel.Critical,
        "maintenance" or "under_maintenance" or "undermaintenance" => StatusLevel.Maintenance,
        _ => StatusLevel.Ok,
    };

    /// <summary>The worst of the parts that matter for coding. An incident elsewhere on the page is not this service's trouble.</summary>
    static ServiceStatus Judge(Feed f, StatusLevel page, IEnumerable<(string Name, StatusLevel Level)> parts, IEnumerable<(string Name, List<string> Touches)> incidents)
    {
        var all = parts.ToList();
        var mine = f.Parts.SelectMany(n => all.Where(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(all.FirstOrDefault(p => p.Name.Contains(n, StringComparison.OrdinalIgnoreCase)))).Where(p => p.Name is not null).Distinct().ToList();
        var open = incidents.Where(i => i.Name != "").ToList();
        if (mine.Count == 0) return new(page, page == StatusLevel.Ok ? Word(page) : open.Select(i => i.Name).FirstOrDefault() ?? Word(page), f.Page);
        var hit = open.FirstOrDefault(i => i.Touches.Count > 0 ? i.Touches.Any(t => mine.Any(m => m.Name == t)) : mine.Select(m => m.Name).Concat(f.Words ?? []).Any(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase)));
        var worst = mine.MaxBy(m => m.Level);
        var level = hit.Name is not null && worst.Level < StatusLevel.Minor ? StatusLevel.Minor : worst.Level;
        return new(level, hit.Name ?? (level == StatusLevel.Ok ? Word(level) : $"{worst.Name} · {Word(level)}"), f.Page);
    }

    static ServiceStatus Google(Feed f, JsonElement list)
    {
        var open = list.EnumerateArray().Where(i => i.Str("end") is null && i.List("affected_products").Any(p => (p.Str("title") ?? "").Contains(f.Parts[0], StringComparison.OrdinalIgnoreCase))).ToList();
        if (open.Count == 0) return new(StatusLevel.Ok, Word(StatusLevel.Ok), f.Page);
        var worst = open.FirstOrDefault(i => i.Str("status_impact") == "SERVICE_OUTAGE", open[0]);
        var text = (worst.Str("external_desc") ?? "").Split('\n')[0].Trim();
        var level = worst.Str("status_impact") == "SERVICE_OUTAGE" ? StatusLevel.Major : StatusLevel.Minor;
        return new(level, text == "" ? Word(level) : text.Length > 120 ? text[..120] + "…" : text, f.Page);
    }

    public static string Word(StatusLevel l) => l switch
    {
        StatusLevel.Ok => L.T("服務正常", "服务正常", "Service OK"), StatusLevel.Maintenance => L.T("維護中", "维护中", "Maintenance"), StatusLevel.Minor => L.T("輕微故障", "轻微故障", "Minor outage"),
        StatusLevel.Major => L.T("部分故障", "部分故障", "Partial outage"), _ => L.T("重大故障", "重大故障", "Major outage"),
    };
}
