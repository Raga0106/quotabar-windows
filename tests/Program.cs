using System.Text.Json;
using QuotaBarWin.Core;

Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args.Contains("--live"))
{
    var only = args.Where(a => !a.StartsWith("--")).ToList();
    await Task.WhenAll(Providers.All.Where(p => only.Count > 0 ? only.Contains(p.Id) : p.Detected()).Select(async p =>
    {
        try { var s = await p.Fetch(); Console.WriteLine($"{p.Name} {s.Plan}: " + string.Join("; ", s.Windows.Select(w => $"{w.Label} {w.UsedPercent:0}% → {w.ResetsAt?.ToLocalTime():MM/dd HH:mm}").Concat((s.Facts ?? []).Select(f => $"{f.Label} {f.Value}")))); }
        catch (QuotaException e) { Console.WriteLine($"{p.Name}: {e.Message} [{e.Fix}]"); }
    }));
    return 0;
}
if (args.Contains("--status"))
{
    await Task.WhenAll(Providers.All.Select(async p => { if (await ServiceStatus.Fetch(p.Id) is { } s) Console.WriteLine($"{p.Name}: {s.Level} {s.Text}"); }));
    var rates = Path.Combine(Path.GetTempPath(), "qb-rates.json");
    await Currency.Load(rates);
    Console.WriteLine("missing rates: " + string.Join(",", Currency.Codes.Where(c => Currency.Convert(1, "USD", c) is null)) + $"; $1 = NT${Currency.Convert(1, "USD", "TWD"):0.00}");
    return 0;
}
if (args.Contains("--spend"))
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var events = Spend.Scan(DateTime.Today.AddYears(-2));
    var prices = await Pricing.Load(Path.Combine(Path.GetTempPath(), "qb-pricing.json"));
    Console.WriteLine($"{events.Count} events in {sw.ElapsedMilliseconds} ms, prices loaded: {prices.Loaded}");
    foreach (var g in events.GroupBy(e => (e.Source, e.Model))) Console.WriteLine($"{g.Key}: {g.Sum(e => e.Tokens):N0} tokens, {(prices.For(g.Key.Model) is { } r ? g.Sum(r.Cost).ToString("$0.00") : "no price")}, {g.Min(e => e.Time):yyyy-MM-dd}..{g.Max(e => e.Time):yyyy-MM-dd}");
    return 0;
}

int failed = 0, passed = 0;
void Check(string name, bool ok) { if (ok) passed++; else { failed++; Console.WriteLine("FAIL " + name); } }
string? Fails(Action a) { try { a(); return null; } catch (QuotaException e) { return e.Message; } }
JsonElement J(string s) => JsonDocument.Parse(s).RootElement;
var now = DateTimeOffset.FromUnixTimeSeconds(1798260000);

// Codex
var c = CodexParser.Parse(J("""{"rateLimits":{"limitId":"codex","primary":{"usedPercent":100,"windowDurationMins":300,"resetsAt":1798265503},"secondary":{"usedPercent":16,"windowDurationMins":10080,"resetsAt":1798852303},"planType":"plus"},"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":100}},"x":{"limitName":"Spark","primary":{"usedPercent":5,"windowDurationMins":300,"resetsAt":null}}}}"""), now);
Check("codex plan", c.Plan == "PLUS");
Check("codex labels", c.Windows.Select(w => w.Label).SequenceEqual(["5 小時", "每週", "Spark · 5 小時"]));
Check("codex values", c.Windows[0].UsedPercent == 100 && c.Windows[1].ResetsAt!.Value.ToUnixTimeSeconds() == 1798852303);
Check("codex null reset", c.Windows[2].ResetsAt is null);
Check("codex null secondary", CodexParser.Parse(J("""{"rateLimits":{"primary":{"usedPercent":1},"secondary":null}}"""), now).Windows.Count == 1);
Check("codex empty is an error, not 0%", Fails(() => CodexParser.Parse(J("""{"rateLimits":{"primary":null}}"""), now)) != null);

// Claude
var k = ClaudeParser.Parse(J("""{"subscription_type":"pro","rate_limits_available":true,"rate_limits":{"five_hour":{"utilization":4,"resets_at":"2026-12-26T08:30:00.000Z"},"seven_day":{"utilization":28,"resets_at":"2026-12-27T19:00:00Z"},"seven_day_opus":null,"model_scoped":[{"display_name":"Fable","utilization":7,"resets_at":null}]}}"""), now);
Check("claude", k.Plan == "PRO" && k.Windows.Count == 3 && k.Windows[0].UsedPercent == 4 && k.Windows[2].Label == "每週 · Fable");
Check("claude utc", k.Windows[0].ResetsAt == new DateTimeOffset(2026, 12, 26, 8, 30, 0, TimeSpan.Zero));
Check("claude signed out", Fails(() => ClaudeParser.Parse(J("""{"subscription_type":null,"rate_limits_available":false,"rate_limits":null}"""), now))!.Contains("登入"));
Check("claude unknown usage skipped", Fails(() => ClaudeParser.Parse(J("""{"subscription_type":"pro","rate_limits":{"five_hour":{"utilization":null,"resets_at":null}}}"""), now)) != null);

// State
var st = new ProviderState(Providers.All[0]) { Snapshot = new("", [new("5h", "5", 99, now.AddMinutes(-1)), new("w", "w", 10, now.AddDays(1))], now) };
Check("expired window ignored", st.Highest(now) == 10);
Check("no data is null", new ProviderState(Providers.All[0]).Highest(now) is null);

