using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>A year of token use with prices attached.</summary>
public sealed class SpendData(List<TokenEvent> events, Pricing prices)
{
    public readonly record struct Line(string Name, double Cost, long Tokens, bool Unpriced);
    readonly List<(TokenEvent E, double? Cost)> _rows = events.Select(e => (e, prices.For(e.Model)?.Cost(e))).ToList();
    public bool HasAny => _rows.Count > 0;

    IEnumerable<(TokenEvent E, double? Cost)> In(int days, string? log = null) { var from = DateTime.Today.AddDays(1 - days); return _rows.Where(r => r.E.Time >= from && (log is null || r.E.Source == log)); }
    public Line Total(int days, string? log = null) => Sum("", In(days, log));
    public List<Line> By(int days, Func<TokenEvent, string> key) => In(days).GroupBy(r => key(r.E)).Select(g => Sum(g.Key, g)).OrderByDescending(l => l.Cost).ThenByDescending(l => l.Tokens).ToList();
    public Dictionary<DateTime, Line> Daily(int days, string? log = null) => In(days, log).GroupBy(r => r.E.Time.Date).ToDictionary(g => g.Key, g => Sum("", g));
    static Line Sum(string name, IEnumerable<(TokenEvent E, double? Cost)> rows)
    {
        var (cost, tokens, unpriced) = (0.0, 0L, false);
        foreach (var (e, c) in rows) { cost += c ?? 0; tokens += e.Tokens; unpriced |= c is null; }
        return new(name, cost, tokens, unpriced);
    }

    public string Label(int days) { var l = Total(days); return $"{Money(l)} · {Tokens(l.Tokens)}"; }
    public static string Money(Line l) => (l.Unpriced && l.Cost == 0 ? "–" : Currency.Usd(l.Cost)) + (l.Unpriced && l.Cost > 0 ? "+" : "");
    public static string Tokens(long n) => n >= 1_000_000_000 ? $"{n / 1e9:0.0}B" : n >= 1_000_000 ? $"{n / 1e6:0.0}M" : n >= 1000 ? $"{n / 1e3:0}K" : n.ToString();
}

sealed class UsageWindow : Window
{
    readonly App _host;
    int _days = 30;

    public UsageWindow(App host)
    {
        _host = host;
        Title = L.T("QuotaBar 用量統計", "QuotaBar 用量统计", "QuotaBar usage");
        (Width, Height, MinWidth, MinHeight) = (760, 720, 620, 420);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Theme.Font;
        SourceInitialized += (_, _) => Theme.TitleBar(this);
        Render();
    }

