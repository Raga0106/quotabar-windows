using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QuotaBarWin.Core;

/// <summary>Services read with something the user pastes: an API key, a token or a site's Cookie header.</summary>
public static partial class Providers
{
    /// <summary>A pasted "Cookie: a=1; b=2" as the header's value.</summary>
    public static string CookieHeader(string raw)
    {
        var v = Regex.Replace(raw.Trim(), @"^cookie:\s*", "", RegexOptions.IgnoreCase).ReplaceLineEndings("").Trim();
        return v.Contains('=') ? v : throw new QuotaException(L.T("這裡要貼的是網站的 Cookie，不是 API Key", "这里要粘贴的是网站的 Cookie，不是 API Key", "This needs the site's Cookie, not an API key"), Fix.Key);
    }

    static string? CookieValue(string cookie, string name) =>
        cookie.Split(';').Select(p => p.Trim().Split('=', 2)).FirstOrDefault(p => p.Length == 2 && p[0] == name)?[1];

    /// <summary>A bare token, also from an "Authorization: Bearer …" line.</summary>
    public static string Token(string raw) => Regex.Replace(raw.Trim(), @"^(authorization\s*:\s*)?bearer\s+", "", RegexOptions.IgnoreCase);

    static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { } v && v.Trim() != "" ? v.Trim() : null;

    /// <summary>Uses what was pasted, else this PC's sign-in, whose refusal is said to be that app's to fix.</summary>
    static Task<ProviderSnapshot> With(string? pasted, string? local, string app, Func<string, Task<ProviderSnapshot>> read) =>
        pasted is not null ? read(Token(pasted)) : local is not null ? AppSignIn(app, () => read(local)) : throw new QuotaException(L.T($"請登入 {app}，或填入金鑰", $"请登录 {app}，或填写密钥", $"Sign in to {app}, or enter a key"), Fix.Key);

    static async Task<JsonElement?> Try(Func<Task<JsonElement>> read) { try { return await read(); } catch (QuotaException) { return null; } }

    // Cline

    static string? ClineToken() => FirstOf(InHome(@".cline\data\settings\providers.json"), PickCline);

    public static string? PickCline(JsonElement r)
    {
        var s = r.Get("providers")?.Get("cline")?.Get("settings");
        return s?.Get("auth")?.Str("accessToken") is { Length: > 0 } t ? t.StartsWith("workos:") ? t : "workos:" + t : s?.Str("apiKey") ?? s?.Get("auth")?.Str("apiKey");
    }

    static Task<ProviderSnapshot> Cline(string? pasted) => With(pasted, ClineToken(), "Cline", async k => ParseCline(await Get("https://api.cline.bot/api/v1/users/me/plan/usage-limits", k), DateTimeOffset.Now));

    public static ProviderSnapshot ParseCline(JsonElement r, DateTimeOffset now)
    {
        if (!r.True("success") || r.Get("data")?.Get("limits") is null) throw Unreadable();
        var windows = new List<QuotaWindow>();
        foreach (var (type, span) in new[] { ("five_hour", Hours5), ("weekly", Week), ("monthly", Month) })
            foreach (var l in r.Get("data")!.Value.List("limits").Where(l => l.Str("type") == type).Take(1))
                if (l.Loose("percentUsed") is { } pct) windows.Add(new(type, L.Window(span), Math.Clamp(pct, 0, 100), l.Date("resetsAt"), span));
        return windows.Count == 0 ? throw NoPlan("ClinePass") : Done("ClinePass", windows, now);
    }

    // Kilo Code

    static string? KiloToken() => FirstOf(InHome(@".local\share\kilo\auth.json"), r => r.Get("kilo")?.Str("access"));

    static Task<ProviderSnapshot> Kilo(string? pasted) => With(pasted, KiloToken(), "Kilo", async k =>
        ParseKilo(await Json(HttpMethod.Get, "https://app.kilo.ai/api/trpc/user.getCreditBlocks,kiloPass.getState?batch=1&input=" + Uri.EscapeDataString("""{"0":{"json":null},"1":{"json":null}}"""), k, null, true), DateTimeOffset.Now));

    public static ProviderSnapshot ParseKilo(JsonElement r, DateTimeOffset now)
    {
        if (r.ValueKind != JsonValueKind.Array) throw Unreadable();
        var entries = r.EnumerateArray().ToList();
        if (entries.FirstOrDefault(e => e.Get("error") is not null) is { ValueKind: JsonValueKind.Object } bad)
            throw Regex.IsMatch(bad.GetRawText(), "unauthorized|forbidden", RegexOptions.IgnoreCase) ? BadKey() : Unreadable();
        JsonElement? Payload(int i) => i < entries.Count && entries[i].Get("result") is { } x ? x.Get("data")?.Get("json") ?? x.Get("data") ?? x.Get("json") : null;
        var windows = new List<QuotaWindow>();
        var facts = new List<Fact>();
        if (Payload(0) is { } c)
        {
            const double unit = 1_000_000;
            var blocks = c.List("creditBlocks").ToList();
            var left = blocks.Count > 0 ? blocks.Sum(b => b.Loose("balance_mUsd") ?? 0) / unit : c.Loose("totalBalance_mUsd") / unit;
            var total = blocks.Sum(b => b.Loose("amount_mUsd") ?? 0) / unit;
            if (left is { } l && total > 0) windows.Add(new("credits", Credits, Pct(total - l, total), null, null, Spent(Math.Max(0, total - l), total)));
            else if (left is { } only) facts.Add(BalanceOf(Math.Max(0, only), "USD"));
        }
        var pass = Payload(1)?.Get("subscription") is { ValueKind: JsonValueKind.Object } s ? s : (JsonElement?)null;
        if (pass?.Loose("currentPeriodBaseCreditsUsd") is { } b0)
        {
            var (used, total) = (pass.Value.Loose("currentPeriodUsageUsd") ?? 0, b0 + (pass.Value.Loose("currentPeriodBonusCreditsUsd") ?? 0));
            windows.Add(new("pass", "Kilo Pass", total > 0 ? Pct(used, total) : 100, pass.Value.Date("nextBillingAt", "nextRenewalAt", "renewsAt", "renewAt"), Month, Spent(used, total)));
        }
        return Done(pass is null ? null : pass.Value.Str("tier") switch { "tier_19" => "Kilo Pass Starter", "tier_49" => "Kilo Pass Pro", "tier_199" => "Kilo Pass Expert", _ => "Kilo Pass" }, windows, now, facts);
    }