// Alerts
ProviderSnapshot S(double used, DateTimeOffset? r) => new("", [new("5h", "5 小時", used, r)], now);
var r1 = now.AddHours(1);
var e1 = new AlertEngine();
List<AlertKind> Ev(AlertEngine e, double used, DateTimeOffset? r, DateTimeOffset at) => e.Evaluate("a", S(used, r), 80, 95, at).Select(x => x.Kind).ToList();
Check("quiet", Ev(e1, 50, r1, now).Count == 0);
Check("warn", Ev(e1, 81, r1, now).SequenceEqual([AlertKind.Warning]));
Check("warn once, jitter ok", Ev(e1, 85, r1.AddSeconds(20), now).Count == 0);
Check("dip doesn't re-arm", Ev(e1, 79, r1, now).Count == 0 && Ev(e1, 81, r1, now).Count == 0);
Check("critical", Ev(e1, 96, r1, now).SequenceEqual([AlertKind.Critical]));
var later = r1.AddMinutes(1);
Check("stale read after reset", Ev(e1, 96, r1, later).Count == 0);
Check("reset", Ev(e1, 0, r1.AddHours(5), later).SequenceEqual([AlertKind.Reset]));
Check("reset once", Ev(e1, 0, r1.AddHours(5), later).Count == 0);
Check("warn again next period", Ev(e1, 90, r1.AddHours(5), later).SequenceEqual([AlertKind.Warning]));
var e2 = new AlertEngine();
Check("first run highest only", Ev(e2, 99, r1, now).SequenceEqual([AlertKind.Critical]));
Check("reset to null", Ev(e2, 0, null, later).SequenceEqual([AlertKind.Reset]) && Ev(e2, 0, null, later.AddMinutes(5)).Count == 0);
var e3 = new AlertEngine();
Check("sliding idle window silent", Enumerable.Range(0, 100).All(i => Ev(e3, 0, now.AddHours(5).AddMinutes(10 * i), now.AddMinutes(10 * i)).Count == 0));

// Pace: 5-hour window, 2 hours gone
var five = TimeSpan.FromHours(5);
QuotaWindow P(double used, double hoursLeft, TimeSpan? len = null) => new("p", "p", used, now.AddHours(hoursLeft), len ?? five);
Check("parsed lengths", c.Windows[0].Length == five && c.Windows[1].Length == TimeSpan.FromDays(7) && k.Windows[0].Length == five && k.Windows[1].Length == TimeSpan.FromDays(7));
Check("elapsed", Math.Abs(Pace.Elapsed(P(50, 3), now)!.Value - 0.4) < 1e-9);
Check("runs out in 2h", Pace.RunsOutAt(P(50, 3), now) is { } ro && (ro - now.AddHours(2)).Duration() < TimeSpan.FromSeconds(1));
Check("lasts", Pace.RunsOutAt(P(30, 3), now) is null);
Check("too early", Pace.RunsOutAt(P(50, 4.8), now) is null);
Check("no forecast at 0, 100, unknown, expired", new[] { P(0, 3), P(100, 3), P(50, -1), P(50, 9), new("p", "p", 50, null, five), new("p", "p", 50, now.AddHours(1)) }.All(w => Pace.RunsOutAt(w, now) is null));
ProviderSnapshot PS(double used, double left) => new("", [P(used, left)], now);
var e4 = new AlertEngine();
Check("pace alert once", e4.Evaluate("a", PS(50, 3), 80, 95, now).Single().Kind == AlertKind.Pace && e4.Evaluate("a", PS(55, 3), 80, 95, now).Count == 0);
Check("no pace alert early", new AlertEngine().Evaluate("a", PS(30, 4.3), 80, 95, now).Count == 0);
Check("critical isn't doubled by pace", new AlertEngine().Evaluate("a", PS(96, 3), 80, 95, now).Single().Kind == AlertKind.Critical);

// Daily use
var wk = TimeSpan.FromDays(7); var log = new UsageLog(); var noon = new DateTimeOffset(DateTime.Today.AddHours(12)); var end = noon.AddDays(3);
void R(double used, DateTimeOffset? reset, DateTimeOffset at) => log.Record(new("w", "w", used, reset, wk), at);
R(20, end, noon); Check("first reading adds nothing", log.Last(1, noon)[0].Used == 0);
R(25, end.AddSeconds(3), noon); R(24, end, noon); R(26, end, noon); Check("adds up, dips ignored", log.Last(1, noon)[0].Used == 6);
R(30, end, noon.AddDays(1)); Check("next day", log.Last(2, noon.AddDays(1)).Select(x => x.Used).SequenceEqual([6, 4]));
R(30, end, end.AddHours(1)); Check("expired read ignored", log.Last(1, end)[0].Used is null);
R(3, end.AddDays(7), end.AddHours(1)); Check("new week counts from zero", log.Last(1, end)[0].Used == 3);
Check("missing day is unknown", log.Last(2, end)[0].Used is null);
R(3, end.AddDays(77), end.AddDays(70)); Check("old days dropped", log.Days.Count == 1);

