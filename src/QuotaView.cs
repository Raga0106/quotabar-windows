using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>Builds the contents shared by the panel and the desktop card.</summary>
static class QuotaView
{
    public static Border Frame(UIElement child, Theme t) => new()
    {
        Background = t.Back, BorderBrush = t.Line, BorderThickness = new(1), CornerRadius = new(10),
        Padding = new(16, 14, 16, 14), Child = child, SnapsToDevicePixels = true,
    };

    public static TextBlock Text(string s, Brush b, double size = 12, bool bold = false) => new()
    {
        Text = s, Foreground = b, FontSize = size, FontFamily = Theme.Font, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
    };

    public static string RestartText(Updater u) => L.T($"重新啟動並更新到 {u.Version}", $"重新启动并更新到 {u.Version}", $"Restart to update to {u.Version}");

    public static UIElement Panel(App app, Theme t, DateTimeOffset now)
    {
        var root = new StackPanel();
        if (app.Updater is { State: UpdateState.Ready } u)
        {
            var b = Link(RestartText(u), t, u.Restart, t.Track);
            (b.HorizontalAlignment, b.Margin) = (HorizontalAlignment.Left, new(0, 0, 0, 12));
            root.Children.Add(b);
        }
        if (app.Settings.ShowSpend && app.Spend is { HasAny: true } spend)
        {
            var b = Link($"{L.T("今日", "今日", "Today")} {spend.Label(1)}   ·   {L.T("30 天", "30 天", "30 days")} {spend.Label(30)}", t, app.OpenUsage, t.Track);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Margin = new(0, 0, 0, 12);
            b.ToolTip = L.T("開啟用量統計", "打开用量统计", "Open usage");
            root.Children.Add(b);
        }
        foreach (var p in app.Providers)
        {
            root.Children.Add(Provider(app, p, t, now, compact: false));
            root.Children.Add(new Border { Height = 1, Background = t.Line, Margin = new(0, 12, 0, 12) });
        }
        var status = app.Refreshing ? L.T("更新中…", "更新中…", "Updating…") : app.LastRefresh is { } r ? L.T($"{Ago(now - r)}更新", $"{Ago(now - r)}更新", $"Updated {Ago(now - r)}") : "";
        root.Children.Add(Row(Text(status, t.Muted, 11.5), Buttons(
            Link(app.Settings.ShowHistory ? L.T("收起每日", "收起每日", "Hide daily") : L.T("每日用量", "每日用量", "Daily"), t, () => { app.Settings.ShowHistory ^= true; app.ApplySettings(); }),
            Link(L.T("重新整理", "刷新", "Refresh"), t, () => _ = app.Refresh()), Link(L.T("設定", "设置", "Settings"), t, () => app.OpenSettings()))));
        var more = Buttons(Link(L.T("用量統計", "用量统计", "Usage"), t, app.OpenUsage), Link(L.T("重置日曆", "重置日历", "Reset calendar"), t, app.OpenResets), Link(L.T("分享卡片", "分享卡片", "Share card"), t, app.OpenShare));
        more.Margin = new(-10, 6, 0, 0);
        root.Children.Add(more);
        return root;
    }