    public void Render()
    {
        var t = Theme.Current;
        Background = t.Back;
        Theme.TitleBar(this);
        var offset = (Content as ScrollViewer)?.VerticalOffset ?? 0;
        Content = new ScrollViewer { Content = View(_host.Spend, _days, t, d => { _days = d; Render(); }, _host.OpenShare), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        ((ScrollViewer)Content).ScrollToVerticalOffset(offset);
    }

    public static UIElement View(SpendData? data, int days, Theme t, Action<int> pick, Action? share = null)
    {
        var root = new StackPanel { Margin = new(24, 20, 24, 24) };
        if (data is null) { root.Children.Add(QuotaView.Text(L.T("正在讀取本機紀錄…", "正在读取本机记录…", "Reading the logs on this PC…"), t.Muted, 14)); return root; }
        var ranges = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(-8, 0, 0, 14) };
        foreach (var d in new[] { 1, 7, 30, 90, 365 })
            ranges.Children.Add(QuotaView.Link(d == 1 ? L.T("今天", "今天", "Today") : L.T($"{d} 天", $"{d} 天", $"{d} days"), t, () => pick(d), d == days ? t.Track : null));
        root.Children.Add(share is null ? ranges : QuotaView.Row(ranges, QuotaView.Link(L.T("分享卡片", "分享卡片", "Share card"), t, share)));

        var total = data.Total(days);
        root.Children.Add(QuotaView.Text(SpendData.Money(total), t.Text, 36, true));
        root.Children.Add(QuotaView.Text($"{SpendData.Tokens(total.Tokens)} tokens · " + L.T("依公開價目估算，不是實際帳單", "按公开价目估算，不是实际账单", "Estimated at public list prices, not a bill") + (total.Unpriced ? L.T("。「+」表示有模型查不到價格，未計入", "。“+”表示有模型查不到价格，未计入", ". “+” means a model without a known price was left out") : ""), t.Muted, 12.5));
        if (!data.HasAny) { root.Children.Add(Head(L.T("沒有找到 Claude Code 或 Codex 的紀錄", "没有找到 Claude Code 或 Codex 的记录", "No Claude Code or Codex logs were found"))); return root; }

        if (days > 1)
        {
            root.Children.Add(Head(L.T("每日花費", "每日花费", "Spend by day")));
            root.Children.Add(Bars(data, days, t));
        }
        var cols = new Grid();
        cols.ColumnDefinitions.Add(new()); cols.ColumnDefinitions.Add(new() { Width = new(32) }); cols.ColumnDefinitions.Add(new());
        var left = Table(L.T("模型", "模型", "Models"), data.By(days, e => e.Model));
        var right = Table(L.T("專案", "项目", "Projects"), data.By(days, e => e.Project));
        Grid.SetColumn(right, 2);
        cols.Children.Add(left); cols.Children.Add(right);
        root.Children.Add(cols);
        root.Children.Add(Head(L.T("過去一年", "过去一年", "The past year")));
        root.Children.Add(Heat(data, t));
        return root;

        TextBlock Head(string s) { var h = QuotaView.Text(s, t.Text, 14, true); h.Margin = new(0, 24, 0, 10); return h; }
        StackPanel Table(string title, List<SpendData.Line> lines)
        {
            var p = new StackPanel { Children = { Head(title) } };
            var max = Math.Max(0.0001, lines.Count > 0 ? lines.Max(l => l.Cost) : 0);
            foreach (var l in lines.Take(8))
            {
                var name = QuotaView.Text(l.Name, t.Text, 12.5);
                (name.TextWrapping, name.TextTrimming, name.ToolTip) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, l.Name);
                p.Children.Add(QuotaView.Row(name, QuotaView.Text($"{SpendData.Money(l)}  {SpendData.Tokens(l.Tokens)}", t.Muted, 12)));
                var bar = new Grid { Height = 4, Margin = new(0, 4, 0, 10) };
                bar.ColumnDefinitions.Add(new() { Width = new(l.Cost, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new() { Width = new(max - l.Cost, GridUnitType.Star) });
                var back = new Border { Background = t.Track, CornerRadius = new(2) };
                Grid.SetColumnSpan(back, 2);
                bar.Children.Add(back);
                bar.Children.Add(new Border { Background = t.Good, CornerRadius = new(2) });
                p.Children.Add(bar);
            }
            if (lines.Count == 0) p.Children.Add(QuotaView.Text(L.T("這段時間沒有用量", "这段时间没有用量", "Nothing in this period"), t.Muted));
            return p;
        }
    }

    static string Tip(DateTime d, SpendData.Line l) => $"{d:yyyy/M/d}  {SpendData.Money(l)} · {SpendData.Tokens(l.Tokens)} tokens";

    static UIElement Bars(SpendData data, int days, Theme t)
    {
        const double h = 110;
        var daily = data.Daily(days);
        var max = Math.Max(0.01, daily.Count > 0 ? daily.Values.Max(l => l.Cost) : 0);
        var g = new Grid { Height = h };
        for (var i = 0; i < days; i++)
        {
            g.ColumnDefinitions.Add(new());
            var d = DateTime.Today.AddDays(i - days + 1);
            var l = daily.GetValueOrDefault(d);
            var hit = new Grid { Background = Brushes.Transparent, ToolTip = Tip(d, l), Children = { new Border { Height = l.Cost > 0 ? Math.Max(2, h * l.Cost / max) : 1, Background = l.Cost > 0 ? t.Good : t.Track, CornerRadius = new(days > 90 ? 0 : 2, days > 90 ? 0 : 2, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, Margin = new(days > 90 ? 0 : 1, 0, days > 90 ? 0 : 1, 0) } } };
            Grid.SetColumn(hit, i);
            g.Children.Add(hit);
        }
        var axis = QuotaView.Row(QuotaView.Text($"{DateTime.Today.AddDays(1 - days):M/d}", t.Muted, 11), QuotaView.Text($"{DateTime.Today:M/d}", t.Muted, 11));
        axis.Margin = new(0, 4, 0, 0);
        return new StackPanel { Children = { QuotaView.Text(L.T("最高 ", "最高 ", "Peak ") + Currency.Usd(max), t.Muted, 11), g, axis } };
    }

    /// <summary>53 weeks, one square a day, shaded by tokens.</summary>
    static UIElement Heat(SpendData data, Theme t)
    {
        var daily = data.Daily(365);
        var ranked = daily.Values.Select(l => l.Tokens).Order().ToList();
        var start = DateTime.Today.AddDays(-364);
        start = start.AddDays(-(int)start.DayOfWeek);
        var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 7, Columns = 53, Height = 7 * 13, HorizontalAlignment = HorizontalAlignment.Left, Width = 53 * 13 };
        for (var row = 0; row < 7; row++)
            for (var col = 0; col < 53; col++)
            {
                var d = start.AddDays(col * 7 + row);
                var l = daily.GetValueOrDefault(d);
                var level = l.Tokens == 0 ? 0 : 0.3 + 0.7 * (ranked.BinarySearch(l.Tokens) is var i && i >= 0 ? (i + 1.0) / ranked.Count : 1);
                var cell = new Grid { Margin = new(1), Visibility = d > DateTime.Today ? Visibility.Hidden : Visibility.Visible, ToolTip = Tip(d, l) };
                cell.Children.Add(new Border { Background = t.Track, CornerRadius = new(2) });
                if (level > 0) cell.Children.Add(new Border { Background = t.Good, Opacity = level, CornerRadius = new(2) });
                g.Children.Add(cell);
            }
        AutomationProperties.SetName(g, L.T("過去一年每日用量", "过去一年每日用量", "Daily use over the past year"));
        return new Viewbox { Child = g, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
    }
}