// Other services, in the shapes their readers document
var gl = Providers.ParseGlm(J("""{"data":{"level":"pro","limits":[{"type":"TOKENS_LIMIT","unit":3,"number":5,"percentage":42,"nextResetTime":1798265503000},{"type":"TIME_LIMIT","unit":5,"number":1,"usage":1000,"currentValue":250,"remaining":750}]}}"""), now);
Check("glm", gl.Plan == "PRO" && gl.Windows[0] is { UsedPercent: 42, Label: "5 小時" } g0 && g0.ResetsAt!.Value.ToUnixTimeSeconds() == 1798265503 && gl.Windows[1] is { UsedPercent: 25, Label: "MCP 呼叫" });
Check("glm no plan", Fails(() => Providers.ParseGlm(J("""{"msg":"x"}"""), now)) != null);
var ki = Providers.ParseKimi(J("""{"usage":{"limit":"100","used":"30","resetTime":"2026-12-30T00:00:00Z"},"limits":[{"window":{"duration":300,"timeUnit":"TIME_UNIT_MINUTE"},"detail":{"limit":"50","remaining":"40"}}]}"""), now);
Check("kimi", ki.Windows.Select(w => (w.Label, w.UsedPercent)).SequenceEqual([("5 小時", 20), ("每週", 30)]));
var mm = Providers.ParseMiniMax(J("""{"base_resp":{"status_code":0},"model_remains":[{"model_name":"general","start_time":1798250000000,"end_time":1798268000000,"current_interval_total_count":100,"current_interval_usage_count":75,"current_weekly_remaining_percent":60,"weekly_end_time":1798800000000}]}"""), now);
Check("minimax counts what is left", mm.Windows.Select(w => (w.Label, w.UsedPercent)).SequenceEqual([("5 小時", 25), ("每週", 40)]));
Check("minimax refused", Fails(() => Providers.ParseMiniMax(J("""{"base_resp":{"status_code":1004}}"""), now)) != null);
Check("deepseek", Providers.ParseDeepSeek(J("""{"is_available":true,"balance_infos":[{"currency":"CNY","total_balance":"110.00"}]}"""), now).Facts!.Single() == new Fact("餘額", "¥110.00", 110, "CNY"));
Check("deepseek empty", Fails(() => Providers.ParseDeepSeek(J("{}"), now)) != null);
var or = Providers.ParseOpenRouter(J("""{"data":{"limit":10,"limit_remaining":4,"usage_daily":0.5}}"""), J("""{"data":{"total_credits":25,"total_usage":5.5}}"""), now);
Check("openrouter", or.Windows.Single().UsedPercent == 60 && or.Facts![0].Value == "$19.50" && or.Facts[1].Value == "$0.50");
Check("siliconflow", Providers.ParseSiliconFlow(J("""{"code":20000,"data":{"totalBalance":"8.5"}}"""), now).Facts!.Single().Value == "$8.50");
var cp = Providers.ParseCopilot(J("""{"copilot_plan":"individual","quota_reset_date":"2027-01-01","quota_snapshots":{"premium_interactions":{"entitlement":300,"remaining":75,"percent_remaining":25},"chat":{"unlimited":true}}}"""), now);
Check("copilot", cp.Windows.Single() is { UsedPercent: 75, Detail: "剩 75 / 300" } && cp.Facts!.Single().Value == "不限量");
var cu = Providers.ParseCursor(J("""{"membershipType":"pro","billingCycleEnd":"2027-01-10T00:00:00Z","individualUsage":{"plan":{"used":500,"limit":2000,"totalPercentUsed":25},"onDemand":{"used":100,"limit":1000}}}"""), now);
Check("cursor", cu.Windows.Select(w => (w.UsedPercent, w.Detail)).SequenceEqual([(25, "$5.00 / $20.00"), (10, "$1.00 / $10.00")]));
Check("cursor jwt", Providers.JwtSubject("x." + Convert.ToBase64String("""{"sub":"auth0|user_1"}"""u8.ToArray()).TrimEnd('=') + ".y") == "user_1" && Providers.JwtSubject("bad") is null);
var ag = Providers.ParseAntigravity(J("""{"status":"SUCCESS","command":{"name":"usage","data":{"groups":[{"name":"Gemini Models","buckets":[{"window":"5h","remaining_fraction":0.8,"reset_time":"2026-12-26T09:00:00Z"},{"window":"weekly","remaining_fraction":0.5}]}]}}}"""), now);
Check("antigravity", ag.Windows.Select(w => (w.Label, w.UsedPercent)).SequenceEqual([("5 小時 · Gemini", 20), ("每週 · Gemini", 50)]));
Check("opencode", Providers.ParseOpenCode(J("""{"usage":{"rolling":{"percent":12,"resetInSec":60},"weekly":{"percent":30}}}"""), now).Windows is [{ UsedPercent: 12 } o0, { Label: "每週" }] && o0.ResetsAt == now.AddMinutes(1));
Check("warp", Providers.ParseWarp(J("""{"data":{"user":{"user":{"requestLimitInfo":{"isUnlimited":false,"requestLimit":150,"requestsUsedSinceLastRefresh":30,"nextRefreshTime":"2027-01-01T00:00:00Z"}}}}}"""), now).Windows.Single().UsedPercent == 20);

