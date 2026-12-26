using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZstdSharp;

namespace QuotaBarWin.Core;

/// <summary>One model reply's tokens, from a CLI's own session log. No conversation text is kept.</summary>
public sealed record TokenEvent(DateTime Time, string Source, string Model, string Project, long Input, long Output, long Write5m, long Write1h, long Read, string Key)
{
    public long Tokens => Input + Output + Write5m + Write1h + Read;
}

public sealed record ModelRate(double Input, double Output, double Write, double Read)
{
    public double Cost(TokenEvent e) => (e.Input * Input + e.Output * Output + e.Write5m * Write + e.Write1h * Input * 2 + e.Read * Read) / 1e6;
}

/// <summary>Public list prices, from LiteLLM's table. Fetched at most once a day; nothing about the user is sent.</summary>
public sealed class Pricing(Dictionary<string, ModelRate> rates)
{
    const string Source = "https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.json";
    public bool Loaded => rates.Count > 0;

    public ModelRate? For(string model)
    {
        var key = model.ToLowerInvariant();
        return rates.TryGetValue(key, out var r) || rates.TryGetValue(Regex.Replace(key, @"-\d{8}$", ""), out r) ? r : null;
    }

    public static async Task<Pricing> Load(string cache)
    {
        try
        {
            if (!File.Exists(cache) || DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) > TimeSpan.FromDays(1))
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                var fresh = Parse(await http.GetStringAsync(Source));
                if (fresh.Count > 0)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                    File.WriteAllText(cache, JsonSerializer.Serialize(fresh));
                    return new(fresh);
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException) { }
        try { return new(JsonSerializer.Deserialize<Dictionary<string, ModelRate>>(File.ReadAllText(cache)) ?? []); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new([]); }
    }

    public static Dictionary<string, ModelRate> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var table = new Dictionary<string, ModelRate>();
        foreach (var m in doc.RootElement.EnumerateObject())
            if (m.Value.Num("input_cost_per_token") is { } i && m.Value.Num("output_cost_per_token") is { } o && (i > 0 || o > 0))
                table[m.Name.ToLowerInvariant()] = new(i * 1e6, o * 1e6, (m.Value.Num("cache_creation_input_token_cost") ?? 0) * 1e6, (m.Value.Num("cache_read_input_token_cost") ?? 0) * 1e6);
        return table;
    }
}

public static class Spend
{
    static readonly ConcurrentDictionary<string, (long Length, DateTime Written, List<TokenEvent> Events)> Cache = new();

