using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QuotaBarWin.Core;

/// <param name="UsesKey">The user pastes an API key; otherwise a signed-in CLI or app on this PC is read.</param>
/// <param name="Cookie">What is pasted is a website's Cookie header, not an API key.</param>
/// <param name="Verified">Checked against a live account. The others are labelled experimental.</param>
public sealed record ProviderDef(string Id, string Name, string Color, bool UsesKey, bool Verified, string Site, Func<Task<ProviderSnapshot>> Fetch, Func<bool> Detected, bool Cookie = false, Func<string>? Hint = null);

/// <summary>
/// The services this app can read. Endpoints and fields follow QuotaBar for macOS
/// (MIT, © 2026 GiantAccel, LLC); see THIRD-PARTY-NOTICES.md.
/// </summary>
public static partial class Providers
{
    public static readonly IReadOnlyList<ProviderDef> All =
    [
        new("codex", "Codex", "#10A37F", false, true, "https://developers.openai.com/codex/cli", CliClient.Codex, () => CliClient.Find("codex") != null),
        new("claude", "Claude", "#D97757", false, true, "https://code.claude.com/docs/en/setup", CliClient.Claude, () => CliClient.Find("claude") != null),
        new("cursor", "Cursor", "#8A8F98", false, false, "https://cursor.com", Cursor, () => File.Exists(CursorDb)),
        new("copilot", "GitHub Copilot", "#8957E5", false, false, "https://cli.github.com", Copilot, () => false), // gh is common without Copilot
        new("antigravity", "Antigravity", "#4285F4", false, true, "https://antigravity.google", Antigravity, () => CliClient.Find("agy") != null),
        new("opencode-go", "OpenCode Go", "#B8893B", true, false, "https://opencode.ai", OpenCodeGo, () => OpenCodeKey() != null),
        Key("zai", "z.ai", "#3B6EF5", "https://z.ai/manage-apikey/apikey-list", k => Glm("https://api.z.ai", k)),
        Key("zhipu", "智谱 GLM", "#2E5BE8", "https://open.bigmodel.cn/usercenter/apikeys", k => Glm("https://open.bigmodel.cn", k)),
        Key("kimi", "Kimi Code", "#5B6CFF", "https://www.kimi.com/code", Kimi),
        Key("minimax", "MiniMax", "#E8425A", "https://platform.minimax.io", async k => ParseMiniMax(await Get("https://api.minimax.io/v1/api/openplatform/coding_plan/remains", k), DateTimeOffset.Now)),
        Key("deepseek", "DeepSeek", "#4D6BFE", "https://platform.deepseek.com/api_keys", async k => ParseDeepSeek(await Get("https://api.deepseek.com/user/balance", k), DateTimeOffset.Now)),
        Key("openrouter", "OpenRouter", "#6566F1", "https://openrouter.ai/settings/keys", OpenRouter),
        Key("siliconflow", "SiliconFlow", "#7C3AED", "https://cloud.siliconflow.com/account/ak", async k => ParseSiliconFlow(await Get("https://api.siliconflow.com/v1/user/info", k), DateTimeOffset.Now)),
        Key("warp", "Warp", "#01A4FF", "https://app.warp.dev", Warp),
        App("grok", "Grok", "#22C55E", "https://grok.com", Grok, () => InHome(@".grok\auth.json").Any(File.Exists)),
        App("windsurf", "Windsurf", "#0B9F8A", "https://windsurf.com", Windsurf, () => File.Exists(WindsurfDb), () => L.T("讀 Windsurf 留在這台電腦的資料，要開啟過 Windsurf 才會更新", "读 Windsurf 留在这台电脑的数据，打开过 Windsurf 才会更新", "Reads what Windsurf keeps on this PC, which changes only when Windsurf runs")),
        App("kiro", "Kiro", "#9046FF", "https://kiro.dev/cli", Kiro, () => KiroDbs.Any(File.Exists)),
        App("zed", "Zed", "#4C7EF3", "https://zed.dev", Zed, () => Secrets.ReadForeign("zed:url=https://zed.dev") != null),
        App("jetbrains", "JetBrains AI", "#D6336C", "https://www.jetbrains.com/ai", JetBrains, () => JetBrainsIdes().Any(i => File.Exists(i.QuotaFile))),
        App("volcengine", "火山方舟", "#2F6BFF", "https://www.volcengine.com/product/ark", async () => ParseVolcengine(Parse(await RunCli("arkcli", "usage plan --format json", "arkcli")) ?? throw Unreadable(), DateTimeOffset.Now), () => CliClient.Find("arkcli") != null),
        Both("cline", "Cline", "#7A5CD6", "https://app.cline.bot", Cline, () => ClineToken() != null),
        Both("kilo", "Kilo Code", "#C9A400", "https://app.kilo.ai", Kilo, () => KiloToken() != null),
        Both("amp", "Amp", "#F34E3F", "https://ampcode.com/settings", Amp, () => CliClient.Find("amp") != null),
        Both("factory", "Factory Droid", "#D15010", "https://app.factory.ai/settings/api-keys", Factory, () => FactoryKey() != null),
        Both("commandcode", "Command Code", "#64748B", "https://commandcode.ai", CommandCode, () => CommandCodeKey() != null),
        Both("nous", "Nous Portal", "#B7791F", "https://portal.nousresearch.com", Nous, () => NousToken() != null, hint: () => L.T("讀 Hermes Agent 的登入。登入每小時到期，執行一次 hermes 就會續期", "读 Hermes Agent 的登录。登录每小时到期，运行一次 hermes 就会续期", "Reads Hermes Agent's sign-in, which lasts an hour. Running hermes renews it")),
        Both("augment", "Augment", "#1AA06D", "https://app.augmentcode.com", Augment, () => CliClient.Find("auggie") != null, cookie: true),
        Both("trae", "Trae CN", "#32B08C", "https://www.trae.cn", Trae, () => TraeApp() != null, cookie: true),
        Key("openai", "OpenAI API", "#0F8F73", "https://platform.openai.com/settings/organization/admin-keys", OpenAI) with { Hint = () => L.T("用組織的 Admin Key（sk-admin-…）可以看到花費；一般 Key 最多只能看到餘額", "用组织的 Admin Key（sk-admin-…）可以看到花费；普通 Key 最多只能看到余额", "An organization Admin key (sk-admin-…) shows spend. An ordinary key shows the balance at most") },
        Key("anthropic", "Claude Platform", "#B85C3E", "https://platform.claude.com/settings/admin-keys", ClaudePlatform) with { Hint = () => L.T("用 Admin API Key（sk-ant-admin…）看本月 API 花費。個人帳號要先建立組織", "用 Admin API Key（sk-ant-admin…）看本月 API 花费。个人账号要先创建组织", "An Admin API key (sk-ant-admin…) shows this month's API spend. An individual account must set up an organization first") },
        Key("manus", "Manus", "#B08968", "https://manus.im", Manus) with { Hint = () => L.T("貼上 manus.im 的工作階段 token（Bearer）", "粘贴 manus.im 的会话 token（Bearer）", "Paste the session token (Bearer) from manus.im") },
        Web("qwen", "Qwen Cloud", "#6A5AE0", "https://home.qwencloud.com/billing/subscription/token-plan-individual", Qwen),
        Web("alibaba", "阿里云百炼", "#FF6A00", "https://bailian.console.aliyun.com/cn-beijing/?tab=model", Alibaba),
        Web("mimo", "Xiaomi MiMo", "#F0702A", "https://mimo.mi.com/platform/console/balance", MiMo),
    ];