// The second batch, with the sample replies QuotaBar for macOS tests against
string Pcts(ProviderSnapshot x) => string.Join(",", x.Windows.Select(w => w.UsedPercent.ToString("0.##")));
string Facts(ProviderSnapshot x) => string.Join(",", (x.Facts ?? []).Select(f => f.Value));
QuotaException? Bad(Func<ProviderSnapshot> f) { try { f(); return null; } catch (QuotaException e) { return e; } }
void Same(string name, string got, string want) => Check($"{name}: {got} / {want}", got == want);
var gk = Providers.ParseGrok(J("""{"config":{"currentPeriod":{"type":"USAGE_PERIOD_TYPE_WEEKLY","start":"2026-12-20T18:04:26.137506+00:00","end":"2026-12-27T18:04:26.137506+00:00"},"creditUsagePercent":11.0,"onDemandCap":{"val":0},"productUsage":[{"product":"GrokImagine","usagePercent":10.0},{"product":"GrokBuild","usagePercent":11.2}],"isUnifiedBillingUser":true,"prepaidBalance":{"val":-250}}}"""), "SuperGrok", now);
Same("grok", $"{gk.Plan} {gk.Windows[0].Label} {Pcts(gk)} {gk.Windows[1].Label} {Facts(gk)}", "SuperGrok 每週 11,10 每週 · Grok Imagine $2.50");
Same("grok omitted zero", Pcts(Providers.ParseGrok(J("""{"config":{"currentPeriod":{"type":"USAGE_PERIOD_TYPE_WEEKLY","start":"2026-12-20T00:00:00Z","end":"2026-12-27T00:00:00Z"},"isUnifiedBillingUser":true}}"""), null, now)), "0");
Check("grok unknown is not zero", Bad(() => Providers.ParseGrok(J("""{"config":{"currentPeriod":{"type":"USAGE_PERIOD_TYPE_WEEKLY"},"isUnifiedBillingUser":true}}"""), null, now)) != null);
Check("grok sign-in", Providers.PickGrok(J("""{"a":{"key":"short","expires_at":"2026-12-26T00:00:00Z"},"b":{"key":"long","expires_at":"2027-01-26T00:00:00Z"}}"""))?.Token == "long" && Providers.PickGrok(J("{}")) is null);
var vo = Providers.ParseVolcengine(J("""{"viewer":{"auth_method":"sso"},"items":[{"product":"coding-plan","subscribed":true,"periods":[{"label":"five_hour","percent":0.448829},{"label":"weekly","percent":1},{"label":"monthly","percent":120}]},{"product":"agent-plan","subscribed":false,"periods":[{"label":"weekly","percent":9}]}]}"""), now);
Same("volcengine", vo.Plan + " " + Pcts(vo), "Coding Plan 0.45,1,100");
Check("volcengine signed out", Bad(() => Providers.ParseVolcengine(J("""{"viewer":{"auth_method":"none"},"items":[]}"""), now))?.Fix == Fix.Login);
Same("windsurf", Pcts(Providers.ParseWindsurf(J("""{"planName":"Pro","endTimestamp":1800000000000,"usage":{"messages":500,"usedMessages":125},"quotaUsage":{"dailyRemainingPercent":80,"weeklyRemainingPercent":55,"weeklyResetAtUnix":1800000000}}"""), now)), "20,45,25");
Same("windsurf spent", Pcts(Providers.ParseWindsurf(J("""{"quotaUsage":{"dailyResetAtUnix":1800000000,"weeklyRemainingPercent":40,"weeklyResetAtUnix":0}}"""), now)), "100,60");
Check("windsurf empty", Bad(() => Providers.ParseWindsurf(J("""{"quotaUsage":{"weeklyResetAtUnix":0}}"""), now)) != null);
var kr = Providers.ParseKiro(J("""{"usageBreakdownList":[{"resourceType":"AGENTIC_REQUEST","currentUsageWithPrecision":1,"usageLimitWithPrecision":2},{"resourceType":"CREDIT","currentUsageWithPrecision":250.5,"usageLimitWithPrecision":1000,"nextDateReset":1800000000}]}"""), now);
Check("kiro", kr.Windows.Single().UsedPercent is > 25.04 and < 25.06 && kr.Windows[0].ResetsAt!.Value.ToUnixTimeSeconds() == 1800000000);
Check("kiro region", Providers.KiroRequest(null).Body == "{}" && Providers.KiroRequest("""{"arn":"arn:aws:codewhisperer:eu-central-1:1:profile/A"}""").Url == "https://q.eu-central-1.amazonaws.com/");
foreach (var arn in new[] { """{"name":"x"}""", """{"arn":"arn:aws:codewhisperer:ap-south-9:1:profile/A"}""", """{"arn":"arn:aws:iam:us-east-1:1:profile/A"}""" }) { var ok = false; try { Providers.KiroRequest(arn); } catch (QuotaException) { ok = true; } Check("kiro refuses " + arn, ok); }
var ze = Providers.ParseZed(J("""{"plan":{"plan_v3":"zed_free","usage":{"edit_predictions":{"used":500,"limit":{"limited":2000}}},"subscription_period":{"ended_at":"2027-01-13T00:00:00Z"}}}"""), now);
Same("zed", $"{ze.Plan} {Pcts(ze)} {ze.Windows[0].Detail}", "Zed Free 25 剩 1,500 / 2,000");
Same("zed unlimited", Facts(Providers.ParseZed(J("""{"plan":{"plan_v3":"zed_pro_trial","usage":{"edit_predictions":{"used":0,"limit":"unlimited"}},"subscription_period":null}}"""), now)), "不限量");
var jb = Providers.ParseJetBrains("""<application><component name="AIAssistantQuotaManager2"><option name="nextRefill" value="{&#10;  &quot;type&quot;: &quot;Known&quot;, &quot;next&quot;: &quot;2027-01-10T17:00:32.124Z&quot;}" /><option name="quotaInfo" value="{&#10; &quot;current&quot;: &quot;346495.294&quot;, &quot;maximum&quot;: &quot;6489986.397&quot;, &quot;tariffQuota&quot;: {&quot;current&quot;: &quot;346495.294&quot;, &quot;maximum&quot;: &quot;1000000&quot;, &quot;available&quot;: &quot;653504.706&quot;}, &quot;topUpQuota&quot;: {&quot;current&quot;: &quot;0&quot;, &quot;maximum&quot;: &quot;5489986.397&quot;, &quot;available&quot;: &quot;5489986.397&quot;}}" /></component></application>""", now);
Same("jetbrains", $"{Pcts(jb)} {jb.Windows[0].Detail} {Facts(jb)} {jb.Windows[0].ResetsAt?.Year}", "34.65 剩 6.54 / 10 54.9 2027");
Check("jetbrains broken", Bad(() => Providers.ParseJetBrains("<a", now)) != null && Bad(() => Providers.ParseJetBrains("<a/>", now)) != null);
const string q1 = "2026-10-05 15:27:49,811 [   8326]   INFO - #c.i.m.l.c.q.QuotaManager2Impl - New quota state is: Available(current=1, maximum=2, until=2028-09-22T21:00:00Z, tariffQuota=QuotaDetails(current=346495.294, maximum=1000000, available=653504.706), topUpQuota=QuotaDetails(current=0, maximum=5489986.397, available=5489986.397))";
const string q2 = "2026-10-05 15:21:27,386 [2707002]   INFO - #c.i.m.l.c.q.QuotaManager2Impl - New quota refill state is: Known(next=2027-01-11T17:00:30.231Z, tariff=x)";
const string q3 = """2026-10-12 04:47:16,090 [1]   INFO - #x - Received message from junie: quota_update:{"tariffQuota":{"current":{"amount":"16966.18"},"maximum":{"amount":"1000000"},"available":{"amount":"983033.82"}}}""";
Same("jetbrains log", Pcts(Providers.JetBrainsLog(q2 + "\n" + q1 + "\n")!.Value.Read(now)), "34.65");
Same("jetbrains junie", Pcts(Providers.JetBrainsLog(q1 + "\n" + q3 + "\n")!.Value.Read(now)), "1.7");
Check("jetbrains unknown newest", Providers.JetBrainsLog(q1 + "\n2026-10-12 04:47:16,090 QuotaManager2Impl - New quota state is: Unknown") is null && Providers.JetBrainsLog("") is null);
Same("cline", Pcts(Providers.ParseCline(J("""{"success":true,"data":{"limits":[{"type":"five_hour","percentUsed":12.5,"resetsAt":"2026-07-16T10:20:30Z"},{"type":"other","percentUsed":77},{"type":"weekly","percentUsed":34},{"type":"monthly","percentUsed":56.75,"resetsAt":null}]}}"""), now)), "12.5,34,56.75");
Check("cline none", Bad(() => Providers.ParseCline(J("""{"success":true,"data":{"limits":[]}}"""), now)) != null && Bad(() => Providers.ParseCline(J("""{"success":false}"""), now)) != null);
Check("cline sign-in", Providers.PickCline(J("""{"providers":{"cline":{"settings":{"apiKey":"key-1","auth":{"accessToken":"abc"}}}}}""")) == "workos:abc" && Providers.PickCline(J("""{"providers":{"cline":{"settings":{"apiKey":"key-1"}}}}""")) == "key-1" && Providers.PickCline(J("{}")) is null);
var kl = Providers.ParseKilo(J("""[{"result":{"data":{"creditBlocks":[{"balance_mUsd":15000000,"amount_mUsd":19000000},{"balance_mUsd":5000000,"amount_mUsd":5000000}]}}},{"result":{"data":{"subscription":{"tier":"tier_19","currentPeriodUsageUsd":7.125,"currentPeriodBaseCreditsUsd":19.0,"currentPeriodBonusCreditsUsd":9.5,"nextBillingAt":"2027-03-28T04:00:00.000Z"}}}}]"""), now);
Same("kilo", $"{kl.Plan} {Pcts(kl)}", "Kilo Pass Starter 16.67,25");
Same("kilo empty", Facts(Providers.ParseKilo(J("""[{"result":{"data":{"json":{"creditBlocks":[],"totalBalance_mUsd":0}}}},{"result":{"data":{"json":{"subscription":null}}}}]"""), now)), "$0.00");
Check("kilo refused", Bad(() => Providers.ParseKilo(J("""[{"error":{"json":{"data":{"code":"UNAUTHORIZED"}}}}]"""), now))?.Fix == Fix.Key);
var a1 = Providers.ParseAmp("Signed in as user@example.com (u)\n**Amp Megawatt Tier:** agent usage $18.57 of $20 remaining (93%), orb usage 732.8h of 750h a1.small orb hours remaining (98%) - period 2026-12-13 to 2027-01-13, resets upon renewal in 18 days\nIndividual credits: $20 remaining (x)", now);
Same("amp tier", $"{a1.Plan} {Pcts(a1)} {Facts(a1)} {a1.Windows[0].ResetsAt:yyyy-MM-dd}", "Megawatt 7.15,2.29 $20.00 2027-01-13");
var a2 = Providers.ParseAmp("Signed in as f@example.test\nSubscription Gigawatt: 73% other usage and 91% orb usage remaining - resets upon renewal in 1 month\nAmp Free: 61% remaining today (resets daily)\nWorkspace meow: $5.33 remaining (y)\nWorkspace Acme: usage paid by your enterprise", now);
Same("amp subscription", $"{a2.Plan} {Pcts(a2)} {Facts(a2)}", "Gigawatt 27,9,39 $5.33,由企業支付");
var a3 = Providers.ParseAmp("Amp Free: $6/$10 remaining (replenishes +$0.5/hour)", now);
Check("amp free", a3.Windows.Single() is { UsedPercent: 40 } a30 && a30.ResetsAt == now.AddHours(8));
Check("amp signed out", Bad(() => Providers.ParseAmp("Please log in first", now))?.Fix == Fix.Login);
var me = J("""{"organization":{"subscription":{"factoryTier":"team","orbSubscription":{"plan":{"name":"Pro"}}}}}""");
var f1 = Providers.ParseFactory(me, J("""{"usesTokenRateLimitsBilling":true,"extraUsageBalanceCents":1250,"limits":{"standard":{"fiveHour":{"usedPercent":42.5,"secondsRemaining":3600},"weekly":{"usedPercent":12,"windowEnd":"2027-01-03T00:00:00Z"},"monthly":{"usedPercent":5,"windowEnd":1801761600000}},"core":{"fiveHour":{"usedPercent":0}}}}"""), null, now);
Check("factory", f1.Plan == "Pro" && Pcts(f1) == "42.5,12,5" && Facts(f1) == "$12.50" && f1.Windows[0].ResetsAt == now.AddHours(1));
Same("factory ended window", Pcts(Providers.ParseFactory(me, J("""{"usesTokenRateLimitsBilling":true,"limits":{"standard":{"fiveHour":{"usedPercent":42.5,"windowEnd":"2026-01-03T00:00:00Z"}}}}"""), null, now)), "0");
Same("factory tokens", Pcts(Providers.ParseFactory(me, null, J("""{"usage":{"endDate":1801761600000,"standard":{"userTokens":5000000,"totalAllowance":20000000,"usedRatio":0},"premium":{"userTokens":0,"totalAllowance":100,"usedRatio":0}}}"""), now)), "25,0");
Check("dotenv", Providers.DotEnv("# key\nOTHER=1\nexport FACTORY_API_KEY=\"fk-abc\"\n", "FACTORY_API_KEY") == "fk-abc" && Providers.DotEnv("FACTORY_API_KEY = fk-xyz\r\n", "FACTORY_API_KEY") == "fk-xyz" && Providers.DotEnv("FACTORY_API_KEY=", "FACTORY_API_KEY") is null);
var c1 = J("""{"credits":{"monthlyCredits":7.69,"purchasedCredits":0},"windowLimits":{"fiveHour":{"used":0.0,"cap":14,"resetAt":0},"weekly":{"used":0.05,"cap":35,"resetAt":1797683379006}}}""");
Same("command code", $"{Pcts(Providers.ParseCommandCode(c1, null, now))} {Facts(Providers.ParseCommandCode(c1, null, now))}", "0,0.14 $7.69");
var c2 = Providers.ParseCommandCode(c1, J("""{"success":true,"data":{"planId":"individual-goat","currentPeriodEnd":"2027-01-10T00:00:00Z"}}"""), now);
Check("command code plan", c2.Plan == "GOAT" && c2.Windows[2].Detail == "$62.31 / $70.00" && c2.Windows[0].ResetsAt is null);
Same("command code strings", Pcts(Providers.ParseCommandCode(J("""{"credits":{"monthlyCredits":7.25,"purchasedCredits":2,"monthlyCreditsGranted":10,"windowLimits":{"fiveHour":{"cap":"4","used":"1","resetAt":"1780200000"},"weekly":{"cap":20,"used":4}}}}"""), null, now)), "25,20,27.5");
var no = Providers.ParseNous(J("""{"subscription":{"plan":"Ultra","monthly_credits":0},"paid_service_access":{"total_usable_credits":12.5},"usage_window":{"gauges":[{"id":"week","scope":"all","used_bp":3915,"resets_at_ms":1798485692221},{"id":"day","scope":"all","used_bp":120},{"id":"day","scope":"all","used_bp":200},{"id":"month","scope":"org","used_bp":10},{"id":"month","scope":"all","used_bp":10001},{"id":"top_tier","scope":"top_tier","used_bp":10000}]}}"""), now);
Same("nous", $"{no.Plan} {Pcts(no)} {Facts(no)}", "Ultra 1.2,39.15,100 $12.50");
Same("nous older plan", Pcts(Providers.ParseNous(J("""{"subscription":{"plan":"Pro","monthly_credits":"20","credits_remaining":5},"purchased_credits_remaining":3}"""), now)), "75");
Check("nous token stays home", Providers.PickNous(J("""{"providers":{"nous":{"access_token":"t","portal_base_url":"https://evil.example/nousresearch.com"}}}"""))?.Portal == "https://portal.nousresearch.com" && Providers.PickNous(J("""{"credential_pool":{"nous":[{"access_token":"a","expires_at":"2026-01-01T00:00:00Z"},{"access_token":"b","expires_at":"2027-01-01T00:00:00Z"}]}}"""))?.Token == "b" && Providers.PickNous(J("{}")) is null);
Same("augment", Pcts(Providers.ParseAugment(J("""{"usageUnitsRemaining":750,"usageUnitsConsumedThisBillingCycle":250}"""), null, now)), "25");
var g1 = Providers.ParseAuggie("Max Plan 450,000 credits / month\n11,657 remaining · 953,170 / 964,827 credits used\n2 days remaining in this billing cycle (ends 1/8/2027)", now);
Same("auggie", $"{g1.Plan} {Pcts(g1)} {g1.Windows[0].ResetsAt:M/d/yyyy}", "Max Plan 98.79 1/8/2027");
Same("auggie newer", Pcts(Providers.ParseAuggie("319,054 credits remaining                     Max Plan\n450,000 credits / month\n9 days remaining in this billing cycle (ends 1/9/2027)", now)), "29.1");
Check("auggie signed out", Bad(() => Providers.ParseAuggie("Authentication failed. Run 'auggie login' to sign in.", now))?.Fix == Fix.Login);
var tr = Providers.ParseTrae(J("""{"is_credits_billing":true,"usage_summary":{"total_amount":10000,"consumed_amount":2000},"user_entitlement_pack_list":[{"group_type":4,"status":1,"display_desc":"x"},{"group_type":0,"status":1,"display_desc":"Pro"}]}"""), now);
Same("trae", $"{tr.Plan} {Pcts(tr)}", "Pro 20");
foreach (var t in new[] { """{"is_credits_billing":true}""", """{"is_credits_billing":true,"usage_summary":{"total_amount":100,"consumed_amount":-1}}""", """{"code":1001}""", """{"is_credits_billing":false}""" }) Check("trae " + t, Bad(() => Providers.ParseTrae(J(t), now)) != null);
var inner = J(JsonSerializer.Serialize("""{"token":"jwt","expiredAt":"2099-01-01T00:00:00Z","host":"https://evil.example/trae.cn"}"""));
Check("trae token stays home", Providers.PickTrae(inner) is ("jwt", "https://api.trae.cn") && Providers.PickTrae(J("""{"token":"jwt","host":"https://api-cn.trae.cn/"}"""))?.Host == "https://api-cn.trae.cn" && Providers.PickTrae(J("""{"token":"jwt","expiredAt":"2020-01-01T00:00:00Z"}""")) is null && Providers.PickTrae(null) is null);
var noon27 = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
Same("openai costs", Facts(Providers.ParseOpenAICosts(J("""{"data":[{"start_time":1766707200,"results":[{"amount":{"value":9,"currency":"eur"}}]},{"start_time":1798243200,"results":[{"amount":{"value":1.25,"currency":"usd"}}]},{"start_time":1798156800,"results":[{"amount":{"value":"2.5","currency":"usd"}}]}],"has_more":false}"""), noon27)), "$1.25,$3.75");
Same("openai balance", Facts(Providers.ParseOpenAIGrants(J("""{"total_granted":20,"total_available":12.5}"""), now)), "$12.50");
Same("claude platform", Facts(Providers.ParseClaudePlatform(J("""{"data":[{"cost":{"amount":"41280.000000"}}],"data_refreshed_at":"2026-12-26T02:00:00Z"}"""), J("""{"data":[],"data_refreshed_at":null}"""), now)), "$412.80");
Check("claude platform no data yet", Bad(() => Providers.ParseClaudePlatform(J("""{"data":[],"data_refreshed_at":null}"""), null, now)) != null);
var mn = Providers.ParseManus(J("""{"totalCredits":1500,"refreshCredits":75,"maxRefreshCredits":300}"""), now);
Same("manus", $"{Pcts(mn)} {Facts(mn)}", "75 1,500");
Same("qwen", Pcts(Providers.ParseQwen(J("""{"data":{"Data":"{\"x\":{\"per5HourPercentage\":0.25,\"per1WeekPercentage\":40,\"per1WeekResetTime\":1800000000000}}"}}"""), now)), "25,40");
var al = Providers.ParseAlibaba(J(JsonSerializer.Serialize(new { data = """{"codingPlanInstanceInfos":[{"planName":"Pro","codingPlanQuotaInfo":{"per5HourUsedQuota":120,"per5HourTotalQuota":1200,"per5HourQuotaNextRefreshTime":1800000000000,"perWeekUsedQuota":900,"perWeekTotalQuota":9000,"perBillMonthUsedQuota":9000,"perBillMonthTotalQuota":90000}}]}""" })), now);
Same("alibaba", $"{al.Plan} {Pcts(al)}", "Pro 10,10,10");
Check("alibaba signed out / no plan", Bad(() => Providers.ParseAlibaba(J("""{"code":"ConsoleNeedLogin"}"""), now))?.Fix == Fix.Key && Bad(() => Providers.ParseAlibaba(J("""{"data":{"codingPlanInstanceInfos":[]}}"""), now))?.Fix == Fix.None);
Check("console token", Providers.SecToken("""<script>window.ALIYUN_CONSOLE_CONFIG = { CHANNEL: "", SEC_TOKEN: "abc123XYZ", LOCALE: "zh" };</script>""") == "abc123XYZ" && Providers.SecToken("""{"sec_token":"q"}""") == "q" && Providers.SecToken("<html>") is null);
var mi = Providers.ParseMiMo(J("""{"code":0,"data":{"balance":"88.50","currency":"CNY"}}"""), J("""{"code":0,"data":{"planCode":"Pro","expired":false}}"""), J("""{"code":0,"data":{"monthUsage":{"items":[{"used":3000000,"limit":10000000}]}}}"""), now);
Same("mimo", $"{mi.Plan} {Pcts(mi)} {Facts(mi)}", "Pro 30 ¥88.50");
Check("mimo refused", Bad(() => Providers.ParseMiMo(J("""{"code":401}"""), null, null, now))?.Fix == Fix.Key);
var notCookie = false; try { Providers.CookieHeader("sk-0123"); } catch (QuotaException) { notCookie = true; }
Check("cookie and token", notCookie && Providers.CookieHeader(" Cookie: a=1; b=2 ") == "a=1; b=2" && Providers.Token("Authorization: Bearer x.y") == "x.y" && Providers.Token(" k ") == "k");
Check("ids are unique", Providers.All.Select(p => p.Id).Distinct().Count() == 34 && Providers.All.Count == 34);

