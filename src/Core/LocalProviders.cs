using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace QuotaBarWin.Core;

/// <summary>Services read through a CLI or app already signed in on this PC. Sign-ins are used as they are, never renewed or copied.</summary>
public static partial class Providers
{
    static readonly TimeSpan Hours5 = TimeSpan.FromHours(5), Day = TimeSpan.FromDays(1), Week = TimeSpan.FromDays(7), Month = TimeSpan.FromDays(30);

    static string Folder(Environment.SpecialFolder f, string sub) => Path.Combine(Environment.GetFolderPath(f), sub);

    /// <summary>A file under the user's home. HOME is tried too: many CLIs follow it, and other software may point it elsewhere.</summary>
    static IEnumerable<string> InHome(string sub) =>
        new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("HOME") ?? "" }
            .Where(d => d != "").Distinct(StringComparer.OrdinalIgnoreCase).Select(d => Path.Combine(d, sub));

    static JsonElement? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { using var doc = JsonDocument.Parse(text); return doc.RootElement.Clone(); }
        catch (JsonException) { return null; }
    }

    static JsonElement? ReadJson(string path)
    {
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static T? FirstOf<T>(IEnumerable<string> files, Func<JsonElement, T?> pick) where T : class =>
        files.Select(ReadJson).Select(j => j is { } r ? pick(r) : null).FirstOrDefault(x => x is not null);

    /// <summary>A refused sign-in that belongs to another app can only be renewed there, not in this app's settings.</summary>
    static async Task<T> AppSignIn<T>(string app, Func<Task<T>> read)
    {
        try { return await read(); }
        catch (QuotaException e) when (e.Fix == Fix.Key) { throw Expired(app); }
    }

    static QuotaException Expired(string app) => new(L.T($"{app} 的登入已過期，請開啟一次 {app} 再試", $"{app} 的登录已过期，请打开一次 {app} 再试", $"{app}'s sign-in has expired. Open {app} once and try again."));
    static QuotaException SignInFirst(string app, Fix fix = Fix.Install) => new(L.T($"請先在這台電腦登入 {app}", $"请先在这台电脑登录 {app}", $"Sign in to {app} on this PC first"), fix);
    static QuotaException NoPlan(string app) => new(L.T($"已登入，但這個帳號沒有可讀取的 {app} 額度", $"已登录，但这个账号没有可读取的 {app} 额度", $"Signed in, but this account has no {app} quota to read"));
    static bool True(this JsonElement e, string name) => e.Get(name)?.ValueKind == JsonValueKind.True;
    static string Title(string s) => string.Join(' ', s.Split(['_', ' ', '-'], StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
    static string Spent(double used, double total) => $"{Money(used, "USD")} / {Money(total, "USD")}";
    static string Credits => L.T("點數", "点数", "Credits");
    static string Monthly => L.T("每月額度", "每月额度", "Monthly credits");
    static string TopUp => L.T("加購餘額", "充值余额", "Top-up credits");

    static async Task<string> RunCli(string name, string args, string app)
    {
        var exe = CliClient.Find(name) ?? throw new QuotaException(L.T($"找不到 {app}（{name}），請先安裝", $"找不到 {app}（{name}），请先安装", $"{app} ({name}) not found. Install it first."), Fix.Install);
        var run = await CliClient.Run(exe, args, 30) ?? throw new QuotaException(L.T("讀取逾時，稍後會再試", "读取超时，稍后会再试", "Timed out. It will be tried again."));
        return run.Output.Trim() == "" && run.Code != 0 ? throw SignInFirst(app, Fix.Login) : Regex.Replace(run.Output, @"\x1B\[[0-9;?]*[A-Za-z]", "");
    }

    // Grok: the CLI's own sign-in

    sealed record GrokAuth(string Token, DateTimeOffset? Expires);

    static DateTimeOffset _grokRenewed;

    static GrokAuth? ReadGrok() => FirstOf(InHome(@".grok\auth.json").Concat(InHome(@".config\grok\auth.json")), r => PickGrok(r) is { } a ? new GrokAuth(a.Token, a.Expires) : null);

    static async Task<ProviderSnapshot> Grok()
    {
        var auth = ReadGrok() ?? throw SignInFirst("Grok", CliClient.Find("grok") is null ? Fix.Install : Fix.Login);
        if (auth.Expires <= DateTimeOffset.Now && CliClient.Find("grok") is { } grok && DateTimeOffset.Now - _grokRenewed > TimeSpan.FromMinutes(10))
        {
            // The sign-in lasts hours and only the CLI may renew it, which it does whenever it runs. Listing models costs nothing.
            _grokRenewed = DateTimeOffset.Now;
            await CliClient.Run(grok, "models", 30);
            auth = ReadGrok() ?? auth;
        }
        if (auth.Expires <= DateTimeOffset.Now) throw new QuotaException(L.T("Grok 的登入已過期，請重新登入", "Grok 的登录已过期，请重新登录", "Grok's sign-in has expired. Sign in again."), Fix.Login);
        var reply = await AppSignIn("Grok", () => Get("https://cli-chat-proxy.grok.com/v1/billing?format=credits", auth.Token, ("x-xai-token-auth", "xai-grok-cli")));
        var plan = FirstOf(InHome(@".grok\settings_cache.json"), r => Parse(r.Str("payload"))?.Get("settings")?.Str("subscription_tier_display"));
        return ParseGrok(reply, plan, DateTimeOffset.Now);
    }

    /// <summary>The entry that lives longest; the file is keyed by issuer.</summary>
    public static (string Token, DateTimeOffset? Expires)? PickGrok(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        foreach (var k in new[] { "access_token", "accessToken", "token", "api_key" }) if (root.Str(k) is { Length: > 0 } t) return (t, null);
        var all = root.EnumerateObject().Where(p => p.Value.Str("key") is { Length: > 0 }).Select(p => (p.Value.Str("key")!, p.Value.Date("expires_at"))).ToList();
        return all.Count == 0 ? null : all.MaxBy(a => a.Item2 ?? DateTimeOffset.MaxValue);
    }

    public static ProviderSnapshot ParseGrok(JsonElement r, string? plan, DateTimeOffset now)
    {
        if (r.Get("config") is not { } c) throw Unreadable();
        var period = c.Get("currentPeriod");
        var (start, end) = (period?.Date("start"), period?.Date("end") ?? c.Date("billingPeriodEnd"));
        var limit = c.Get("monthlyLimit")?.Num("val");
        TimeSpan? span = period?.Str("type") switch { "USAGE_PERIOD_TYPE_WEEKLY" => Week, "USAGE_PERIOD_TYPE_DAILY" => Day, "USAGE_PERIOD_TYPE_MONTHLY" => Month, null when limit > 0 => Month, _ => null };
        var products = c.List("productUsage").Where(p => p.Str("product") is not null && p.Num("usagePercent") is not null).ToList();
        // Unified billing leaves the figure out at 0%. Only a complete period makes that a real zero.
        var omittedZero = c.True("isUnifiedBillingUser") && span is not null && start < end && c.Get("creditUsagePercent") is null && !products.Any(p => p.Num("usagePercent") > 0);
        var total = c.Num("creditUsagePercent") ?? (limit > 0 && c.Get("used") is { } u ? (u.Num("val") ?? 0) / limit * 100 : null) ?? (omittedZero ? 0 : null);
        var windows = new List<QuotaWindow>();
        if (total is { } t) windows.Add(new("credits", span is null ? Credits : L.Window(span), Math.Clamp(t, 0, 100), end, span));
        foreach (var p in products)
            if (total is null || Math.Round(p.Num("usagePercent")!.Value) != Math.Round(total.Value)) // one product using it all is the same bar again
                windows.Add(new(p.Str("product")!, (span is null ? "" : L.Window(span) + " · ") + Regex.Replace(p.Str("product")!, "(?<=[a-z0-9])(?=[A-Z])", " "), Math.Clamp(p.Num("usagePercent")!.Value, 0, 100), end, span));
        if (c.Get("onDemandCap")?.Num("val") is > 0 and var cap && c.Get("onDemandUsed") is { } od) windows.Add(new("demand", L.T("隨用隨付", "按量付费", "On-demand"), Pct(od.Num("val") ?? 0, cap), end));
        var facts = new List<Fact>();
        if (c.Get("prepaidBalance")?.Loose("val") is { } cents && cents != 0) facts.Add(BalanceOf(Math.Abs(cents) / 100, "USD"));
        return windows.Count == 0 && facts.Count == 0 ? throw NoPlan("Grok") : Done(c.Str("subscriptionTier") ?? r.Str("subscriptionTier") ?? plan, windows, now, facts);
    }

    // Volcengine Ark, through its official CLI

    public static ProviderSnapshot ParseVolcengine(JsonElement r, DateTimeOffset now)
    {
        if (r.Get("viewer")?.Str("auth_method")?.ToLowerInvariant() == "none") throw SignInFirst("arkcli", Fix.Login);
        var windows = new List<QuotaWindow>();
        string? plan = null;
        foreach (var i in r.List("items"))
        {
            var name = i.Str("product")?.ToLowerInvariant() switch { "coding-plan" => "Coding Plan", "agent-plan" => "Agent Plan", _ => null };
            if (name is null || i.Get("subscribed")?.ValueKind == JsonValueKind.False) continue;
            foreach (var p in i.List("periods"))
            {
                var label = p.Str("label")?.ToLowerInvariant() ?? "";
                var span = label.Contains("week") ? Week : label.Contains("month") ? Month : Hours5;
                if (p.Loose("percent") is not { } pct) continue;
                plan ??= name;
                windows.Add(new($"{name}.{label}", (name == "Coding Plan" ? "" : name + " · ") + L.Window(span), Math.Clamp(pct, 0, 100), p.Date("reset_at"), span));
            }
        }
        return windows.Count == 0 ? throw NoPlan("Coding Plan") : Done(plan, windows, now);
    }

    // Windsurf: the copy of its plan the editor keeps. It is as fresh as the last time Windsurf ran.

    static string WindsurfDb => Folder(Environment.SpecialFolder.ApplicationData, @"Windsurf\User\globalStorage\state.vscdb");

    static Task<ProviderSnapshot> Windsurf() =>
        Parse(Sqlite.Value(WindsurfDb, "SELECT value FROM ItemTable WHERE key = ?", "windsurf.settings.cachedPlanInfo")) is { } r
            ? Task.FromResult(ParseWindsurf(r, DateTimeOffset.Now)) : throw SignInFirst("Windsurf", File.Exists(WindsurfDb) ? Fix.None : Fix.Install);

    public static ProviderSnapshot ParseWindsurf(JsonElement r, DateTimeOffset now)
    {
        var windows = new List<QuotaWindow>();
        foreach (var (key, span) in new[] { ("daily", Day), ("weekly", Week) })
        {
            if (r.Get("quotaUsage") is not { } q) break;
            var (left, reset) = (q.Loose(key + "RemainingPercent"), q.Date(key + "ResetAtUnix"));
            if (left is null && reset is null) continue; // a spent window drops its zero but keeps its reset
            windows.Add(new(key, L.Window(span), Math.Clamp(100 - (left ?? 0), 0, 100), reset, span));
        }
        foreach (var (key, name, label) in new[] { ("messages", "Messages", L.T("提示點數", "提示点数", "Prompt credits")), ("flowActions", "FlowActions", L.T("Flow 操作", "Flow 操作", "Flow actions")), ("flexCredits", "FlexCredits", L.T("彈性點數", "弹性点数", "Flex credits")) })
            if (r.Get("usage") is { } u && u.Loose(key) is > 0 and var total && (u.Loose("used" + name) ?? total - u.Loose("remaining" + name)) is { } used)
                windows.Add(new(key, label, Pct(used, total), r.Date("endTimestamp"), null, Left(Math.Max(0, total - used), total)));
        return Done(r.Str("planName"), windows, now);
    }

    // Kiro CLI

    static IEnumerable<string> KiroDbs => InHome(@".local\share\kiro-cli\data.sqlite3").Append(Folder(Environment.SpecialFolder.LocalApplicationData, @"kiro-cli\data.sqlite3"));

    static async Task<ProviderSnapshot> Kiro()
    {
        foreach (var db in KiroDbs.Where(File.Exists))
        {
            var token = new[] { "kirocli:odic:token", "kirocli:social:token" }.Select(k => Parse(Sqlite.Value(db, "SELECT value FROM auth_kv WHERE key = ?", k))?.Str("access_token")).FirstOrDefault(t => !string.IsNullOrEmpty(t));
            if (token is null) continue;
            var (url, body) = KiroRequest(Sqlite.Value(db, "SELECT value FROM state WHERE key = ?", "api.codewhisperer.profile"));
            var content = new StringContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/x-amz-json-1.0");
            return ParseKiro(await AppSignIn("Kiro CLI", () => Json(HttpMethod.Post, url, token, content, true, ("X-Amz-Target", "AmazonCodeWhispererService.GetUsageLimits"))), DateTimeOffset.Now);
        }
        throw SignInFirst("Kiro CLI", CliClient.Find("kiro-cli") is null ? Fix.Install : Fix.Login);
    }

    /// <summary>The token goes only to the two AWS addresses Kiro itself uses.</summary>
    public static (string Url, string Body) KiroRequest(string? profile)
    {
        if (profile is null) return ("https://codewhisperer.us-east-1.amazonaws.com/", "{}");
        var arn = Parse(profile)?.Str("arn");
        var m = Regex.Match(arn ?? "", @"^arn:[^:]*:codewhisperer:(us-east-1|eu-central-1):[^:]*:profile/.+$");
        return m.Success ? (m.Groups[1].Value == "us-east-1" ? "https://codewhisperer.us-east-1.amazonaws.com/" : "https://q.eu-central-1.amazonaws.com/", JsonSerializer.Serialize(new { profileArn = arn })) : throw Unreadable();
    }

    public static ProviderSnapshot ParseKiro(JsonElement r, DateTimeOffset now)
    {
        foreach (var c in r.List("usageBreakdownList").Where(c => c.Str("resourceType") == "CREDIT"))
            if (c.Loose("usageLimitWithPrecision") is > 0 and var limit && c.Loose("currentUsageWithPrecision") is { } used)
                return Done(null, [new("credits", Credits, Pct(used, limit), c.Date("nextDateReset") ?? r.Date("nextDateReset"), Month, Left(Math.Max(0, limit - used), limit))], now);
        throw Unreadable();
    }

    // Zed: the editor's entry in Windows Credential Manager

    static async Task<ProviderSnapshot> Zed()
    {
        var (user, token) = Secrets.ReadForeign("zed:url=https://zed.dev") ?? throw SignInFirst("Zed");
        return ParseZed(await AppSignIn("Zed", () => Get("https://cloud.zed.dev/client/users/me", null, ("Authorization", $"{user} {token}"))), DateTimeOffset.Now);
    }

    public static ProviderSnapshot ParseZed(JsonElement r, DateTimeOffset now)
    {
        if (r.Get("plan") is not { } plan || plan.Get("usage")?.Get("edit_predictions") is not { } p || p.Num("used") is not { } used) throw Unreadable();
        var label = L.T("編輯預測", "编辑预测", "Edit predictions");
        var name = plan.Str("plan_v3") is { } n ? Title(n) : null;
        if (p.Str("limit") == "unlimited") return Done(name, [], now, [new(label, L.T("不限量", "不限量", "Unlimited"))]);
        if ((p.Get("limit")?.Num("limited") ?? p.Num("limit")) is not { } limit) throw Unreadable();
        return Done(name, [new("predictions", label, limit > 0 ? Pct(used, limit) : 100, plan.Get("subscription_period")?.Date("ended_at"), Month, Left(Math.Max(0, limit - used), limit))], now);
    }

    // JetBrains AI: the IDE's own quota file, or its log when that is newer

    sealed record JetBrainsIde(string QuotaFile, string LogFile);
    const double JetBrainsUnit = 100_000;

    static IEnumerable<JetBrainsIde> JetBrainsIdes()
    {
        foreach (var vendor in new[] { "JetBrains", "Google" })
        {
            var root = new DirectoryInfo(Folder(Environment.SpecialFolder.ApplicationData, vendor));
            if (!root.Exists) continue;
            foreach (var d in root.GetDirectories())
                if (Regex.IsMatch(d.Name, @"^[A-Za-z]+\d{4}\.\d")) // IntelliJIdea2026.2
                    yield return new(Path.Combine(d.FullName, @"options\AIAssistantQuotaManager2.xml"), Folder(Environment.SpecialFolder.LocalApplicationData, $@"{vendor}\{d.Name}\log\idea.log"));
        }
    }

    static Task<ProviderSnapshot> JetBrains()
    {
        var ides = JetBrainsIdes().ToList();
        var ide = ides.Where(i => File.Exists(i.QuotaFile)).MaxBy(i => File.GetLastWriteTimeUtc(i.QuotaFile)) ?? ides.Where(i => File.Exists(i.LogFile)).MaxBy(i => File.GetLastWriteTimeUtc(i.LogFile))
            ?? throw SignInFirst("JetBrains IDE");
        var log = JetBrainsLog(Tail(ide.LogFile, 4 << 20));
        var file = File.Exists(ide.QuotaFile) ? File.GetLastWriteTime(ide.QuotaFile) : DateTime.MinValue;
        if (log is { } l && l.At > file) return Task.FromResult(l.Read(DateTimeOffset.Now));
        if (file == DateTime.MinValue) throw new QuotaException(L.T("JetBrains IDE 還沒有 AI 額度紀錄，請先在 IDE 裡用一次 AI", "JetBrains IDE 还没有 AI 额度记录，请先在 IDE 里用一次 AI", "The JetBrains IDE has no AI quota recorded yet. Use AI in the IDE once."));
        return Task.FromResult(ParseJetBrains(File.ReadAllText(ide.QuotaFile), DateTimeOffset.Now));
    }

    static string Tail(string path, int bytes)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            f.Seek(-Math.Min(bytes, f.Length), SeekOrigin.End);
            return new StreamReader(f).ReadToEnd();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    public static ProviderSnapshot ParseJetBrains(string xml, DateTimeOffset now)
    {
        Dictionary<string, string?> options;
        try { options = XDocument.Parse(xml).Descendants("option").GroupBy(o => (string?)o.Attribute("name") ?? "").ToDictionary(g => g.Key, g => (string?)g.First().Attribute("value")); }
        catch (XmlException) { throw Unreadable(); }
        if (Parse(options.GetValueOrDefault("quotaInfo")) is not { } info) throw Unreadable();
        var q = info.Get("tariffQuota") is { } t && t.Loose("current") is not null && t.Loose("maximum") is not null ? t : info;
        var top = info.Get("topUpQuota");
        return JetBrainsQuota(q.Loose("current") ?? 0, q.Loose("maximum"), q.Loose("available"), top?.Loose("maximum"), top?.Loose("available"), Parse(options.GetValueOrDefault("nextRefill"))?.Date("next"), now);
    }

    static ProviderSnapshot JetBrainsQuota(double used, double? max, double? left, double? topMax, double? topLeft, DateTimeOffset? refill, DateTimeOffset now) =>
        max is not > 0 ? throw Unreadable() : Done(null, [new("ai", L.T("AI 點數", "AI 点数", "AI credits"), Pct(used, max.Value), refill, Month, Left(Math.Max(0, left ?? max.Value - used) / JetBrainsUnit, max.Value / JetBrainsUnit))], now,
            topMax > 0 && topLeft is >= 0 ? [new(TopUp, $"{Math.Min(topLeft.Value, topMax.Value) / JetBrainsUnit:#,0.##}")] : null);

    /// <summary>The newest quota the log records. If the newest one can't be read, an older one is not used: it may be another account's.</summary>
    public static (DateTime At, Func<DateTimeOffset, ProviderSnapshot> Read)? JetBrainsLog(string log)
    {
        const string state = "QuotaManager2Impl - New quota state is: ", next = "QuotaManager2Impl - New quota refill state is: ", junie = "Received message from junie: quota_update:";
        (DateTime At, double Used, double? Max, double? Left, double? TopMax, double? TopLeft)? quota = null;
        DateTimeOffset? refill = null;
        var refillSeen = false;
        foreach (var line in log.Split('\n').Reverse())
        {
            if (!refillSeen && line.Contains(next))
            {
                refillSeen = true;
                if (DateTimeOffset.TryParse(Regex.Match(line, @"next=([^,)\s]+)").Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)) refill = d;
            }
            var (isState, isJunie) = (line.Contains(state) && !line.Contains("AIAssistantForbiddenException"), line.Contains(junie));
            if (quota is null && (isState || isJunie))
            {
                if (line.Length < 23 || !DateTime.TryParseExact(line[..23], "yyyy-MM-dd HH:mm:ss,fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;
                if (isJunie)
                {
                    var j = Parse(line[(line.IndexOf(junie, StringComparison.Ordinal) + junie.Length)..]);
                    double? Amount(string pool, string key) => j?.Get(pool)?.Get(key)?.Loose("amount");
                    if (Amount("tariffQuota", "maximum") is not > 0) return null;
                    quota = (at, Amount("tariffQuota", "current") ?? 0, Amount("tariffQuota", "maximum"), Amount("tariffQuota", "available"), Amount("topUpQuota", "maximum"), Amount("topUpQuota", "available"));
                }
                else
                {
                    double[]? Pool(string name) => Regex.Match(line, name + @"=(?:Quota)?Details\(current=([\d.eE+-]+), maximum=([\d.eE+-]+), available=([\d.eE+-]+)\)") is { Success: true } m
                        ? m.Groups.Values.Skip(1).Select(g => double.TryParse(g.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0).ToArray() : null;
                    if (Pool("tariffQuota") is not { } main || main[1] <= 0) return null;
                    var top = Pool("topUpQuota");
                    quota = (at, main[0], main[1], main[2], top?[1], top?[2]);
                }
            }
            if (quota is not null && refillSeen) break;
        }
        return quota is { } q ? (q.At, now => JetBrainsQuota(q.Used, q.Max, q.Left, q.TopMax, q.TopLeft, refill, now)) : null;
    }
}