    public static UIElement Card(App app, Theme t, DateTimeOffset now, CardSetting? card = null)
    {
        var shown = app.Providers.Where(p => card is not { Provider.Length: > 0 } || p.Id == card.Provider).ToList();
        if (shown.Count == 0) return Text(L.T("這個服務已關閉", "这个服务已关闭", "This service is off"), t.Muted);
        if (card?.Style == "gauge") return CardViews.Gauge(shown.MaxBy(x => x.Highest(now) ?? -1)!, app.Settings, t, now);
        if (card?.Style == "trend") return CardViews.Trend(app.Spend, card.Provider, t);
        if (card?.Style == "daily") return CardViews.Daily(app.Spend, card.Provider, t);
        if (card?.Style == "ranking") return CardViews.Ranking(shown, app.Settings, t, now);
        if (card?.Style == "ring")
        {
            var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var p in shown) wrap.Children.Add(new StackPanel { Margin = new(6, 4, 6, 4), Children = { RingFor(p, app.Settings, t, now, 62), Centered(Text(p.Name, t.Muted, 11)) } });
            return wrap;
        }
        if (card?.Style == "figure")
        {
            var p = shown.MaxBy(x => x.Highest(now) ?? -1)!;
            var w = p.Tightest(now);
            var s = app.Settings;
            var big = Text(w is null ? "–" : $"{(s.ShowRemaining ? 100 - w.UsedPercent : w.UsedPercent):0}%", w is null ? t.Muted : t.Level(w.UsedPercent, s), 44, true);
            var line = Text(w is null ? p.Error ?? "" : $"{w.Label} · " + (s.ShowRemaining ? L.T("剩餘", "剩余", "left") : L.T("已用", "已用", "used")) + (w.ResetsAt is { } r ? $"\n{In(r - now)}" + L.T("重置", "重置", " resets") : ""), t.Muted, 12);
            return new StackPanel { Children = { Text(p.Name, t.Text, 14, true), big, line } };
        }
        var root = new StackPanel();
        foreach (var p in shown)
        {
            if (root.Children.Count > 0) root.Children.Add(new Border { Height = 12 });
            root.Children.Add(Provider(app, p, t, now, compact: true));
        }
        return root;
    }

    static string FixName(Fix f, string id) => f switch { Fix.Key when Providers.All.Any(p => p.Id == id && p.Cookie) => L.T("貼上 Cookie", "粘贴 Cookie", "Paste Cookie"), Fix.Login => L.T("登入", "登录", "Sign in"), Fix.Key => L.T("填入金鑰", "填写密钥", "Enter key"), _ => L.T("安裝說明", "安装说明", "How to install") };

    public static UIElement Provider(App app, ProviderState p, Theme t, DateTimeOffset now, bool compact)
    {
        var s = app.Settings;
        var root = new StackPanel();
        var stale = p.Error is not null && p.Snapshot is not null;
        var name = new StackPanel { Orientation = Orientation.Horizontal, Children = { Text(p.Name, t.Text, compact ? 12.5 : 14, true) } };
        var trouble = s.ShowStatus && p.Status is { Level: not StatusLevel.Ok };
        if (s.ShowStatus && p.Status is { } st && (trouble || !compact))
        {
            var dot = new Border { Width = 7, Height = 7, CornerRadius = new(3.5), Margin = new(7, 1, 0, 0), Background = StatusColor(st.Level, t), ToolTip = st.Text, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(dot, st.Text);
            name.Children.Add(dot);
        }
        root.Children.Add(Row(name,
            Text(stale && compact ? L.T("資料未更新", "数据未更新", "Out of date") : p.Snapshot?.Plan ?? "", stale && compact ? t.Warn : t.Muted, 11)));

        if (trouble && !compact)
        {
            var line = Link(p.Status!.Text, t, () => App.OpenUrl(p.Status.Page), t.Track);
            ((TextBlock)line.Content).Foreground = StatusColor(p.Status.Level, t);
            (line.HorizontalAlignment, line.Margin, line.ToolTip) = (HorizontalAlignment.Left, new(0, 7, 0, 0), L.T("開啟狀態頁", "打开状态页", "Open the status page"));
            root.Children.Add(line);
        }
        if (p.Snapshot is { } snap)
            foreach (var w in compact ? snap.Windows.Take(2) : snap.Windows)
                root.Children.Add(Window(w, s, t, now, compact, p.JustReset(w.Key, now) ? Charts.Color(p.Def.Color) : null));
        foreach (var f in p.Snapshot?.Facts ?? [])
        {
            var row = Row(Text(f.Label, t.Text, compact ? 11.5 : 12.5), Text(f.Value, t.Text, compact ? 12.5 : 14, true));
            row.Margin = new(0, compact ? 6 : 10, 0, 0);
            root.Children.Add(row);
        }

        var note = p.Error is { } e
            ? p.Snapshot is { } old ? compact ? null : L.T("資料未更新", "数据未更新", "Out of date") + $" ({old.FetchedAt.ToLocalTime():HH:mm}) · {e}" : e
            : p.Snapshot is null ? L.T("讀取中…", "读取中…", "Reading…") : null;
        if (note is not null)
        {
            var n = Text(note, stale ? t.Warn : t.Muted, 12);
            n.Margin = new(0, 6, 0, 0);
            root.Children.Add(n);
        }
        if (p.Fix != Fix.None)
        {
            var fix = Link(FixName(p.Fix, p.Id), t, () => _ = app.FixProvider(p), t.Track);
            fix.HorizontalAlignment = HorizontalAlignment.Left;
            fix.Margin = new(0, 8, 0, 0);
            AutomationProperties.SetName(fix, $"{p.Name} {FixName(p.Fix, p.Id)}");
            root.Children.Add(fix);
        }
        if (!compact && s.ShowHistory && s.Usage.TryGetValue(p.Id, out var log) && log.Days.Count > 1) root.Children.Add(History(log, t, now));
        return root;
    }

    /// <summary>Seven days of the weekly quota, one bar a day.</summary>
    static UIElement History(UsageLog log, Theme t, DateTimeOffset now)
    {
        const double barHeight = 28;
        var days = log.Last(7, now);
        var max = Math.Max(10, days.Max(d => d.Used ?? 0)); // a floor, so that a quiet day doesn't look like a peak
        var grid = new Grid { Margin = new(0, 4, 0, 0) };
        for (var i = 0; i < days.Count; i++)
        {
            var (day, used) = days[i];
            grid.ColumnDefinitions.Add(new());
            var today = i == days.Count - 1;
            var value = Text(used is { } u ? $"{u:0.#}%" : "–", today ? t.Text : t.Muted, 10.5);
            var bar = new Border { Height = used is > 0 ? Math.Max(2, barHeight * used.Value / max) : 2, Background = used is > 0 ? t.Good : t.Track, CornerRadius = new(2), VerticalAlignment = VerticalAlignment.Bottom, Opacity = today ? 1 : 0.65 };
            var name = Text(today ? L.T("今天", "今天", "Today") : L.T("日一二三四五六", "日一二三四五六", "SMTWTFS")[(int)day.DayOfWeek].ToString(), today ? t.Text : t.Muted, 10.5);
            foreach (var x in new[] { value, name }) x.HorizontalAlignment = HorizontalAlignment.Center;
            var col = new StackPanel { Margin = new(3, 0, 3, 0), Children = { value, new Grid { Height = barHeight, Margin = new(0, 2, 0, 2), Children = { bar } }, name } };
            AutomationProperties.SetName(col, $"{day:M/d} {(used is null ? "–" : $"{used:0.#}%")}");
            Grid.SetColumn(col, i);
            grid.Children.Add(col);
        }
        var title = Text(L.T("每天用掉的每週額度", "每天用掉的每周额度", "Weekly quota used each day"), t.Muted, 11);
        return new StackPanel { Margin = new(0, 12, 0, 0), Children = { title, grid } };
    }

    public static Brush StatusColor(StatusLevel l, Theme t) => l switch { StatusLevel.Ok => t.Good, StatusLevel.Maintenance => t.Muted, StatusLevel.Minor => t.Warn, _ => t.Bad };

    public static string Weekday(DateTime d) => L.T("日一二三四五六", "日一二三四五六", "SMTWTFS")[(int)d.DayOfWeek].ToString();

    static T Centered<T>(T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }

    /// <summary>A ring around the tightest window's figure, or the service's initial when nothing is known.</summary>
    public static FrameworkElement RingFor(ProviderState p, Settings s, Theme t, DateTimeOffset now, double size)
    {
        var used = p.Highest(now);
        var ring = new Ring { Width = size, Height = size, Used = (s.ShowRemaining ? 100 - used : used) ?? 0, Track = t.Track, Fill = used is { } u ? t.Level(u, s) : t.Muted, Thickness = size / 11 };
        var text = Centered(Text(used is null ? p.Name[..1] : $"{ring.Used:0}", used is null ? t.Muted : t.Text, size / 3.6, true));
        var g = new Grid { Width = size, Height = size, Children = { ring, text } };
        AutomationProperties.SetName(g, $"{p.Name} {(used is null ? "–" : $"{ring.Used:0}%")}");
        return g;
    }

    static UIElement Window(QuotaWindow w, Settings s, Theme t, DateTimeOffset now, bool compact, Brush? justReset)
    {
        var expired = w.IsExpired(now);
        var color = expired ? t.Muted : t.Level(w.UsedPercent, s);
        var left100 = s.ShowRemaining;
        var value = expired ? "—" : left100 ? L.T("剩 ", "剩 ", "") + $"{100 - w.UsedPercent:0}%" + L.T("", "", " left") : $"{w.UsedPercent:0}%";
        var runsOut = Pace.RunsOutAt(w, now);
        var when = expired ? L.T("已重置，等待更新", "已重置，等待更新", "Reset, waiting for an update") : w.ResetsAt is { } r ? compact ? In(r - now) : L.T($"{At(r, now)} 重置 · {In(r - now)}", $"{At(r, now)} 重置 · {In(r - now)}", $"resets {At(r, now)} · {In(r - now)}") : "";

        var track = new Grid { Height = compact ? 4 : 6, Margin = new(0, compact ? 3 : 5, 0, 0) };
        var used = expired ? 0 : left100 ? 100 - w.UsedPercent : w.UsedPercent;
        track.ColumnDefinitions.Add(new() { Width = new(used, GridUnitType.Star) });
        track.ColumnDefinitions.Add(new() { Width = new(100 - used, GridUnitType.Star) });
        var back = new Border { Background = t.Track, CornerRadius = new(3) };
        Grid.SetColumnSpan(back, 2);
        track.Children.Add(back);
        track.Children.Add(new Border { Background = color, CornerRadius = new(3), MinWidth = used > 0 ? 4 : 0 });

        if (!expired && Pace.Elapsed(w, now) is { } f)
        {
            // Where the bar would be now if the quota were used evenly.
            var at = left100 ? 1 - f : f;
            var mark = new Grid { ToolTip = L.T("平均使用的話，現在會到這裡", "平均使用的话，现在会到这里", "Even use would be here by now") };
            mark.ColumnDefinitions.Add(new() { Width = new(at, GridUnitType.Star) });
            mark.ColumnDefinitions.Add(new() { Width = new(1 - at, GridUnitType.Star) });
            var line = new Border { Width = 2, Background = t.Text, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, -2, 0, -2) };
            mark.Children.Add(line);
            Grid.SetColumnSpan(mark, 2);
            track.Children.Add(mark);
        }

        var left = new TextBlock { FontFamily = Theme.Font, FontSize = compact ? 11.5 : 12.5, Foreground = t.Text, VerticalAlignment = VerticalAlignment.Center };
        left.Inlines.Add(w.Label);
        if (justReset is not null && !expired) left.Inlines.Add(new System.Windows.Documents.Run("  ↻ " + L.T("剛剛重置", "刚刚重置", "Just reset")) { Foreground = justReset, FontSize = 11, FontWeight = FontWeights.SemiBold });
        if (compact && runsOut is { } soon) left.Inlines.Add(new System.Windows.Documents.Run(L.T($"  約 {At(soon, now)} 用完", $"  约 {At(soon, now)} 用完", $"  out by {At(soon, now)}")) { Foreground = t.Warn, FontSize = 11 });
        else if (when != "") left.Inlines.Add(new System.Windows.Documents.Run("  " + when) { Foreground = t.Muted, FontSize = 11 });
        var root = new StackPanel { Margin = new(0, compact ? 6 : 10, 0, 0) };
        root.Children.Add(Row(left, Text(value, color, compact ? 12.5 : 15, true)));
        root.Children.Add(track);
        if (!compact && runsOut is { } ro)
        {
            var warn = Text(L.T($"照目前速度，約 {At(ro, now)} 就會用完", $"按当前速度，约 {At(ro, now)} 就会用完", $"At this pace it runs out around {At(ro, now)}"), t.Warn, 11.5);
            warn.Margin = new(0, 5, 0, 0);
            root.Children.Add(warn);
        }
        if (!compact && w.Detail is { } detail)
        {
            var d = Text(detail, t.Muted, 11);
            d.Margin = new(0, 4, 0, 0);
            root.Children.Add(d);
        }
        AutomationProperties.SetName(root, $"{w.Label} {value} {when}");
        return root;
    }

    public static Grid Row(UIElement left, UIElement right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new());
        g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    public static StackPanel Buttons(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static Button Link(string text, Theme t, Action click, Brush? back = null)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 4, 8, 4));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, back ?? Brushes.Transparent));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Button)) { VisualTree = border }));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, t.Track));
        style.Triggers.Add(hover);
        var b = new Button { Style = style, Content = Text(text, t.Text), Cursor = Cursors.Hand, Margin = new(2, 0, 0, 0) };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    public static string At(DateTimeOffset r, DateTimeOffset now)
    {
        var (a, b) = (r.ToLocalTime(), now.ToLocalTime());
        return a.Date == b.Date ? $"{a:HH:mm}" : $"{a:M/d HH:mm}";
    }

    static string In(TimeSpan s) =>
        s.TotalDays >= 1 ? L.T($"{(int)s.TotalDays} 天 {s.Hours} 小時後", $"{(int)s.TotalDays} 天 {s.Hours} 小时后", $"in {(int)s.TotalDays}d {s.Hours}h") :
        s.TotalHours >= 1 ? L.T($"{(int)s.TotalHours} 小時 {s.Minutes} 分後", $"{(int)s.TotalHours} 小时 {s.Minutes} 分后", $"in {(int)s.TotalHours}h {s.Minutes}m") :
        Math.Max(1, (int)Math.Ceiling(s.TotalMinutes)) is var m ? L.T($"{m} 分鐘後", $"{m} 分钟后", $"in {m} min") : "";

    static string Ago(TimeSpan s) => s.TotalMinutes < 1 ? L.T("剛剛", "刚刚", "just now") : s.TotalHours < 1 ? L.T($"{(int)s.TotalMinutes} 分鐘前", $"{(int)s.TotalMinutes} 分钟前", $"{(int)s.TotalMinutes} min ago") : L.T($"{(int)s.TotalHours} 小時前", $"{(int)s.TotalHours} 小时前", $"{(int)s.TotalHours} h ago");
}
