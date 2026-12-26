using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>When each quota starts again, day by day.</summary>
sealed class ResetWindow : Window
{
    readonly App _host;

    public ResetWindow(App host)
    {
        _host = host;
        Title = L.T("QuotaBar 重置日曆", "QuotaBar 重置日历", "QuotaBar reset calendar");
        (Width, Height, MinWidth, MinHeight) = (620, 560, 480, 320);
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
        Content = new ScrollViewer { Content = View(_host.Providers, _host.Settings, t, DateTimeOffset.Now), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        ((ScrollViewer)Content).ScrollToVerticalOffset(offset);
    }

    public static UIElement View(IEnumerable<ProviderState> providers, Settings s, Theme t, DateTimeOffset now)
    {
        var root = new StackPanel { Margin = new(24, 20, 24, 24) };
        var days = ResetCalendar.Upcoming(providers, now);
        var today = now.LocalDateTime.Date;
        var strip = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new(-3, 0, -3, 6) };
        for (var i = 0; i < 7; i++)
        {
            var d = today.AddDays(i);
            var items = days.Where(x => x.Day == d).SelectMany(x => x.Entries).ToList();
            var dots = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Height = 12, Margin = new(0, 6, 0, 0) };
            foreach (var e in items.Take(6)) dots.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new(3.5), Margin = new(1.5), Background = Charts.Color(e.Provider.Def.Color) });
            TextBlock C(string x, System.Windows.Media.Brush b, double size, bool bold = false) { var y = QuotaView.Text(x, b, size, bold); y.HorizontalAlignment = HorizontalAlignment.Center; return y; }
            var cell = new Border { Margin = new(3, 0, 3, 0), Padding = new(0, 8, 0, 8), CornerRadius = new(8), Background = items.Count > 0 ? t.Track : null, BorderBrush = i == 0 ? t.Good : t.Line, BorderThickness = new(1), Child = new StackPanel { Children = { C(i == 0 ? L.T("今天", "今天", "Today") : QuotaView.Weekday(d), t.Muted, 11.5), C($"{d.Day}", t.Text, 18, true), dots } } };
            AutomationProperties.SetName(cell, $"{d:M/d} · {items.Count}");
            strip.Children.Add(cell);
        }
        root.Children.Add(strip);
        foreach (var (day, entries) in days)
        {
            var n = (day - today).Days;
            var head = QuotaView.Text((n == 0 ? L.T("今天", "今天", "Today") : n == 1 ? L.T("明天", "明天", "Tomorrow") : L.T($"{n} 天後", $"{n} 天后", $"In {n} days")) + $" · {day:M/d}" + L.T($"（{QuotaView.Weekday(day)}）", $"（{QuotaView.Weekday(day)}）", $" ({day.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture)})"), t.Text, 13.5, true);
            head.Margin = new(0, 18, 0, 4);
            root.Children.Add(head);
            foreach (var e in entries)
            {
                var dot = new Border { Width = 8, Height = 8, CornerRadius = new(4), Margin = new(0, 0, 9, 0), Background = Charts.Color(e.Provider.Def.Color) };
                var time = QuotaView.Text($"{e.At.LocalDateTime:HH:mm}", t.Text, 13, true);
                time.Width = 52;
                var row = QuotaView.Row(new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, time, QuotaView.Text($"{e.Provider.Name} · {e.Window.Label}", t.Text, 13) } },
                    QuotaView.Text(s.ShowRemaining ? L.T("剩 ", "剩 ", "") + $"{100 - e.Window.UsedPercent:0}%" + L.T("", "", " left") : L.T("已用 ", "已用 ", "") + $"{e.Window.UsedPercent:0}%" + L.T("", "", " used"), t.Level(e.Window.UsedPercent, s), 12.5));
                row.Margin = new(0, 5, 0, 5);
                root.Children.Add(row);
            }
        }
        if (days.Count == 0) root.Children.Add(QuotaView.Text(L.T("目前沒有已知的重置時間", "目前没有已知的重置时间", "No reset times are known yet"), t.Muted, 13));
        return root;
    }
}