// Money: currencies, budgets, low balance
Currency.Rates = Currency.Parse("""{"result":"success","rates":{"USD":1,"TWD":32.5,"CNY":7.1,"JPY":150,"BAD":0}}""");
Same("currency formats", string.Join(" ", Currency.Format(1234.5, "USD"), Currency.Format(1234.5, "TWD"), Currency.Format(-1.5, "CNY"), Currency.Format(2, "XXX")), "$1,234.50 NT$1,235 -¥1.50 XXX 2.00");
Currency.Current = "TWD"; Same("currency converts", Currency.Usd(10), "NT$325");
Currency.Current = "EUR"; Same("no rate stays in dollars", Currency.Usd(10), "$10.00");
Currency.Current = "USD";
Check("cross rates", Math.Abs(Currency.Convert(71, "CNY", "TWD")!.Value - 325) < 1e-9 && Currency.Convert(5, "EUR", "EUR") == 5 && Currency.Convert(5, "BAD", "USD") is null && Currency.Parse("""{"result":"error"}""").Count == 0);
var said = new List<string>();
string Budgets(double? d, double? m, double? day, double? month, DateTime at) => string.Join(",", Budget.Check(d, m, day, month, said, at).Select(a => (a.Month ? "m" : "d") + a.Level));
var d1 = new DateTime(2026, 12, 30, 9, 0, 0);
Same("budget steps", string.Join("|", Budgets(10, 100, 7.9, 50, d1), Budgets(10, 100, 8, 50, d1), Budgets(10, 100, 9, 85, d1), Budgets(10, 100, 10, 85, d1), Budgets(10, 100, 50, 85, d1)), "|d80|m80|d100|");
Same("budget next day, next month", string.Join("|", Budgets(10, 100, 12, 85, d1.AddDays(1)), Budgets(10, 100, 0, 0, d1.AddDays(2)), Budgets(10, 100, 9, 120, d1.AddDays(2))), "d100||d80,m100");
Check("budget off or rate unknown", Budgets(null, 0, 999, 999, d1.AddDays(3)) == "" && Budgets(10, 10, null, null, d1.AddDays(3)) == "" && said.All(k => k.StartsWith("month|2027-01")));
var low = new List<string>();
Same("low balance once per dip", string.Join("", new double?[] { 6, 4, 3, null, 2, 7, 4 }.Select(b => Budget.FellBelow("x", b, 5, low) ? "1" : "0")), "0100001");
Check("low balance off", !Budget.FellBelow("x", 1, null, low) && low.Count == 0);
var rich = new ProviderSnapshot("", [], now, [new("b", "", 71, "CNY"), new("b", "", 10, "USD"), new("other", "x")]);
Check("balance sums currencies", Math.Abs(Budget.Balance(rich, "USD")!.Value - 20) < 1e-9 && Budget.Balance(rich, "EUR") is null && Budget.Balance(new("", [], now), "USD") is null);
Check("deepseek has an amount", Providers.ParseMiMo(J("""{"code":0,"data":{"balance":"88.50","currency":"CNY"}}"""), null, null, now).Facts![0] is { Amount: 88.5, Currency: "CNY" });
Currency.Rates = new Dictionary<string, double>();