    static ProviderDef Key(string id, string name, string color, string site, Func<string, Task<ProviderSnapshot>> fetch) =>
        new(id, name, color, true, false, site, () => fetch(Need(id)), () => Secrets.Read(id) != null);

    /// <summary>Read only from a CLI or app signed in on this PC.</summary>
    static ProviderDef App(string id, string name, string color, string site, Func<Task<ProviderSnapshot>> fetch, Func<bool> detected, Func<string>? hint = null) =>
        new(id, name, color, false, false, site, fetch, detected, false, hint);

    /// <summary>Read from this PC's sign-in, or with something pasted, which is used first.</summary>
    static ProviderDef Both(string id, string name, string color, string site, Func<string?, Task<ProviderSnapshot>> fetch, Func<bool> detected, bool cookie = false, Func<string>? hint = null) =>
        new(id, name, color, true, false, site, () => fetch(Secrets.Read(id)), detected, cookie, hint);

    static ProviderDef Web(string id, string name, string color, string site, Func<string, Task<ProviderSnapshot>> fetch) =>
        new(id, name, color, true, false, site, () => fetch(CookieHeader(Need(id))), () => Secrets.Read(id) != null, true);

    static string Need(string id) => Secrets.Read(id) ?? throw (All.First(p => p.Id == id).Cookie ? new QuotaException(L.T("尚未貼上 Cookie", "尚未粘贴 Cookie", "No Cookie yet"), Fix.Key) : new QuotaException(L.T("尚未填入 API Key", "尚未填写 API Key", "No API key yet"), Fix.Key));