    /// <summary>Folders the CLIs log to. HOME counts too: some software points it away from the user profile.</summary>
    static IEnumerable<string> Roots(string variable, string folder) =>
        new[] { Environment.GetEnvironmentVariable(variable) }
            .Concat(new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("HOME") }.Select(h => string.IsNullOrEmpty(h) ? null : Path.Combine(h, folder)))
            .OfType<string>().Where(p => p != "").Distinct(StringComparer.OrdinalIgnoreCase);

    public static List<TokenEvent> Scan(DateTime since)
    {
        var claude = Roots("CLAUDE_CONFIG_DIR", ".claude").SelectMany(r => Files(Path.Combine(r, "projects"), since)).Select(f => (f, true));
        var codex = Roots("CODEX_HOME", ".codex").SelectMany(r => new[] { "sessions", "archived_sessions" }.SelectMany(d => Files(Path.Combine(r, d), since)))
            .Where(f => !f.EndsWith(".zst") || !File.Exists(f[..^4])).Select(f => (f, false));
        return claude.Concat(codex).AsParallel().WithDegreeOfParallelism(4).SelectMany(x => ReadCached(x.f, x.Item2))
            .Where(e => e.Time >= since).DistinctBy(e => e.Key).ToList();
    }

    static IEnumerable<string> Files(string dir, DateTime since)
    {
        if (!Directory.Exists(dir)) return [];
        return new DirectoryInfo(dir).EnumerateFiles("*.jsonl*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            .Where(f => (f.Name.EndsWith(".jsonl") || f.Name.EndsWith(".jsonl.zst")) && f.LastWriteTime >= since).Select(f => f.FullName).ToList();
    }

    static List<TokenEvent> ReadCached(string path, bool claude)
    {
        try
        {
            var info = new FileInfo(path);
            if (Cache.TryGetValue(path, out var c) && c.Length == info.Length && c.Written == info.LastWriteTimeUtc) return c.Events;
            using Stream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using Stream data = path.EndsWith(".zst") ? new DecompressionStream(file) : file;
            using var reader = new StreamReader(data);
            var events = claude ? Claude(Lines(reader)) : Codex(Lines(reader));
            Cache[path] = (info.Length, info.LastWriteTimeUtc, events);
            return events;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ZstdException) { return []; }
    }

    static IEnumerable<string> Lines(TextReader r) { while (r.ReadLine() is { } l) yield return l; }

    static JsonElement? Parse(string line)
    {
        try { using var d = JsonDocument.Parse(line); return d.RootElement.Clone(); } catch (JsonException) { return null; }
    }

    static long Count(this JsonElement e, string name) => (long)Math.Clamp(e.Num(name) ?? 0, 0, 1e15);
    static DateTime? When(JsonElement e) => DateTimeOffset.TryParse(e.Str("timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.LocalDateTime : null;
    static string Project(string? cwd) => string.IsNullOrEmpty(cwd) ? "?" : cwd.TrimEnd('/', '\\').Split('/', '\\')[^1];

    public static List<TokenEvent> Claude(IEnumerable<string> lines)
    {
        var list = new List<TokenEvent>();
        foreach (var line in lines)
        {
            if (!line.Contains("\"assistant\"") || Parse(line) is not { } o || o.Str("type") != "assistant" || o.Get("message") is not { } m || m.Get("usage") is not { } u || When(o) is not { } t) continue;
            var model = m.Str("model") ?? "?";
            if (model.StartsWith('<')) continue; // "<synthetic>": written by the CLI, not a model
            var split = u.Get("cache_creation");
            var id = m.Str("id") ?? o.Str("requestId");
            list.Add(new(t, "Claude Code", model, Project(o.Str("cwd")), u.Count("input_tokens"), u.Count("output_tokens"),
                split?.Count("ephemeral_5m_input_tokens") ?? u.Count("cache_creation_input_tokens"), split?.Count("ephemeral_1h_input_tokens") ?? 0,
                u.Count("cache_read_input_tokens"), id is null ? $"claude|{o.Str("uuid")}" : $"claude|{id}|{o.Str("requestId")}"));
        }
        // One reply is logged as several lines; the last has the final count.
        return list.GroupBy(e => e.Key).Select(g => g.MaxBy(e => e.Output)!).ToList();
    }

    public static List<TokenEvent> Codex(IEnumerable<string> lines)
    {
        var list = new List<TokenEvent>();
        string model = "gpt-5-codex";
        string? cwd = null;
        foreach (var line in lines)
        {
            var head = line.AsSpan(0, Math.Min(line.Length, 400));
            if (!head.Contains("session_meta", StringComparison.Ordinal) && !head.Contains("turn_context", StringComparison.Ordinal) && !head.Contains("token_count", StringComparison.Ordinal)) continue;
            if (Parse(line) is not { } o || o.Get("payload") is not { } p) continue;
            if (o.Str("type") is "session_meta" or "turn_context") { cwd = p.Str("cwd") ?? cwd; model = p.Str("model") ?? model; continue; }
            if (p.Str("type") != "token_count" || p.Get("info")?.Get("last_token_usage") is not { } u || When(o) is not { } t) continue;
            var (input, cached, output) = (u.Count("input_tokens"), u.Count("cached_input_tokens"), u.Count("output_tokens"));
            list.Add(new(t, "Codex", model, Project(cwd), Math.Max(0, input - cached), output, u.Count("cache_write_input_tokens"), 0, cached, $"codex|{o.Str("timestamp")}|{input}|{output}"));
        }
        return list;
    }
}