// Service status
string Up(string id, string json) => ServiceStatus.Read(id, json) is { } x ? $"{x.Level} {x.Text}" : "null";
const string okParts = """{"id":"1","name":"Claude Code","status":"operational"},{"id":"2","name":"Claude API (api.anthropic.com)","status":"operational"}""";
Same("status ok", Up("claude", "{\"status\":{\"indicator\":\"none\"},\"components\":[" + okParts + "],\"incidents\":[]}"), "Ok 服務正常");
Same("status elsewhere is not ours", Up("claude", "{\"status\":{\"indicator\":\"critical\"},\"components\":[" + okParts + """,{"id":"3","name":"Claude Cowork","status":"major_outage"}],"incidents":[{"name":"Cowork is down","components":[{"id":"3","name":"Claude Cowork"}]}]}"""), "Ok 服務正常");
Same("status incident before the band moves", Up("claude", "{\"status\":{\"indicator\":\"minor\"},\"components\":[" + okParts + """],"incidents":[{"name":"Elevated errors","components":[{"id":"1","name":"Claude Code"}]}]}"""), "Minor Elevated errors");
Same("status part down", Up("claude", """{"status":{"indicator":"major"},"components":[{"name":"Claude Code","status":"partial_outage"},{"name":"Claude API","status":"degraded_performance"}]}"""), "Major Claude Code · 部分故障");
Same("status by an incident's words", Up("codex", """{"status":{"indicator":"minor"},"components":[{"name":"CLI","status":"operational"}],"incidents":[{"name":"Codex is slow"}]}"""), "Minor Codex is slow");
Same("status whole page", Up("manus", """{"status":{"indicator":"minor"},"components":[{"name":"x","status":"operational"}],"incidents":[{"name":"Slow"}]}"""), "Minor Slow");
Same("status instatus", Up("zed", """{"components":[{"name":"Agent","status":"MAJOROUTAGE"},{"name":"Edit Prediction","status":"OPERATIONAL"}]}"""), "Critical Agent · 重大故障");
Same("status better stack", Up("nous", """{"data":{"attributes":{"aggregate_state":"degraded"}},"included":[{"type":"status_page_resource","attributes":{"public_name":"Inference availability","status":"degraded"}}]}"""), "Minor Inference availability · 輕微故障");
Same("status google", Up("antigravity", """[{"end":null,"status_impact":"SERVICE_OUTAGE","external_desc":"Gemini down\nmore","affected_products":[{"title":"Vertex Gemini API"}]},{"end":"2026-01-01","affected_products":[{"title":"Gemini"}]}]"""), "Major Gemini down");
Same("status google ok", Up("antigravity", """[{"end":null,"status_impact":"SERVICE_OUTAGE","affected_products":[{"title":"Cloud SQL"}]}]"""), "Ok 服務正常");
Check("status unreadable says nothing", Up("claude", "<html>") == "null" && Up("claude", "{}") == "null" && Up("nous", "{}") == "null" && Up("antigravity", "{}") == "null" && Up("qwen", "{}") == "null");

