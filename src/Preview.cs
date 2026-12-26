using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>Developer aid: "--render folder" draws the views with sample data.</summary>
static class Preview
{
    public static void Render(App app, string dir)
    {
        Directory.CreateDirectory(dir);
        var now = DateTimeOffset.Now;
        var (five, week) = (TimeSpan.FromHours(5), TimeSpan.FromDays(7));
        string D(int ago) => now.AddDays(-ago).ToString("yyyy-MM-dd");
        app.Settings.Usage["claude"] = new() { Days = { [D(4)] = 3, [D(3)] = 14, [D(2)] = 0, [D(1)] = 8, [D(0)] = 2 } };
        var rnd = new Random(4);
        var events = Enumerable.Range(0, 900).Select(i => new TokenEvent(DateTime.Today.AddDays(-Math.Pow(rnd.NextDouble(), 2) * 364).AddHours(1), "Codex", new[] { "gpt-x", "claude-y", "unpriced" }[rnd.Next(10) switch { < 6 => 0, < 9 => 1, _ => 2 }],
            new[] { "webapp", "a-project-with-a-rather-long-folder-name", "tools" }[rnd.Next(3)], rnd.Next(90000), rnd.Next(9000), 0, 0, rnd.Next(900000), "k" + i)).ToList();
        app.Spend = new(events, new(new() { ["gpt-x"] = new(1.25, 10, 0, 0.125), ["claude-y"] = new(5, 25, 6.25, 0.5) }));
        foreach (var lang in Enum.GetValues<Lang>())
        {
            L.Current = lang;
            Theme.ForceDark = lang != Lang.Hans;
            var t = Theme.Current;
            app.Providers.Clear();
            app.Providers.AddRange(new[] { "codex", "claude", "deepseek", "cursor" }.Select(id => new ProviderState(Providers.All.First(p => p.Id == id))));
            app.Providers[0].Snapshot = new("PLUS", [new("a", L.Window(five), 100, now.AddMinutes(48), five), new("b", L.Window(week), 16, now.AddDays(6.8), week)], now);
            app.Providers[1].Snapshot = new("PRO", [new("a", L.Window(five), 60, now.AddHours(3), five), new("b", L.Window(week), 28, now.AddDays(1.6), week)], now);
            app.Providers[1].Status = new(StatusLevel.Minor, "Elevated errors on Claude Code", "https://status.claude.com");
            app.Providers[0].Status = new(StatusLevel.Ok, ServiceStatus.Word(StatusLevel.Ok), "");
            app.Providers[0].Resets["b"] = now;
            app.Providers[2].Snapshot = new("", [], now, [new(L.T("餘額", "余额", "Balance"), "¥110.00")]);
            (app.Providers[3].Error, app.Providers[3].Fix) = (L.T("請先在這台電腦登入 Cursor", "请先在这台电脑登录 Cursor", "Sign in to Cursor on this PC first"), Fix.Install);
            FrameworkElement F(UIElement v, double w) { var f = QuotaView.Frame(v, t); (f.Width, f.Margin, f.VerticalAlignment) = (w, new(12), VerticalAlignment.Top); return f; }
            var cards = new StackPanel { Children = { F(QuotaView.Card(app, t, now, new() { Style = "list" }), 230), F(QuotaView.Card(app, t, now, new() { Style = "ring" }), 230), F(QuotaView.Card(app, t, now, new() { Style = "figure" }), 180) } };
            var more = new StackPanel { Children = { F(QuotaView.Card(app, t, now, new() { Style = "gauge" }), 210), F(QuotaView.Card(app, t, now, new() { Style = "trend" }), 260), F(QuotaView.Card(app, t, now, new() { Style = "daily" }), 260), F(QuotaView.Card(app, t, now, new() { Style = "ranking" }), 260) } };
            var calendar = new Border { Background = t.Back, Width = 560, VerticalAlignment = VerticalAlignment.Top, Child = (UIElement)ResetWindow.View(app.Providers, app.Settings, t, now) };
            var shares = new[] { ("feed", "7", true), ("square", "30", false), ("story", "365", true) }.Select(x => new Viewbox { Width = 300, Margin = new(8), VerticalAlignment = VerticalAlignment.Top, Child = ShareCard.View(app.Spend, x.Item3, x.Item2, x.Item1, "Sample") });
            var wide = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.SteelBlue, Children = { more, calendar } };
            foreach (var x in shares) wide.Children.Add(x);
            Save(wide, $"{lang}-more.png");
            var usage = new Border { Background = t.Back, Width = 720, Child = (UIElement)UsageWindow.View(app.Spend, 30, t, _ => { }) };
            Save(new StackPanel { Orientation = Orientation.Horizontal, Background = Theme.IsDark ? Brushes.Black : Brushes.LightGray, Children = { F(QuotaView.Panel(app, t, now), 340), cards, usage } }, $"{lang}.png");
        }
        L.Current = Lang.Hant;
        var pages = new WrapPanel { Width = 1560, Background = Brushes.SteelBlue };
        Border Black(UIElement x) => new() { Background = Brushes.Black, CornerRadius = new(0, 0, 18, 18), Padding = new(18, 14, 18, 14), Margin = new(14), Child = x, VerticalAlignment = VerticalAlignment.Top };
        foreach (var (page, chart) in new[] { ("quota", "bar"), ("quota", "ring"), ("quota", "stepped"), ("quota", "number"), ("usage", "bar"), ("overview", "bar") })
        {
            (app.Settings.IslandPage, app.Settings.IslandChart) = (page, chart);
            var v = Black(IslandView.Open(app, Theme.Dark, now));
            v.Width = 480;
            pages.Children.Add(v);
        }
        var banner = new ResetBanner(app.Providers[1], L.Window(five), 1, 96, 4);
        pages.Children.Add(Black(ResetMoment.Banner(banner, Theme.Dark)));
        pages.Children.Add(Black(ResetMoment.Callout(banner, Theme.Dark)));
        var dock = new DockWindow(app);
        dock.Open(true);
        var d1 = (FrameworkElement)dock.Content;
        dock.Content = null;
        (d1.Width, d1.Margin) = (64, new(14));
        pages.Children.Add(d1);
        Save(pages, "open.png");
        var icons = TrayArt.Styles();
        Charts.SavePng(Charts.Picture(ShareCard.View(app.Spend!, true, "7", "feed", "Sample"), 2), Path.Combine(dir, "share.png"));
        using var sheet = new System.Drawing.Bitmap(icons.Length * 80, 4 * 80);
        using (var g = System.Drawing.Graphics.FromImage(sheet))
            for (var y = 0; y < 4; y++)
            {
                g.FillRectangle(y % 2 == 0 ? System.Drawing.Brushes.WhiteSmoke : System.Drawing.Brushes.Black, 0, y * 80, sheet.Width, 80);
                for (var x = 0; x < icons.Length; x++)
                {
                    var r = new Reading[] { new(16, 1), new(84, 2), new(100, 3), new(null, 0) }[y];
                    using var b = TrayArt.Draw(icons[x].Id, r, [r, new(30, 1)], [r, new(86, 2), new(35, 1)]);
                    g.DrawImage(b, x * 80 + 6, y * 80 + 8, 64, 64);
                    g.DrawImage(b, x * 80 + 62, y * 80 + 60, 16, 16);
                }
            }
        sheet.Save(Path.Combine(dir, "tray.png"));

        void Save(FrameworkElement e, string name)
        {
            e.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            e.Arrange(new(e.DesiredSize));
            e.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)(e.ActualWidth * 1.25), (int)(e.ActualHeight * 1.25), 120, 120, PixelFormats.Pbgra32);
            bmp.Render(e);
            using var file = File.Create(Path.Combine(dir, name));
            new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } }.Save(file);
        }
    }
}
