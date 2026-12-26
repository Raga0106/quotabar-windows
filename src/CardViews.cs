using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>The desktop card styles beyond the plain list, rings and big figure.</summary>
static class CardViews
{
    public static double Width(string style) => style switch { "figure" => 180, "gauge" => 210, "trend" or "daily" or "ranking" => 260, _ => 230 };

    /// <summary>The log these cards count: the chosen service's own, or every one.</summary>
    static (string? Log, string Name) Source(string provider) => provider switch { "claude" => ("Claude Code", " · Claude Code"), "codex" => ("Codex", " · Codex"), _ => (null, "") };

    public static UIElement Gauge(ProviderState p, Settings s, Theme t, DateTimeOffset now)
    {
        var w = p.Tightest(now);
        var root = new StackPanel { Children = { QuotaView.Row(QuotaView.Text(p.Name, t.Text, 13, true), QuotaView.Text(w?.Label ?? "", t.Muted, 11.5)) } };
        var ring = QuotaView.RingFor(p, s, t, now, 104);
        (ring.HorizontalAlignment, ring.Margin) = (HorizontalAlignment.Center, new(0, 12, 0, 12));
        root.Children.Add(ring);
        var two = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        void Tile(string label, string value, Brush color)
        {
            var v = QuotaView.Text(value, color, 12.5, true);
            var l = QuotaView.Text(label, t.Muted, 11);
            v.HorizontalAlignment = l.HorizontalAlignment = HorizontalAlignment.Center;
            two.Children.Add(new StackPanel { Children = { v, l } });
        }
        Tile(L.T("重置", "重置", "Resets"), w?.ResetsAt is { } r ? QuotaView.At(r, now) : "–", t.Text);
        var ends = w is null ? null : Pace.RunsOutAt(w, now);
        Tile(L.T("預計用完", "预计用完", "Runs out"), w is null ? "–" : w.UsedPercent >= 100 ? L.T("已用完", "已用完", "Used up") : ends is { } e ? QuotaView.At(e, now) : L.T("夠用", "够用", "Lasts"), ends is null && w?.UsedPercent is not >= 100 ? t.Text : t.Warn);
        root.Children.Add(two);
        return root;
    }

    static UIElement Waiting(SpendData? d, Theme t) => QuotaView.Text(d is null ? L.T("正在讀取本機紀錄…", "正在读取本机记录…", "Reading the logs on this PC…") : L.T("沒有找到 Claude Code 或 Codex 的紀錄", "没有找到 Claude Code 或 Codex 的记录", "No Claude Code or Codex logs were found"), t.Muted);

    public static UIElement Trend(SpendData? data, string provider, Theme t)
    {
        if (data is not { HasAny: true }) return Waiting(data, t);
        var (log, name) = Source(provider);
        var daily = data.Daily(14, log);
        var (today, all) = (data.Total(1, log), data.Total(14, log));
        var line = new LineChart { Height = 56, Margin = new(0, 8, 0, 8), Stroke = t.Good, Values = Enumerable.Range(0, 14).Select(i => daily.GetValueOrDefault(DateTime.Today.AddDays(i - 13)).Cost).ToList() };
        return new StackPanel { Children = { QuotaView.Text(L.T("今日花費", "今日花费", "Spent today") + name, t.Muted, 12), QuotaView.Text(SpendData.Money(today), t.Text, 30, true), line,
            QuotaView.Row(QuotaView.Text(L.T("14 天 ", "14 天 ", "14 days ") + SpendData.Money(all), t.Muted, 11.5), QuotaView.Text(SpendData.Tokens(today.Tokens) + " tokens", t.Muted, 11.5)) } };
    }

    public static UIElement Daily(SpendData? data, string provider, Theme t)
    {
        if (data is not { HasAny: true }) return Waiting(data, t);
        var (log, name) = Source(provider);
        var daily = data.Daily(7, log);
        var max = Math.Max(1, daily.Count > 0 ? daily.Values.Max(l => l.Tokens) : 0);
        var cols = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new(0, 8, 0, 0) };
        for (var i = 6; i >= 0; i--)
        {
            var day = DateTime.Today.AddDays(-i);
            var n = daily.GetValueOrDefault(day).Tokens;
            var value = QuotaView.Text(n == 0 ? "–" : SpendData.Tokens(n), i == 0 ? t.Text : t.Muted, 9.5);
            var label = QuotaView.Text(QuotaView.Weekday(day), i == 0 ? t.Text : t.Muted, 11);
            (value.TextWrapping, value.HorizontalAlignment, label.HorizontalAlignment) = (TextWrapping.NoWrap, HorizontalAlignment.Center, HorizontalAlignment.Center);
            var bar = new Border { Height = n > 0 ? Math.Max(3, 64.0 * n / max) : 2, Background = n > 0 ? t.Good : t.Track, CornerRadius = new(3), VerticalAlignment = VerticalAlignment.Bottom, Opacity = i == 0 ? 1 : 0.6 };
            cols.Children.Add(new StackPanel { Margin = new(1.5, 0, 1.5, 0), Children = { value, new Grid { Height = 64, Margin = new(2, 2, 2, 3), Children = { bar } }, label } });
        }
        return new StackPanel { Children = { QuotaView.Row(QuotaView.Text(L.T("每日 token", "每日 token", "Tokens by day") + name, t.Text, 12.5, true), QuotaView.Text(SpendData.Tokens(data.Total(7, log).Tokens), t.Muted, 11.5)), cols } };
    }

    public static UIElement Ranking(IEnumerable<ProviderState> shown, Settings s, Theme t, DateTimeOffset now)
    {
        var root = new StackPanel { Children = { QuotaView.Text(L.T("最快用完", "最快用完", "Closest to the limit"), t.Text, 12.5, true) } };
        var n = 0;
        foreach (var p in shown.Where(p => p.Tightest(now) is not null).OrderByDescending(p => p.Highest(now)))
        {
            var w = p.Tightest(now)!;
            var v = s.ShowRemaining ? 100 - w.UsedPercent : w.UsedPercent;
            var row = QuotaView.Row(QuotaView.Text($"{++n}  {p.Name}  ", t.Text, 12), QuotaView.Text($"{v:0}%", t.Level(w.UsedPercent, s), 12.5, true));
            row.Margin = new(0, 9, 0, 4);
            root.Children.Add(row);
            root.Children.Add(Charts.Bar(v, t.Level(w.UsedPercent, s), t.Track, 5));
        }
        if (n == 0) root.Children.Add(QuotaView.Text(L.T("還沒有讀數", "还没有读数", "No readings yet"), t.Muted));
        return root;
    }
}