    // Amp answers with the text its CLI prints

    static async Task<ProviderSnapshot> Amp(string? pasted)
    {
        if ((pasted ?? Env("AMP_API_KEY")) is not { } key) return ParseAmp(await RunCli("amp", "usage", "Amp"), DateTimeOffset.Now);
        var r = await Send(HttpMethod.Post, "https://ampcode.com/api/internal?userDisplayBalanceInfo", Token(key), """{"method":"userDisplayBalanceInfo","params":{}}""");
        return r.True("ok") && r.Get("result")?.Str("displayText") is { } text ? ParseAmp(text, DateTimeOffset.Now) : throw (r.Get("error")?.Str("code") == "auth-required" ? BadKey() : Unreadable());
    }

    public static ProviderSnapshot ParseAmp(string text, DateTimeOffset now)
    {
        text = text.Replace("**", "");
        const string N = @"([0-9][0-9,]*(?:\.[0-9]+)?)";
        const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.Multiline;
        double Num(Group g) => double.TryParse(g.Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        DateTimeOffset Renews(Group count, Group unit) => unit.Value.StartsWith("month", StringComparison.OrdinalIgnoreCase) ? now.AddMonths((int)Math.Min(1200, Num(count))) : now.AddDays(Math.Min(9999, Num(count)));
        var windows = new List<QuotaWindow>();
        var facts = new List<Fact>();
        string? plan = null;
        const string renew = @"resets\s+upon\s+renewal\s+in\s+([0-9][0-9,]*)\s+(days?|months?)\b";
        if (Regex.Match(text, $@"^\s*Amp\s+([^\r\n]+?)\s+Tier:\s*agent\s+usage\s+\${N}\s+of\s+\${N}\s+remaining\b([^\r\n]*?){renew}", O) is { Success: true } t && Num(t.Groups[3]) > 0)
        {
            plan = t.Groups[1].Value;
            var (left, total) = (Num(t.Groups[2]), Num(t.Groups[3]));
            var days = Regex.Match(t.Groups[4].Value, @"period\s+(\d{4}-\d\d-\d\d)\s+to\s+(\d{4}-\d\d-\d\d)");
            DateTimeOffset? D(int i) => DateTimeOffset.TryParse(days.Groups[i].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
            var (from, to) = (D(1), D(2));
            var (reset, span) = (to ?? Renews(t.Groups[5], t.Groups[6]), to - from);
            windows.Add(new("agent", L.T("Agent 用量", "Agent 用量", "Agent usage"), Pct(total - left, total), reset, span, Spent(total - left, total)));
            if (Regex.Match(t.Groups[4].Value, $@"orb\s+usage\s+{N}h\s+of\s+{N}h", O) is { Success: true } o && Num(o.Groups[2]) > 0)
                windows.Add(new("orb", L.T("Orb 時數", "Orb 时长", "Orb hours"), Pct(Num(o.Groups[2]) - Num(o.Groups[1]), Num(o.Groups[2])), reset, span, Left(Num(o.Groups[1]), Num(o.Groups[2]))));
        }
        else if (Regex.Match(text, $@"^\s*(?:Subscription\s+(.+?)|Amp\s+(.+?)\s+Subscription):\s*{N}\s*%\s+other\s+usage\s+and\s+{N}\s*%\s+orb\s+usage\s+remaining\s*-\s*{renew}", O) is { Success: true } s)
        {
            plan = s.Groups[1].Success ? s.Groups[1].Value : s.Groups[2].Value;
            var reset = Renews(s.Groups[5], s.Groups[6]);
            windows.Add(new("other", L.T("其他用量", "其他用量", "Other usage"), Math.Clamp(100 - Num(s.Groups[3]), 0, 100), reset));
            windows.Add(new("orb", L.T("Orb 用量", "Orb 用量", "Orb usage"), Math.Clamp(100 - Num(s.Groups[4]), 0, 100), reset));
        }
        if (Regex.Match(text, $@"^\s*Amp Free:\s*\$?{N}\s*/\s*\$?{N}\s+remaining(?:\s*\(replenishes\s*\+\$?{N}\s*/\s*hour\))?", O) is { Success: true } f && Num(f.Groups[2]) > 0)
        {
            var (used, total, hourly) = (Math.Max(0, Num(f.Groups[2]) - Num(f.Groups[1])), Num(f.Groups[2]), Num(f.Groups[3]));
            windows.Add(new("free", "Amp Free", Pct(used, total), hourly > 0 && used > 0 ? now.AddHours(used / hourly) : null, null, Spent(used, total)));
            plan ??= "Amp Free";
        }
        else if (Regex.Match(text, $@"^\s*Amp Free:\s*{N}\s*%\s+remaining", O) is { Success: true } p)
        {
            windows.Add(new("free", "Amp Free", Math.Clamp(100 - Num(p.Groups[1]), 0, 100), null, Day));
            plan ??= "Amp Free";
        }
        if (Regex.Match(text, $@"^\s*Individual credits:\s*\$?{N}\s+remaining", O) is { Success: true } i) facts.Add(new(L.T("個人餘額", "个人余额", "Individual credits"), Money(Num(i.Groups[1]), "USD")));
        foreach (Match w in Regex.Matches(text, $@"^\s*Workspace\s+(.+?):\s*(?:\$?{N}\s+remaining|usage\s+paid\s+by\s+your\s+enterprise)", O))
            facts.Add(new(L.T("工作區 ", "工作区 ", "Workspace ") + w.Groups[1].Value, w.Groups[2].Success ? Money(Num(w.Groups[2]), "USD") : L.T("由企業支付", "由企业支付", "Paid by your enterprise")));
        if (windows.Count == 0 && facts.Count == 0 && !text.Contains("Signed in as") && Regex.IsMatch(text, @"log ?in|sign in", O)) throw SignInFirst("Amp", Fix.Login);
        return Done(plan, windows, now, facts);
    }

    // Factory Droid

    static string? FactoryKey() => Env("FACTORY_API_KEY") ?? InHome(@".factory\.env").Where(File.Exists).Select(f => { try { return DotEnv(File.ReadAllText(f), "FACTORY_API_KEY"); } catch (IOException) { return null; } }).FirstOrDefault(k => k is not null);

    public static string? DotEnv(string text, string name) =>
        Regex.Match(text, $@"^\s*(?:export\s+)?{name}\s*=\s*(['""]?)([^\r\n]*?)\1\s*$", RegexOptions.Multiline) is { Success: true } m && m.Groups[2].Value != "" ? m.Groups[2].Value : null;

    static Task<ProviderSnapshot> Factory(string? pasted) => With(pasted, FactoryKey(), "Factory", async key =>
    {
        const string api = "https://api.factory.ai";
        var me = await Json(HttpMethod.Get, api + "/api/app/auth/me", key, null, true, ("x-factory-client", "web-app"));
        var limits = await Try(() => Get(api + "/api/billing/limits", key));
        var usage = limits?.True("usesTokenRateLimitsBilling") == true ? (JsonElement?)null
            : await Get(api + "/api/organization/subscription/usage?useCache=true" + (me.Get("userProfile")?.Str("id") is { } id ? "&userId=" + Uri.EscapeDataString(id) : ""), key);
        return ParseFactory(me, limits, usage, DateTimeOffset.Now);
    });

    public static ProviderSnapshot ParseFactory(JsonElement me, JsonElement? limits, JsonElement? usage, DateTimeOffset now)
    {
        var sub = me.Get("organization")?.Get("subscription");
        var plan = sub?.Get("orbSubscription")?.Get("plan")?.Str("name") ?? (sub?.Str("factoryTier") is { } t ? Title(t) : null);
        var windows = new List<QuotaWindow>();
        var facts = new List<Fact>();
        if (limits is { } l && l.True("usesTokenRateLimitsBilling") && l.Get("limits") is { } pools)
        {
            foreach (var pool in new[] { "standard", "core" })
            {
                if (pools.Get(pool) is not { } p) continue;
                var rows = new[] { ("fiveHour", Hours5), ("weekly", Week), ("monthly", Month) }.Where(x => p.Get(x.Item1)?.Loose("usedPercent") is not null).ToList();
                if (pool == "core" && !rows.Any(x => p.Get(x.Item1)!.Value.Loose("usedPercent") > 0)) continue; // shown once it has been drawn on
                foreach (var (key, span) in rows)
                {
                    var w = p.Get(key)!.Value;
                    var end = w.Date("windowEnd");
                    var reset = w.Loose("secondsRemaining") is > 0 and var s ? now.AddSeconds(s) : end > now ? end : null;
                    // A short window that has run out keeps its last figure; Factory's own page shows it as reset.
                    windows.Add(new($"{pool}.{key}", (pool == "core" ? "Core · " : "") + L.Window(span), reset is null && end is not null ? 0 : Math.Clamp(w.Loose("usedPercent")!.Value, 0, 100), reset, span));
                }
            }
            if (l.Loose("extraUsageBalanceCents") is > 0 and var cents) facts.Add(new(L.T("額外用量餘額", "额外用量余额", "Extra usage balance"), Money(cents / 100, "USD")));
        }
        else if (usage?.Get("usage") is { } u)
            foreach (var (key, label) in new[] { ("standard", L.T("標準 Token", "标准 Token", "Standard tokens")), ("premium", L.T("進階 Token", "高级 Token", "Premium tokens")) })
            {
                if (u.Get(key) is not { } p) continue;
                var (used, total, ratio) = (p.Loose("userTokens") ?? 0, p.Loose("totalAllowance") ?? 0, p.Loose("usedRatio"));
                if (total > 1e12) { facts.Add(new(label, L.T("不限量", "不限量", "Unlimited"))); continue; }
                if (ratio == 0 && used > 0 && total > 0) ratio = null; // a zero beside real use is not believed
                if ((ratio is { } r ? r is >= -0.001 and <= 1.001 ? r * 100 : r : total > 0 ? used / total * 100 : (double?)null) is { } pct)
                    windows.Add(new(key, label, Math.Clamp(pct, 0, 100), u.Date("endDate"), Month, total > 0 ? $"{used:#,0} / {total:#,0}" : null));
            }
        return Done(plan, windows, now, facts);
    }

    // Command Code

    static string? CommandCodeKey() => FirstOf(InHome(@".commandcode\auth.json"), r => r.Str("apiKey"));

    static Task<ProviderSnapshot> CommandCode(string? pasted) => With(pasted, CommandCodeKey(), "Command Code", async key =>
    {
        const string api = "https://api.commandcode.ai";
        var prefix = "/v1";
        JsonElement credits;
        try { credits = await Get(api + prefix + "/billing/credits", key); }
        catch (QuotaException e) when (e.Fix != Fix.Key) { credits = await Get(api + (prefix = "/alpha") + "/billing/credits", key); }
        return ParseCommandCode(credits, await Try(() => Get(api + prefix + "/billing/subscriptions", key)), DateTimeOffset.Now);
    });

    public static ProviderSnapshot ParseCommandCode(JsonElement r, JsonElement? subscription, DateTimeOffset now)
    {
        if (r.Get("credits") is not { } c || c.Loose("monthlyCredits") is not { } left) throw Unreadable();
        var windows = new List<QuotaWindow>();
        var facts = new List<Fact>();
        foreach (var (key, span) in new[] { ("fiveHour", Hours5), ("weekly", Week) })
            if ((r.Get("windowLimits") ?? c.Get("windowLimits"))?.Get(key) is { } w && w.Loose("cap") is > 0 and var cap)
                windows.Add(new(key, L.Window(span), Pct(w.Loose("used") ?? 0, cap), w.Date("resetAt") ?? (w.Loose("resetAt") is > 0 and var s ? DateTimeOffset.FromUnixTimeSeconds((long)s) : null), span, Spent(w.Loose("used") ?? 0, cap)));
        var plan = subscription?.True("success") == true ? subscription.Value.Get("data") : null;
        var id = plan?.Str("planId")?.ToLowerInvariant();
        var (name, usd) = id switch
        {
            "individual-go" or "individual-go-v1" => ("Go", 10), "individual-goat" => ("GOAT", 70), "individual-pro" => ("Pro", 30), "individual-pro-v1" => ("Pro", 80),
            "individual-max" => ("Max", 150), "individual-ultra" => ("Ultra", 300), _ => (id, 0.0),
        };
        var granted = c.Loose("monthlyCreditsGranted") is > 0 and var g ? g : usd;
        if (granted > 0) windows.Add(new("monthly", Monthly, Pct(granted - left, granted), plan?.Date("currentPeriodEnd"), Month, Spent(Math.Clamp(granted - left, 0, granted), granted)));
        else facts.Add(new(L.T("本月剩餘", "本月剩余", "Left this month"), Money(left, "USD")));
        if (c.Loose("purchasedCredits") is > 0 and var bought) facts.Add(new(TopUp, Money(bought, "USD")));
        return Done(name, windows, now, facts);
    }

    // Nous Portal, with the hour-long token Hermes Agent keeps. Renewing it here would sign Hermes out.

    public sealed record NousAuth(string Token, string Portal, DateTimeOffset? Expires);

    static NousAuth? NousToken()
    {
        var homes = Env("HERMES_HOME") is { } h ? [Environment.ExpandEnvironmentVariables(h)] : InHome(".hermes").Prepend(Folder(Environment.SpecialFolder.LocalApplicationData, "hermes"));
        var found = homes.SelectMany(d => new[] { Path.Combine(d, "auth.json"), Path.Combine(d, @"shared\nous_auth.json") }).Select(ReadJson).Select(j => j is { } r ? PickNous(r) : null).OfType<NousAuth>().ToList();
        return found.FirstOrDefault(a => !(a.Expires <= DateTimeOffset.Now)) ?? found.FirstOrDefault();
    }

    public static NousAuth? PickNous(JsonElement r)
    {
        var state = r.Get("providers")?.Get("nous") ?? r.Get("credential_pool")?.List("nous").Where(x => x.Str("access_token") is not null).Cast<JsonElement?>().MaxBy(x => (x!.Value.Date("agent_key_expires_at"), x.Value.Date("expires_at"))) ?? r;
        if (state.Str("access_token") is not { Length: > 0 } token) return null;
        // Only Nous's own site may be sent the token, whatever the file says.
        var portal = Uri.TryCreate(state.Str("portal_base_url"), UriKind.Absolute, out var u) && u.Scheme == "https" && (u.Host == "nousresearch.com" || u.Host.EndsWith(".nousresearch.com")) ? $"https://{u.Host}" : "https://portal.nousresearch.com";
        return new(token, portal, state.Date("expires_at"));
    }

    static async Task<ProviderSnapshot> Nous(string? pasted)
    {
        var auth = pasted is not null ? new NousAuth(Token(pasted), "https://portal.nousresearch.com", null) : NousToken();
        if (auth?.Expires <= DateTimeOffset.Now.AddSeconds(30)) throw Expired("Hermes");
        return await With(pasted, auth?.Token, "Hermes", async k => ParseNous(await Get(auth!.Portal + "/api/oauth/account", k), DateTimeOffset.Now));
    }

    public static ProviderSnapshot ParseNous(JsonElement r, DateTimeOffset now)
    {
        if (r.ValueKind != JsonValueKind.Object || r.Get("error") is not null) throw Unreadable();
        var (sub, access) = (r.Get("subscription"), r.Get("paid_service_access"));
        var windows = new List<QuotaWindow>();
        var facts = new List<Fact>();
        foreach (var g in r.Get("usage_window")?.List("gauges") ?? [])
        {
            if (g.Str("id") is not { } id || windows.Any(w => w.Key == id) || g.Str("scope") is not ("all" or "top_tier") || g.Num("used_bp") is not (>= 0 and <= 10000 and var used) || used != Math.Floor(used)) continue;
            TimeSpan? span = g.Str("scope") == "all" ? id switch { "day" => Day, "week" => Week, "month" => Month, _ => null } : null;
            windows.Add(new(id, span is null ? id == "top_tier" ? L.T("大型模型（每月）", "大模型（每月）", "Large models (monthly)") : g.Str("label") ?? id : L.Window(span), used / 100, g.Date("resets_at_ms"), span));
        }
        windows = windows.OrderBy(w => w.Length ?? TimeSpan.MaxValue).ToList();
        if (windows.Count == 0 && sub?.Loose("monthly_credits") is > 0 and var total && (sub.Value.Loose("credits_remaining") ?? access?.Loose("subscription_credits_remaining")) is { } left)
            windows.Add(new("monthly", Monthly, Pct(total - left, total), sub.Value.Date("current_period_end"), Month, Spent(Math.Max(0, total - left), total)));
        foreach (var (label, value) in new[] { (L.T("結轉餘額", "结转余额", "Rollover credits"), sub?.Loose("rollover_credits")), (TopUp, r.Loose("purchased_credits_remaining") ?? access?.Loose("purchased_credits_remaining")), (L.T("可用總額", "可用总额", "Total usable"), access?.Loose("total_usable_credits")) })
            if (value > 0) facts.Add(new(label, Money(value.Value, "USD")));
        return Done(sub?.Str("plan"), windows, now, facts);
    }

    // Augment, through the Auggie CLI or the site's Cookie

    static async Task<ProviderSnapshot> Augment(string? pasted)
    {
        if (pasted is null) return ParseAuggie(await RunCli("auggie", "account status", "Auggie CLI"), DateTimeOffset.Now);
        var cookie = ("Cookie", CookieHeader(pasted));
        var credits = await Get("https://app.augmentcode.com/api/credits", null, cookie);
        return ParseAugment(credits, await Try(() => Get("https://app.augmentcode.com/api/subscription", null, cookie)), DateTimeOffset.Now);
    }

    static ProviderSnapshot AugmentQuota(double left, double used, double total, DateTimeOffset? ends, string? plan, DateTimeOffset now) =>
        total > 0 ? Done(plan, [new("monthly", Monthly, Pct(used, total), ends, Month, Left(left, total))], now) : throw Unreadable();

    public static ProviderSnapshot ParseAugment(JsonElement r, JsonElement? subscription, DateTimeOffset now)
    {
        var (left, used) = (r.Loose("usageUnitsRemaining"), r.Loose("usageUnitsConsumedThisBillingCycle"));
        var total = r.Loose("usageUnitsAvailable") is > 0 and var a ? a : left + used;
        if (total is null || (left ?? used) is null) throw Unreadable();
        return AugmentQuota(left ?? total.Value - used!.Value, used ?? total.Value - left!.Value, total.Value, subscription?.Date("billingPeriodEnd"), subscription?.Str("planName"), now);
    }

    public static ProviderSnapshot ParseAuggie(string text, DateTimeOffset now)
    {
        if (text.Contains("Authentication failed") || text.Contains("auggie login")) throw SignInFirst("Auggie CLI", Fix.Login);
        double? N(string pattern, int group = 1) => Regex.Match(text, pattern) is { Success: true } m ? double.Parse(m.Groups[group].Value.Replace(",", ""), CultureInfo.InvariantCulture) : null;
        const string pair = @"(\d[\d,]*)\s*/\s*(\d[\d,]*)\s+credits used";
        var left = N(@"(\d[\d,]*)\s+(?:credits\s+)?remaining\b(?!\s+in this billing)");
        var total = N(pair, 2) ?? N(@"(\d[\d,]*)\s+credits\s*/\s*month");
        if (left is null || total is null) throw Unreadable();
        DateTimeOffset? ends = DateTime.TryParseExact(Regex.Match(text, @"ends\s+(\d{1,2}/\d{1,2}/\d{4})").Groups[1].Value, "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d : null;
        return AugmentQuota(left.Value, N(pair) ?? Math.Max(0, total.Value - left.Value), total.Value, ends, Regex.Match(text, @"\b([A-Z][A-Za-z]*\s+Plan)\b") is { Success: true } p ? p.Value : null, now);
    }

    // Trae CN: the app's own sign-in, or the site's Cookie, which buys a token for one read

    const string TraeKey = "iCubeAuthInfo://icube.cloudide";

    static (string Token, string Host)? TraeApp()
    {
        var dir = Folder(Environment.SpecialFolder.ApplicationData, @"Trae CN\User\globalStorage");
        return PickTrae(ReadJson(Path.Combine(dir, "storage.json"))?.Get(TraeKey)) ?? PickTrae(Parse(Sqlite.Value(Path.Combine(dir, "state.vscdb"), "SELECT value FROM ItemTable WHERE key = ?", TraeKey)));
    }

    public static (string Token, string Host)? PickTrae(JsonElement? entry)
    {
        if (entry is { ValueKind: JsonValueKind.String } s) entry = Parse(s.GetString());
        if (entry is not { ValueKind: JsonValueKind.Object } e || (e.Str("token") ?? e.Str("accessToken")) is not { Length: > 0 } token || e.Date("expiredAt", "expireAt") < DateTimeOffset.Now) return null;
        // The token goes only to a trae.cn address, whatever the file says.
        return (token, Uri.TryCreate(e.Str("host"), UriKind.Absolute, out var u) && u.Scheme == "https" && (u.Host == "trae.cn" || u.Host.EndsWith(".trae.cn")) ? "https://" + u.Host : "https://api.trae.cn");
    }

    static async Task<ProviderSnapshot> Trae(string? pasted)
    {
        static Task<JsonElement> Quota(string host, string token) => Send(HttpMethod.Post, host + "/trae/api/v2/pay/user_current_entitlement_list", null, """{"require_usage":true,"full_data":true}""",
            ("Authorization", "Cloud-IDE-JWT " + token), ("Origin", "https://www.trae.cn"), ("Referer", "https://www.trae.cn/"));
        if (pasted is null)
        {
            var app = TraeApp() ?? throw new QuotaException(L.T("請開啟並登入 Trae CN，或貼上 Cookie", "请打开并登录 Trae CN，或粘贴 Cookie", "Open and sign in to Trae CN, or paste a Cookie"), Fix.Key);
            return await AppSignIn("Trae CN", async () => ParseTrae(await Quota(app.Host, app.Token), DateTimeOffset.Now));
        }
        var user = await Send(HttpMethod.Post, "https://api.trae.cn/cloudide/api/v3/common/GetUserToken", null, "{}", ("Cookie", CookieHeader(pasted)), ("Origin", "https://www.trae.cn"), ("Referer", "https://www.trae.cn/"));
        return ParseTrae(await Quota("https://api.trae.cn", user.Get("Result")?.Str("Token") ?? throw BadKey()), DateTimeOffset.Now);
    }

    public static ProviderSnapshot ParseTrae(JsonElement r, DateTimeOffset now)
    {
        if (r.Loose("code") == 1001) throw BadKey();
        if (r.Get("is_credits_billing")?.ValueKind == JsonValueKind.False) throw NoPlan("Trae CN");
        if (r.Get("usage_summary") is not { } s || s.Loose("total_amount") is not (>= 0 and var total) || s.Loose("consumed_amount") is not (>= 0 and var used)) throw Unreadable();
        if (total == 0) throw NoPlan("Trae CN");
        // Each credit pack expires on its own date, so there is no single reset to show.
        var plan = r.List("user_entitlement_pack_list").Where(p => p.Loose("group_type") == 0 && p.Loose("status") is null or 1).Select(p => p.Str("display_desc")).FirstOrDefault();
        return Done(plan, [new("credits", Credits, Pct(used, total), null, null, Left(Math.Max(0, total - used), total))], now);
    }

    // OpenAI API and Claude Platform: an organization's spend, through their documented admin APIs

    static string SpentToday => L.T("今日花費（UTC）", "今日花费（UTC）", "Spent today (UTC)");
    static string SpentMonth => L.T("本月花費（UTC）", "本月花费（UTC）", "Spent this month (UTC)");

    static async Task<ProviderSnapshot> OpenAI(string key)
    {
        var now = DateTimeOffset.UtcNow;
        if (!key.StartsWith("sk-admin"))
        {
            if (await Try(() => Get("https://api.openai.com/v1/dashboard/billing/credit_grants", key)) is { } grants) return ParseOpenAIGrants(grants, now);
            throw new QuotaException(L.T("這個金鑰讀不到帳單，請改用組織的 Admin Key", "这个密钥读不到账单，请改用组织的 Admin Key", "This key cannot read billing. Use an organization Admin key."), Fix.Key);
        }
        var start = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return ParseOpenAICosts(await Json(HttpMethod.Get, $"https://api.openai.com/v1/organization/costs?start_time={start.ToUnixTimeSeconds()}&bucket_width=1d&limit=31", key, null, true), now);
    }

    public static ProviderSnapshot ParseOpenAICosts(JsonElement r, DateTimeOffset now)
    {
        if (r.Get("data")?.ValueKind != JsonValueKind.Array) throw Unreadable();
        double Sum(IEnumerable<JsonElement> days) => days.SelectMany(d => d.List("results")).Where(x => (x.Get("amount")?.Str("currency") ?? "usd").ToLowerInvariant() == "usd").Sum(x => x.Get("amount")?.Loose("value") ?? 0);
        var days = r.List("data").ToList();
        return Done(null, [], now, [new(SpentToday, Money(Sum(days.Where(d => d.Date("start_time")?.UtcDateTime.Date == now.UtcDateTime.Date)), "USD")), new(SpentMonth, Money(Sum(days), "USD"))]);
    }

    public static ProviderSnapshot ParseOpenAIGrants(JsonElement r, DateTimeOffset now) =>
        r.Loose("total_available") is { } left ? Done(null, [], now, [BalanceOf(Math.Max(0, left), "USD")]) : throw Unreadable();

    static async Task<ProviderSnapshot> ClaudePlatform(string key)
    {
        var now = DateTimeOffset.UtcNow;
        Task<JsonElement> Cost(DateTimeOffset from) => Json(HttpMethod.Get, $"https://api.anthropic.com/v1/organizations/analytics/cost?starting_at={from:yyyy-MM-dd}T00:00:00Z", null, null, true,
            ("x-api-key", key), ("anthropic-version", "2026-10-21"), ("anthropic-beta", "analytics-usage-cost-2026-08-24"));
        var month = await Cost(now.AddDays(1 - now.Day));
        return ParseClaudePlatform(month, await Try(() => Cost(now)), now);
    }

    public static ProviderSnapshot ParseClaudePlatform(JsonElement month, JsonElement? today, DateTimeOffset now)
    {
        // Amounts are cents. No refresh time means there is no data yet, which is not the same as nothing spent.
        static double? Sum(JsonElement? r) => r?.Get("data")?.ValueKind == JsonValueKind.Array && r.Value.Date("data_refreshed_at") is not null ? r.Value.List("data").Sum(x => x.Get("cost")?.Loose("amount") ?? 0) / 100 : null;
        if (month.Get("data") is null) throw Unreadable();
        var facts = new List<Fact>();
        if (Sum(today) is { } t) facts.Add(new(SpentToday, Money(t, "USD")));
        if (Sum(month) is { } m) facts.Add(new(SpentMonth, Money(m, "USD")));
        return facts.Count > 0 ? Done(null, [], now, facts) : throw new QuotaException(L.T("本月還沒有花費資料", "本月还没有花费数据", "No spend data for this month yet"));
    }

    // Manus

    static async Task<ProviderSnapshot> Manus(string token) => ParseManus(await Json(HttpMethod.Post, "https://api.manus.im/user.v1.UserService/GetAvailableCredits", Token(token),
        new StringContent("{}", System.Text.Encoding.UTF8, "application/json"), true, ("Origin", "https://manus.im"), ("Referer", "https://manus.im/"), ("Connect-Protocol-Version", "1")), DateTimeOffset.Now);

    public static ProviderSnapshot ParseManus(JsonElement r, DateTimeOffset now)
    {
        var windows = new List<QuotaWindow>();
        var facts = new List<Fact>();
        if (r.Loose("maxRefreshCredits") is > 0 and var max && r.Loose("refreshCredits") is { } left) windows.Add(new("refresh", L.T("定期補充點數", "定期刷新点数", "Refresh credits"), Pct(max - left, max), r.Date("nextRefreshTime"), null, Left(left, max)));
        if (r.Loose("totalCredits") is { } total) facts.Add(new(L.T("剩餘點數", "剩余点数", "Credits left"), $"{total:#,0}"));
        return Done(null, windows, now, facts);
    }

    // Alibaba's consoles, with their Cookie. The page carries a one-time token that the data request needs.

    static async Task<JsonElement> Console(string page, string gateway, string action, string api, string region, string site, string cookie, object? request)
    {
        var html = await Text(HttpMethod.Get, page, null, null, false, ("Cookie", cookie));
        var token = SecToken(html) ?? CookieValue(cookie, "sec_token") ?? throw BadKey();
        var data = new Dictionary<string, object>
        {
            ["cornerstoneParam"] = new { feTraceId = Guid.NewGuid().ToString(), feURL = page, protocol = "V2", console = "ONE_CONSOLE", productCode = "p_efm", domain = new Uri(page).Host, consoleSite = site, userNickName = "", userPrincipalName = "", xsp_lang = "zh-CN" },
        };
        if (request is not null) data["queryCodingPlanInstanceInfoRequest"] = request;
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["product"] = "sfm_bailian", ["action"] = action, ["sec_token"] = token, ["region"] = region,
            ["params"] = JsonSerializer.Serialize(new Dictionary<string, object> { ["Api"] = api, ["V"] = "1.0", ["Data"] = data }),
        });
        var headers = new List<(string, string)> { ("Cookie", cookie), ("Origin", new Uri(page).GetLeftPart(UriPartial.Authority)), ("Referer", page), ("X-Requested-With", "XMLHttpRequest") };
        if ((CookieValue(cookie, "login_aliyunid_csrf") ?? CookieValue(cookie, "csrf")) is { } csrf) headers.AddRange([("x-xsrf-token", csrf), ("x-csrf-token", csrf)]);
        return await Json(HttpMethod.Post, $"{gateway}/data/api.json?action={action}&product=sfm_bailian&api={Uri.EscapeDataString(api)}&_v=undefined", null, form, true, [.. headers]);
    }

    public static string? SecToken(string html) =>
        Regex.Match(html, @"(?:sec_token|secToken|SEC_TOKEN)['""]?\s*[:=]\s*['""]([^'""]+)['""]") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The first object holding any of these names, however deep, also inside JSON kept as text.</summary>
    static JsonElement? Holding(JsonElement e, string[] names, int depth = 0)
    {
        if (depth > 16) return null;
        if (e.ValueKind == JsonValueKind.String) return e.GetString()!.TrimStart() is ['{' or '[', ..] s && Parse(s) is { } inner ? Holding(inner, names, depth + 1) : null;
        if (e.ValueKind == JsonValueKind.Object && names.Any(n => e.TryGetProperty(n, out _))) return e;
        var children = e.ValueKind == JsonValueKind.Object ? e.EnumerateObject().Select(p => p.Value) : e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : Enumerable.Empty<JsonElement>();
        return children.Select(c => Holding(c, names, depth + 1)).FirstOrDefault(x => x is not null);
    }

    static QuotaException ConsoleError(JsonElement r) => Regex.IsMatch(r.GetRawText(), "NeedLogin|NotLogin") ? BadKey() : Unreadable();

    static async Task<ProviderSnapshot> Qwen(string cookie) => ParseQwen(await Console("https://home.qwencloud.com/billing/subscription/token-plan-individual", "https://cs-data.qwencloud.com", "IntlBroadScopeAspnGateway",
        "zeldaHttp.apikeyMgr./tokenplan/personal/api/v2/usage", "ap-southeast-1", "QWENCLOUD", cookie, null), DateTimeOffset.Now);

    public static ProviderSnapshot ParseQwen(JsonElement r, DateTimeOffset now)
    {
        var u = Holding(r, ["per5HourPercentage", "per1WeekPercentage", "per1MonthPercentage"]) ?? throw ConsoleError(r);
        var windows = new List<QuotaWindow>();
        foreach (var (key, span) in new[] { ("per5Hour", Hours5), ("per1Week", Week), ("per1Month", Month) })
            if (u.Loose(key + "Percentage") is { } v) windows.Add(new(key, L.Window(span), Math.Clamp(v <= 1 ? v * 100 : v, 0, 100), u.Date(key + "ResetTime"), span)); // a share of 1
        return Done(null, windows, now);
    }

    static async Task<ProviderSnapshot> Alibaba(string cookie)
    {
        const string api = "zeldaEasy.bailian-commerce.codingPlan.queryCodingPlanInstanceInfoV2";
        try
        {
            return ParseAlibaba(await Console("https://bailian.console.aliyun.com/cn-beijing/?tab=model", "https://bailian-cs.console.aliyun.com", "BroadScopeAspnGateway", api, "cn-beijing", "BAILIAN_ALIYUN", cookie,
                new { commodityCode = "sfm_codingplan_public_cn", onlyLatestOne = true }), DateTimeOffset.Now);
        }
        catch (QuotaException e) when (e.Fix == Fix.Key && !cookie.Contains("aliyun.com")) // the Cookie may be the international site's
        {
            return ParseAlibaba(await Console("https://modelstudio.console.alibabacloud.com/ap-southeast-1/?tab=coding-plan", "https://bailian-singapore-cs.alibabacloud.com", "IntlBroadScopeAspnGateway", api, "ap-southeast-1", "MODELSTUDIO_ALIBABACLOUD", cookie,
                new { commodityCode = "sfm_codingplan_public_intl", onlyLatestOne = true }), DateTimeOffset.Now);
        }
    }

    public static ProviderSnapshot ParseAlibaba(JsonElement r, DateTimeOffset now)
    {
        var q = Holding(r, ["per5HourTotalQuota", "perFiveHourTotalQuota", "perWeekTotalQuota", "perBillMonthTotalQuota", "perMonthTotalQuota"])
            ?? throw (Holding(r, ["codingPlanInstanceInfos"]) is not null ? NoPlan("Coding Plan") : ConsoleError(r));
        var windows = new List<QuotaWindow>();
        foreach (var (a, b, span) in new[] { ("per5Hour", "perFiveHour", Hours5), ("perWeek", "perWeek", Week), ("perBillMonth", "perMonth", Month) })
            if (q.Loose(a + "TotalQuota", b + "TotalQuota") is > 0 and var total && q.Loose(a + "UsedQuota", b + "UsedQuota") is { } used)
                windows.Add(new(a, L.Window(span), Pct(used, total), q.Date(a + "QuotaNextRefreshTime", b + "QuotaNextRefreshTime"), span, $"{used:#,0} / {total:#,0}"));
        return Done(Holding(r, ["planName", "instanceName", "packageName"]) is { } p ? p.Str("planName") ?? p.Str("instanceName") ?? p.Str("packageName") : null, windows, now);
    }

    // Xiaomi MiMo

    static async Task<ProviderSnapshot> MiMo(string cookie)
    {
        Task<JsonElement> Read(string path) => Get("https://mimo.mi.com/api/v1/" + path, null, ("Cookie", cookie), ("x-timeZone", "UTC+08:00"), ("Origin", "https://mimo.mi.com"), ("Referer", "https://mimo.mi.com/platform/console/balance"));
        var balance = await Read("balance");
        return ParseMiMo(balance, await Try(() => Read("tokenPlan/detail")), await Try(() => Read("tokenPlan/usage")), DateTimeOffset.Now);
    }

    public static ProviderSnapshot ParseMiMo(JsonElement balance, JsonElement? detail, JsonElement? usage, DateTimeOffset now)
    {
        if (balance.Loose("code") is 401 or 403) throw BadKey();
        if (balance.Loose("code") is not (null or 0) || balance.Get("data") is not { } d || d.Loose("balance") is not { } left) throw Unreadable();
        var windows = new List<QuotaWindow>();
        if (usage?.Get("data")?.Get("monthUsage")?.List("items").Cast<JsonElement?>().FirstOrDefault() is { } i && i.Loose("limit") is > 0 and var limit && i.Loose("used") is { } used)
            windows.Add(new("month", "Token Plan", Pct(used, limit), null, Month, $"{used:#,0} / {limit:#,0}"));
        var info = detail?.Get("data");
        return Done(info?.Str("planCode") + (info?.True("expired") == true ? L.T("（已過期）", "（已过期）", " (expired)") : ""), windows, now, [BalanceOf(left, d.Str("currency")?.ToUpperInvariant() ?? "CNY")]);
    }
}