    // HTTP

    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };

    static Task<JsonElement> Get(string url, string? bearer, params (string, string)[] headers) => Send(HttpMethod.Get, url, bearer, null, headers);

    static Task<JsonElement> Send(HttpMethod method, string url, string? bearer, string? json, params (string, string)[] headers) =>
        Json(method, url, bearer, json is null ? null : new StringContent(json, Encoding.UTF8, "application/json"), false, headers);

    static async Task<JsonElement> Json(HttpMethod method, string url, string? bearer, HttpContent? content, bool strict, params (string, string)[] headers) =>
        Parse(await Text(method, url, bearer, content, strict, headers)) ?? throw Unreadable();

    /// <param name="strict">A 403 means the sign-in was refused, not that the account lacks a plan.</param>
    static async Task<string> Text(HttpMethod method, string url, string? bearer, HttpContent? content, bool strict, params (string Name, string Value)[] headers)
    {
        var cookie = headers.Any(h => h.Name == "Cookie");
        using var req = new HttpRequestMessage(method, url);
        req.Headers.UserAgent.ParseAdd("QuotaBarWin/0.5");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (bearer is not null && !req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer)) throw BadKey();
        foreach (var (n, v) in headers) req.Headers.TryAddWithoutValidation(n, v);
        req.Content = content;
        try
        {
            using var res = await Http.SendAsync(req);
            if (res.StatusCode is HttpStatusCode.Unauthorized || (strict || cookie) && res.StatusCode is HttpStatusCode.Forbidden || cookie && (int)res.StatusCode is >= 300 and < 400) throw BadKey();
            if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.PaymentRequired or HttpStatusCode.NotFound)
                throw new QuotaException(L.T("這個帳號沒有可讀取的額度", "这个账号没有可读取的额度", "This account has no quota to read"));
            if (!res.IsSuccessStatusCode) throw new QuotaException(L.T("服務回應錯誤 ", "服务返回错误 ", "The service answered with error ") + (int)res.StatusCode);
            return await res.Content.ReadAsStringAsync();
        }
        catch (HttpRequestException) { throw new QuotaException(L.T("連不上服務，稍後會再試", "连不上服务，稍后会再试", "Could not reach the service. It will be tried again.")); }
        catch (TaskCanceledException) { throw new QuotaException(L.T("讀取逾時，稍後會再試", "读取超时，稍后会再试", "Timed out. It will be tried again.")); }
        catch (FormatException) { throw BadKey(); }
    }

    static QuotaException BadKey() => new(L.T("登入或金鑰已失效", "登录或密钥已失效", "The sign-in or key was refused"), Fix.Key);
    static QuotaException Unreadable() => new(L.T("看不懂服務的回應，格式可能已改變", "看不懂服务的响应，格式可能已改变", "The reply could not be read. Its format may have changed."));
    static ProviderSnapshot Done(string? plan, List<QuotaWindow> windows, DateTimeOffset now, List<Fact>? facts = null) =>
        windows.Count == 0 && facts is not { Count: > 0 } ? throw Unreadable() : new(plan ?? "", windows, now, facts);
    static double Pct(double used, double total) => Math.Clamp(used / total * 100, 0, 100);
    static string Left(double left, double total) => L.T($"剩 {left:#,0.##} / {total:#,0.##}", $"剩 {left:#,0.##} / {total:#,0.##}", $"{left:#,0.##} of {total:#,0.##} left");
    static string Money(double v, string currency) => Currency.Format(v, currency);
    static Fact BalanceOf(double v, string currency) => new(Balance, Money(v, currency), v, currency);
    static string Balance => L.T("餘額", "余额", "Balance");

    // Cursor: the desktop app's own sign-in

    static string CursorDb => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Cursor\User\globalStorage\state.vscdb");

    static async Task<ProviderSnapshot> Cursor()
    {
        var token = Sqlite.Value(CursorDb, "SELECT value FROM ItemTable WHERE key = ?", "cursorAuth/accessToken")?.Trim('"');
        if (string.IsNullOrEmpty(token) || JwtSubject(token) is not { } user)
            throw new QuotaException(L.T("請先在這台電腦登入 Cursor", "请先在这台电脑登录 Cursor", "Sign in to Cursor on this PC first"), File.Exists(CursorDb) ? Fix.None : Fix.Install);
        var cookie = "WorkosCursorSessionToken=" + Uri.EscapeDataString(user + "::" + token);
        try { return ParseCursor(await Get("https://cursor.com/api/usage-summary", null, ("Cookie", cookie)), DateTimeOffset.Now); }
        catch (QuotaException e) when (e.Fix == Fix.Key) { throw new QuotaException(L.T("Cursor 登入已過期，請開啟 Cursor 再試", "Cursor 登录已过期，请打开 Cursor 再试", "Cursor's sign-in has expired. Open Cursor and try again.")); }
    }

    public static string? JwtSubject(string token)
    {
        try
        {
            var part = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '=')));
            return doc.RootElement.Str("sub")?.Split('|')[^1];
        }
        catch (Exception e) when (e is IndexOutOfRangeException or FormatException or JsonException) { return null; }
    }

    public static ProviderSnapshot ParseCursor(JsonElement r, DateTimeOffset now)
    {
        var windows = new List<QuotaWindow>();
        var end = r.Date("billingCycleEnd");
        var month = TimeSpan.FromDays(30);
        if (r.Get("individualUsage")?.Get("plan") is { } p)
        {
            var total = p.Get("breakdown")?.Num("total") ?? p.Num("limit");
            var used = p.Num("used") ?? (p.Num("limit") - p.Num("remaining"));
            if ((p.Num("totalPercentUsed") ?? (total > 0 ? used / total * 100 : null)) is { } pct)
                windows.Add(new("plan", L.T("月度方案", "月度套餐", "Monthly plan"), Math.Clamp(pct, 0, 100), end, month,
                    total > 0 ? $"{Money(pct / 100 * total.Value / 100, "USD")} / {Money(total.Value / 100, "USD")}" : null));
            if (p.Num("apiPercentUsed") is { } api) windows.Add(new("api", L.T("指定模型", "指定模型", "Named models"), Math.Clamp(api, 0, 100), end, month));
        }
        if (r.Get("individualUsage")?.Get("onDemand") is { } o && o.Num("limit") is > 0 and var limit && (o.Num("used") ?? limit - o.Num("remaining")) is { } spent)
            windows.Add(new("demand", L.T("隨用隨付", "按量付费", "On-demand"), Pct(spent, limit), end, month, $"{Money(spent / 100, "USD")} / {Money(limit / 100, "USD")}"));
        return Done(r.Str("membershipType")?.ToUpperInvariant(), windows, now);
    }

    // GitHub Copilot, through the user's own GitHub CLI

    static async Task<ProviderSnapshot> Copilot()
    {
        var gh = CliClient.Find("gh") ?? throw new QuotaException(L.T("找不到 GitHub CLI（gh），請先安裝", "找不到 GitHub CLI（gh），请先安装", "GitHub CLI (gh) not found. Install it first."), Fix.Install);
        if (await CliClient.Run(gh, "api copilot_internal/user", 20) is not { } run) throw new QuotaException(L.T("讀取逾時，稍後會再試", "读取超时，稍后会再试", "Timed out. It will be tried again."));
        JsonElement r;
        try { using var doc = JsonDocument.Parse(run.Output); r = doc.RootElement.Clone(); }
        catch (JsonException) { throw new QuotaException(L.T("GitHub CLI 尚未登入", "GitHub CLI 尚未登录", "GitHub CLI is not signed in"), Fix.Login); }
        if (run.Code == 0) return ParseCopilot(r, DateTimeOffset.Now);
        throw r.Str("status") == "404" ? new QuotaException(L.T("這個 GitHub 帳號沒有 Copilot", "这个 GitHub 账号没有 Copilot", "This GitHub account has no Copilot"))
            : r.Str("status") == "401" ? new QuotaException(L.T("GitHub CLI 的登入已失效", "GitHub CLI 的登录已失效", "GitHub CLI's sign-in was refused"), Fix.Login) : Unreadable();
    }

    public static ProviderSnapshot ParseCopilot(JsonElement r, DateTimeOffset now)
    {
        var reset = r.Date("quota_reset_date_utc", "quota_reset_date", "limited_user_reset_date");
        var month = TimeSpan.FromDays(30);
        var windows = new List<QuotaWindow>();
        var facts = new List<Fact>();
        foreach (var (key, label) in new[] { ("premium_interactions", L.T("進階請求", "高级请求", "Premium requests")), ("chat", L.T("聊天", "聊天", "Chat")), ("completions", L.T("程式碼補全", "代码补全", "Completions")) })
        {
            if (r.Get("quota_snapshots")?.Get(key) is { } s)
            {
                if (s.Get("unlimited")?.ValueKind == JsonValueKind.True) { facts.Add(new(label, L.T("不限量", "不限量", "Unlimited"))); continue; }
                var (total, left) = (s.Loose("entitlement"), s.Loose("remaining"));
                if ((s.Loose("percent_remaining") ?? (total > 0 ? left / total * 100 : null)) is { } pct)
                    windows.Add(new(key, label, Math.Clamp(100 - pct, 0, 100), reset, month, total > 0 && left is { } l ? Left(l, total.Value) : null));
            }
            else if (r.Get("monthly_quotas")?.Loose(key) is > 0 and var t && r.Get("limited_user_quotas")?.Loose(key) is { } l)
                windows.Add(new(key, label, Pct(t - l, t), reset, month, Left(l, t)));
        }
        return Done(r.Str("copilot_plan")?.ToUpperInvariant(), windows, now, facts);
    }

    // Antigravity, only through its official command: Google does not allow other programs to use its sign-in

    static async Task<ProviderSnapshot> Antigravity()
    {
        var agy = CliClient.Find("agy") ?? throw new QuotaException(L.T("找不到 Antigravity CLI（agy），請先安裝", "找不到 Antigravity CLI（agy），请先安装", "Antigravity CLI (agy) not found. Install it first."), Fix.Install);
        var version = await CliClient.Run(agy, "--version", 10);
        if (!Version.TryParse(version?.Output.Trim(), out var v) || v < new Version(1, 5, 22))
            throw new QuotaException(L.T($"Antigravity CLI 版本太舊（{v}），需要 1.5.22 以上。請執行 agy update", $"Antigravity CLI 版本太旧（{v}），需要 1.5.22 以上。请执行 agy update", $"Antigravity CLI {v} is too old; 1.5.22 or later is needed. Run agy update."));
        if (await CliClient.Run(agy, "usage --json", 90) is not { Code: 0 } run) throw new QuotaException(L.T("Antigravity 沒有回傳額度，請確認已登入", "Antigravity 没有返回额度，请确认已登录", "Antigravity reported no usage. Check that it is signed in."));
        try { using var doc = JsonDocument.Parse(run.Output); return ParseAntigravity(doc.RootElement, DateTimeOffset.Now); }
        catch (JsonException) { throw Unreadable(); }
    }

    public static ProviderSnapshot ParseAntigravity(JsonElement r, DateTimeOffset now)
    {
        var windows = new List<QuotaWindow>();
        foreach (var g in r.Get("command")?.Get("data")?.List("groups") ?? [])
        {
            var name = Regex.Replace(g.Str("name") ?? "", @"\s+models$", "", RegexOptions.IgnoreCase);
            foreach (var b in g.List("buckets"))
            {
                var span = (b.Str("window") ?? b.Str("id"))?.ToLowerInvariant() switch
                {
                    { } w when w.EndsWith("weekly") || w.EndsWith("week") => TimeSpan.FromDays(7),
                    { } w when w.EndsWith("daily") || w.EndsWith("day") => TimeSpan.FromDays(1),
                    { } w when Regex.Match(w, @"(\d+)h$") is { Success: true } m => TimeSpan.FromHours(int.Parse(m.Groups[1].Value)),
                    _ => TimeSpan.Zero,
                };
                if (span == TimeSpan.Zero || b.Num("remaining_fraction") is not { } left || b.Get("disabled")?.ValueKind == JsonValueKind.True) continue;
                windows.Add(new($"{name}.{span.TotalHours}", $"{L.Window(span)} · {name}", Math.Clamp(100 - left * 100, 0, 100), b.Date("reset_time"), span));
            }
        }
        return Done(null, windows, now);
    }

    // OpenCode Go

    static string? OpenCodeKey()
    {
        foreach (var dir in new[] { @".local\share\opencode", @".config\opencode" })
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), dir, "auth.json")));
                if (doc.RootElement.Get("opencode-go")?.Str("key") is { Length: > 0 } k) return k;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return null;
    }

    static async Task<ProviderSnapshot> OpenCodeGo() =>
        ParseOpenCode(await Get("https://opencode.ai/zen/go/v1/usage", Secrets.Read("opencode-go") ?? OpenCodeKey() ?? Need("opencode-go")), DateTimeOffset.Now);

    public static ProviderSnapshot ParseOpenCode(JsonElement r, DateTimeOffset now)
    {
        var root = r.Get("usage") ?? r;
        var windows = new List<QuotaWindow>();
        foreach (var (key, days) in new[] { ("rolling", 0), ("weekly", 7), ("monthly", 30) })
            if ((root.Get(key) ?? root.Get(key + "Usage") ?? root.Get(key + "_usage")) is { } w && w.Loose("percent", "percentUsed", "usage_percent", "used_percent") is { } pct)
                windows.Add(new(key, days == 0 ? L.T("滾動視窗", "滚动窗口", "Rolling") : L.Window(TimeSpan.FromDays(days)), Math.Clamp(pct, 0, 100),
                    w.Date("resetsAt", "reset_at") ?? (w.Loose("resetInSec", "reset_in_sec") is { } s ? now.AddSeconds(s) : null), days == 0 ? null : TimeSpan.FromDays(days)));
        return Done(null, windows, now);
    }

    // z.ai and Zhipu GLM

    static async Task<ProviderSnapshot> Glm(string host, string key) => ParseGlm(await Get(host + "/api/monitor/usage/quota/limit", key), DateTimeOffset.Now);

    public static ProviderSnapshot ParseGlm(JsonElement r, DateTimeOffset now)
    {
        var limits = r.Get("data")?.List("limits").ToList();
        if (limits is not { Count: > 0 }) throw new QuotaException(L.T("這個金鑰的帳號沒有 Coding Plan 用量", "这个 Key 的账号没有 Coding Plan 用量", "This key's account has no Coding Plan usage"));
        var windows = new List<QuotaWindow>();
        foreach (var l in limits)
        {
            var mcp = l.Str("type") == "TIME_LIMIT";
            var minutes = mcp && l.Num("unit") == 5 && l.Num("number") == 1 ? 43200 : (l.Num("number") ?? 0) * (l.Num("unit") switch { 1 => 1440, 3 => 60, 5 => 1, 6 => 10080, _ => 0 });
            TimeSpan? span = minutes > 0 ? TimeSpan.FromMinutes(minutes) : null;
            var total = l.Num("usage");
            if ((total > 0 && l.Num("currentValue") is { } c ? c / total * 100 : l.Num("percentage")) is not { } pct) continue;
            windows.Add(new($"{l.Str("type")}.{minutes}", mcp ? L.T("MCP 呼叫", "MCP 调用", "MCP calls") : L.Window(span), Math.Clamp(pct, 0, 100), l.Date("nextResetTime"), span,
                total is { } t && l.Num("remaining") is { } left ? Left(left, t) : null));
        }
        return Done(r.Get("data")?.Str("level")?.ToUpperInvariant(), windows, now);
    }

    // Kimi Code: a key belongs to either the China or the global edition; the other one answers 401

    static async Task<ProviderSnapshot> Kimi(string key)
    {
        JsonElement r;
        try { r = await Get("https://api.kimi.com/coding/v1/usages", key); }
        catch (QuotaException e) when (e.Fix == Fix.Key) { r = await Get("https://api.kimi.ai/coding/v1/usages", key); }
        return ParseKimi(r, DateTimeOffset.Now);
    }

    public static ProviderSnapshot ParseKimi(JsonElement r, DateTimeOffset now)
    {
        var windows = new List<QuotaWindow>();
        void Add(JsonElement? e, TimeSpan? span)
        {
            if (e is not { } d || !(d.Loose("limit") > 0) || windows.Any(w => span is not null && w.Length == span)) return;
            var limit = d.Loose("limit")!.Value;
            if ((d.Loose("used") ?? limit - d.Loose("remaining")) is { } used)
                windows.Add(new(span?.ToString() ?? "rate" + windows.Count, L.Window(span), Pct(used, limit), d.Date("resetTime", "resetAt", "reset_time", "reset_at"), span));
        }
        foreach (var l in r.List("limits"))
        {
            var w = l.Get("window");
            var hours = (w?.Loose("duration") ?? 0) * (w?.Str("timeUnit") switch { "TIME_UNIT_MINUTE" => 1 / 60.0, "TIME_UNIT_HOUR" => 1, "TIME_UNIT_DAY" => 24, "TIME_UNIT_WEEK" => 168, _ => 0 });
            Add(l.Get("detail") ?? l, hours > 0 ? TimeSpan.FromHours(hours) : null);
        }
        Add(r.Get("usage"), TimeSpan.FromDays(7));
        return Done(null, windows.OrderBy(w => w.Length ?? TimeSpan.MaxValue).ToList(), now);
    }

    // MiniMax

    public static ProviderSnapshot ParseMiniMax(JsonElement r, DateTimeOffset now)
    {
        var root = r.Get("data") ?? r;
        if ((r.Get("base_resp") ?? root.Get("base_resp"))?.Num("status_code") is { } code and not 0) throw code is 1004 or 2049 ? BadKey() : Unreadable();
        var windows = new List<QuotaWindow>();
        foreach (var m in root.List("model_remains").OrderBy(m => m.Str("model_name") == "general" ? 0 : 1).Take(3))
        {
            var name = m.Str("model_name") is { } n and not "general" ? n + " · " : "";
            TimeSpan? span = m.Num("end_time") - m.Num("start_time") is > 0 and var ms ? TimeSpan.FromMilliseconds(ms) : null;
            foreach (var (kind, length, reset) in new[] { ("interval", span, m.Date("end_time")), ("weekly", TimeSpan.FromDays(7), m.Date("weekly_end_time")) })
            {
                var (total, left) = (m.Num($"current_{kind}_total_count"), m.Num($"current_{kind}_usage_count")); // the count is what is left, despite its name
                if (m.Num($"current_{kind}_status") == 3) continue; // unlimited
                if ((m.Num($"current_{kind}_remaining_percent") ?? (total > 0 ? left / total * 100 : null)) is not { } pct) continue;
                windows.Add(new($"{name}{kind}", name + L.Window(length), Math.Clamp(100 - pct, 0, 100), reset, length, total > 0 && left is { } l ? Left(l, total.Value) : null));
            }
        }
        return Done(null, windows, now);
    }

    // Balances

    public static ProviderSnapshot ParseDeepSeek(JsonElement r, DateTimeOffset now) => Done(null, [], now,
        r.List("balance_infos").Where(b => b.Loose("total_balance") is not null).Select(b => BalanceOf(b.Loose("total_balance")!.Value, b.Str("currency") ?? "")).ToList());

    public static ProviderSnapshot ParseSiliconFlow(JsonElement r, DateTimeOffset now) =>
        r.Get("data")?.Loose("totalBalance") is { } b ? Done(null, [], now, [BalanceOf(b, "USD")]) : throw (r.Loose("code") == 30014 ? BadKey() : Unreadable());

    static async Task<ProviderSnapshot> OpenRouter(string key)
    {
        var info = await Get("https://openrouter.ai/api/v1/key", key);
        JsonElement? credits = null;
        try { credits = await Get("https://openrouter.ai/api/v1/credits", key); } catch (QuotaException) { } // some keys may not read the account
        return ParseOpenRouter(info, credits, DateTimeOffset.Now);
    }

    public static ProviderSnapshot ParseOpenRouter(JsonElement key, JsonElement? credits, DateTimeOffset now)
    {
        var windows = new List<QuotaWindow>();
        var facts = new List<Fact>();
        if (credits?.Get("data") is { } c && c.Loose("total_credits") is { } total && c.Loose("total_usage") is { } used) facts.Add(BalanceOf(Math.Max(0, total - used), "USD"));
        if (key.Get("data") is { } k)
        {
            if (k.Loose("limit") is > 0 and var limit && k.Loose("limit_remaining") is { } left)
                windows.Add(new("key", L.T("金鑰額度", "密钥额度", "Key limit"), Pct(limit - left, limit), k.Date("limit_reset"), null, $"{Money(limit - left, "USD")} / {Money(limit, "USD")}"));
            foreach (var (f, label) in new[] { ("usage_daily", L.T("今日花費", "今日花费", "Spent today")), ("usage_monthly", L.T("本月花費", "本月花费", "Spent this month")) })
                if (k.Loose(f) is { } v) facts.Add(new(label, Money(v, "USD")));
        }
        return Done(null, windows, now, facts);
    }

    // Warp

    static async Task<ProviderSnapshot> Warp(string key)
    {
        const string query = "query GetRequestLimitInfo($requestContext: RequestContext!) { user(requestContext: $requestContext) { __typename ... on UserOutput { user { requestLimitInfo { isUnlimited nextRefreshTime requestLimit requestsUsedSinceLastRefresh } } } } }";
        var os = Environment.OSVersion.Version.ToString();
        var body = JsonSerializer.Serialize(new { query, operationName = "GetRequestLimitInfo", variables = new { requestContext = new { clientContext = new { }, osContext = new { category = "Windows", name = "Windows", version = os } } } });
        return ParseWarp(await Send(HttpMethod.Post, "https://app.warp.dev/graphql/v2?op=GetRequestLimitInfo", key, body), DateTimeOffset.Now);
    }

    public static ProviderSnapshot ParseWarp(JsonElement r, DateTimeOffset now)
    {
        if (r.Get("data")?.Get("user")?.Get("user")?.Get("requestLimitInfo") is not { } i) throw r.List("errors").Any() ? BadKey() : Unreadable();
        var label = L.T("點數", "点数", "Credits");
        if (i.Get("isUnlimited")?.ValueKind == JsonValueKind.True) return Done(null, [], now, [new(label, L.T("不限量", "不限量", "Unlimited"))]);
        return i.Loose("requestLimit") is > 0 and var limit && i.Loose("requestsUsedSinceLastRefresh") is { } used
            ? Done(null, [new("credits", label, Pct(used, limit), i.Date("nextRefreshTime"), null, Left(Math.Max(0, limit - used), limit))], now) : throw Unreadable();
    }
}
