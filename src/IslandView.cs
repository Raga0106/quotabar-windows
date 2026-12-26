using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>The opened island: quota, use and overview pages.</summary>
static class IslandView
{
    public static readonly string[] ChartStyles = ["bar", "ring", "stepped", "number"];
    public static string ChartName(string c) => c switch { "ring" => L.T("圓環", "圆环", "Ring"), "stepped" => L.T("階梯", "阶梯", "Stepped"), "number" => L.T("數字", "数字", "Number"), _ => L.T("條形", "条形", "Bar") };

    public static UIElement Open(App app, Theme t, DateTimeOffset now)
    {
        var s = app.Settings;
        void Set(Action a) { a(); app.Save(); app.Render(); }
        var tabs = QuotaView.Buttons(new[] { ("quota", L.T("額度", "额度", "Quota")), ("usage", L.T("用量", "用量", "Use")), ("overview", L.T("總覽", "总览", "Overview")) }
            .Select(x => (UIElement)QuotaView.Link(x.Item2, t, () => Set(() => s.IslandPage = x.Item1), s.IslandPage == x.Item1 ? t.Track : null)).ToArray());
        var tools = QuotaView.Buttons();
        if (s.IslandPage == "quota")
        {
            var chart = QuotaView.Link(ChartName(s.IslandChart), t, () => Set(() => s.IslandChart = ChartStyles[(Math.Max(0, Array.IndexOf(ChartStyles, s.IslandChart)) + 1) % ChartStyles.Length]));
            chart.ToolTip = L.T("換一種圖表", "换一种图表", "Change the chart");
            tools.Children.Add(chart);
        }
        else tools.Children.Add(QuotaView.Link(L.T("分享", "分享", "Share"), t, app.OpenShare));
        tools.Children.Add(QuotaView.Link(app.Refreshing ? L.T("更新中…", "更新中…", "Updating…") : L.T("重新整理", "刷新", "Refresh"), t, () => _ = app.Refresh()));
        tools.Children.Add(QuotaView.Link(L.T("設定", "设置", "Settings"), t, () => app.OpenSettings()));
        var head = QuotaView.Row(tabs, tools);
        head.Margin = new(-6, 0, -6, 12);
        return new StackPanel { Children = { head, s.IslandPage switch { "usage" => Use(app, t), "overview" => Overview(app, t), _ => Quota(app, t, now) } } };
    }