// Reset calendar and the reset moment
ProviderState State(string id, params QuotaWindow[] w) => new(Providers.All.First(p => p.Id == id)) { Snapshot = new("", w, now) };
var cal = ResetCalendar.Upcoming([State("claude", new("a", "A", 1, now.AddDays(2)), new("p", "P", 1, now.AddMinutes(-1)), new("n", "N", 1, null)), State("codex", new("b", "B", 1, now.AddDays(2).AddSeconds(-1)), new("c", "C", 1, now.AddSeconds(1)))], now);
Same("reset calendar", string.Join("|", cal.SelectMany(x => x.Entries).Select(e => e.Window.Label)), "C|B|A");
var again = new AlertEngine();
again.Evaluate("x", new("", [new("w", "W", 97, now.AddHours(1), TimeSpan.FromHours(5))], now), 80, 95, now);
Check("a reset knows what was used", again.Evaluate("x", new("", [new("w", "W", 2, now.AddHours(6), TimeSpan.FromHours(5))], now), 80, 95, now.AddHours(2)).Single() is { Kind: AlertKind.Reset, Before: 97 });
var fresh = State("codex"); fresh.Resets["w"] = now;
Check("just reset lasts ten minutes", fresh.JustReset("w", now.AddMinutes(9)) && !fresh.JustReset("w", now.AddMinutes(10)) && !fresh.JustReset("v", now));