    static UIElement Two(IReadOnlyList<UIElement> items)
    {
        var g = new Grid();
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0) g.ColumnDefinitions.Add(new() { Width = new(18) });
            g.ColumnDefinitions.Add(new());
            Grid.SetColumn(items[i], i * 2);
            g.Children.Add(items[i]);
        }
        return g;
    }

    static StackPanel Block(ProviderState p, Theme t, UIElement inside)
    {
        var name = QuotaView.Row(QuotaView.Text(p.Name, t.Text, 13, true), QuotaView.Text(p.Error is not null && p.Snapshot is not null ? L.T("資料未更新", "数据未更新", "Out of date") : p.Snapshot?.Plan ?? "", p.Error is not null && p.Snapshot is not null ? t.Warn : t.Muted, 11));
        name.Margin = new(0, 0, 0, 7);
        return new StackPanel { Margin = new(0, 0, 0, 16), Children = { name, inside } };
    }

    static UIElement Quota(App app, Theme t, DateTimeOffset now)
    {
        var root = new StackPanel();
        foreach (var p in app.Providers)
        {
            var tiles = (p.Snapshot?.Windows ?? []).Take(2).Select(w => Tile(w, app.Settings, t, now)).ToList();
            if (tiles.Count > 0) { root.Children.Add(Block(p, t, Two(tiles))); continue; }
            var facts = string.Join("   ", (p.Snapshot?.Facts ?? []).Select(f => $"{f.Label} {f.Value}"));
            root.Children.Add(Block(p, t, QuotaView.Text(facts != "" ? facts : p.Error ?? L.T("讀取中…", "读取中…", "Reading…"), facts != "" ? t.Text : t.Muted, 12)));
        }
        return root;
    }

    static UIElement Tile(QuotaWindow w, Settings s, Theme t, DateTimeOffset now)
    {
        var expired = w.IsExpired(now);
        var v = expired ? 0 : s.ShowRemaining ? 100 - w.UsedPercent : w.UsedPercent;
        var color = expired ? t.Muted : t.Level(w.UsedPercent, s);
        var figure = expired ? "–" : $"{v:0}%";
        var when = w.ResetsAt is { } r && !expired ? QuotaView.At(r, now) + L.T(" 重置", " 重置", " reset") : "";
        var label = QuotaView.Text(w.Label, t.Muted, 11.5);
        if (s.IslandChart == "ring")
        {
            var ring = new Grid { Width = 58, Height = 58, Children = { new Ring { Width = 58, Height = 58, Used = v, Thickness = 6, Track = t.Track, Fill = color }, Center(QuotaView.Text(figure, t.Text, 13, true)) } };
            var side = new StackPanel { Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { label, QuotaView.Text(when, t.Muted, 11) } };
            return new StackPanel { Orientation = Orientation.Horizontal, Children = { ring, side } };
        }
        if (s.IslandChart == "number") return new StackPanel { Children = { label, QuotaView.Text(figure, color, 32, true), QuotaView.Text(when, t.Muted, 11) } };
        var chart = s.IslandChart == "stepped" ? (FrameworkElement)Charts.Steps(v, color, t.Track, 14) : Charts.Bar(v, color, t.Track, 7);
        chart.Margin = new(0, 5, 0, 5);
        return new StackPanel { Children = { QuotaView.Row(label, QuotaView.Text(figure, color, 14, true)), chart, QuotaView.Text(when, t.Muted, 11) } };
    }

    static T Center<T>(T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }

    static UIElement Use(App app, Theme t)
    {
        var root = new StackPanel();
        foreach (var p in app.Providers)
        {
            var log = p.Id switch { "claude" => "Claude Code", "codex" => "Codex", _ => null };
            if (log is null || app.Spend is not { } d) { root.Children.Add(Block(p, t, QuotaView.Text(log is null ? L.T("這個服務沒有本機紀錄，只有額度讀數", "这个服务没有本机记录，只有额度读数", "No local logs for this service, only its quota") : L.T("正在讀取本機紀錄…", "正在读取本机记录…", "Reading the logs on this PC…"), t.Muted))); continue; }
            UIElement Figure(string name, SpendData.Line l) => new StackPanel { Children = { QuotaView.Text(name, t.Muted, 11.5), QuotaView.Text(SpendData.Tokens(l.Tokens), t.Text, 26, true), QuotaView.Text("≈ " + SpendData.Money(l), t.Muted, 11.5) } };
            root.Children.Add(Block(p, t, Two([Figure(L.T("今日 token", "今日 token", "Tokens today"), d.Total(1, log)), Figure(L.T("本月 token", "本月 token", "Tokens this month"), d.Total(DateTime.Today.Day, log))])));
        }
        return root;
    }

    static UIElement Overview(App app, Theme t)
    {
        if (app.Spend is not { HasAny: true } d) return QuotaView.Text(app.Spend is null ? L.T("正在讀取本機紀錄…", "正在读取本机记录…", "Reading the logs on this PC…") : L.T("沒有找到 Claude Code 或 Codex 的紀錄", "没有找到 Claude Code 或 Codex 的记录", "No Claude Code or Codex logs were found"), t.Muted);
        UIElement Figure(string name, SpendData.Line l) => new StackPanel { Children = { QuotaView.Text(name, t.Muted, 11.5), QuotaView.Text(SpendData.Money(l), t.Text, 28, true), QuotaView.Text(SpendData.Tokens(l.Tokens) + " tokens", t.Muted, 11.5) } };
        var root = new StackPanel { Margin = new(0, 0, 0, 8), Children = { Two([Figure(L.T("今日花費", "今日花费", "Spent today"), d.Total(1)), Figure(L.T("30 天花費", "30 天花费", "Spent in 30 days"), d.Total(30))]) } };
        var by = d.By(30, e => e.Source);
        var all = by.Sum(l => l.Cost);
        foreach (var l in by)
        {
            var row = QuotaView.Row(QuotaView.Text(l.Name, t.Text, 12), QuotaView.Text(SpendData.Money(l), t.Muted, 12));
            row.Margin = new(0, 12, 0, 5);
            root.Children.Add(row);
            root.Children.Add(Charts.Steps(all > 0 ? l.Cost / all * 100 : 0, t.Good, t.Track, 11, 32));
        }
        return root;
    }
}