// Languages
Check("culture", L.FromCulture("zh-TW") == Lang.Hant && L.FromCulture("zh-CN") == Lang.Hans && L.FromCulture("zh-Hans-SG") == Lang.Hans && L.FromCulture("ja-JP") == Lang.En);
L.Current = Lang.En; Check("english", L.Window(TimeSpan.FromHours(5)) == "5 hours"); L.Current = Lang.Hant;

// Keys: a throwaway entry in Credential Manager
var kid = "selftest-" + Guid.NewGuid().ToString("N");
Check("key saved, read, removed", Secrets.Read(kid) is null && Secrets.Write(kid, " sk-測試 ") && Secrets.Read(kid) == "sk-測試" && Secrets.Write(kid, "") && Secrets.Read(kid) is null);

var longCookie = string.Concat(Enumerable.Range(0, 500).Select(i => $"n{i}=v{i}; "));
Check("long cookie saved whole, then shorter, then removed", Secrets.Write(kid, longCookie) && Secrets.Read(kid) == longCookie.Trim() && Secrets.Write(kid, "short") && Secrets.Read(kid) == "short" && Secrets.Write(kid, null) && Secrets.Read(kid) is null && !Secrets.Write(kid, new string('x', 30000)));

// Token logs
var cl = Spend.Claude(["""{"type":"assistant","timestamp":"2026-12-26T01:00:00Z","requestId":"r","cwd":"C:\\code\\app","message":{"id":"m","model":"claude-x","usage":{"input_tokens":10,"output_tokens":5,"cache_read_input_tokens":100,"cache_creation_input_tokens":20,"cache_creation":{"ephemeral_1h_input_tokens":20,"ephemeral_5m_input_tokens":0}}}}""",
    """{"type":"assistant","timestamp":"2026-12-26T01:00:01Z","requestId":"r","message":{"id":"m","model":"claude-x","usage":{"input_tokens":10,"output_tokens":50}}}""", "{broken \"assistant\"", """{"type":"user","message":"assistant"}"""]);
Check("claude log, repeats merged", cl.Single().Output == 50);
var cx = Spend.Codex(["""{"type":"session_meta","payload":{"cwd":"/home/a/proj"}}""", """{"type":"turn_context","payload":{"model":"gpt-x"}}""", """{"timestamp":"2026-12-26T01:00:00Z","type":"event_msg","payload":{"type":"token_count","info":{"last_token_usage":{"input_tokens":100,"cached_input_tokens":80,"output_tokens":7}}}}""", """{"timestamp":"2026-12-26T01:00:02Z","type":"event_msg","payload":{"type":"token_count","info":null}}"""]);
Check("codex log", cx.Single() is { Model: "gpt-x", Project: "proj", Input: 20, Read: 80, Output: 7 });
var rate = new Pricing(Pricing.Parse("""{"gpt-x":{"input_cost_per_token":1e-6,"output_cost_per_token":1e-5,"cache_read_input_token_cost":1e-7},"free":{"input_cost_per_token":0,"output_cost_per_token":0}}"""));
Check("price", Math.Abs(rate.For("GPT-X-20261201")!.Cost(cx[0]) - (20 + 70 + 8) / 1e6) < 1e-12 && rate.For("free") is null && rate.For("other") is null);

// Settings
var dir = Directory.CreateTempSubdirectory("qb").FullName; var path = Path.Combine(dir, "s", "settings.json");
Check("missing file", Settings.Load(path).Warn == 80);
var set = new Settings { Warn = 70, CardLeft = 5, Alerts = e1.Memory, Usage = { ["a"] = log } }; set.Save(path);
var back = Settings.Load(path);
Check("round trip", back.Warn == 70 && back.CardLeft == 5 && back.Alerts.Count == 1 && back.Usage["a"].Days.Count == 1 && back.Usage["a"].Peak == 3);
Check("alerts survive restart", Ev(new AlertEngine(back.Alerts), 91, r1.AddHours(5), later).Count == 0);
File.WriteAllText(path, "{broken"); Check("corrupt file", Settings.Load(path).Critical == 95);
File.WriteAllText(path, """{"Warn":99,"Critical":10,"Alerts":null}"""); Check("bad thresholds", Settings.Load(path) is { Warn: 80, Critical: 95, Alerts: not null, Usage: not null, Hotkey: true });
Directory.Delete(dir, true);

Console.WriteLine($"{passed} passed, {failed} failed");
return failed;
