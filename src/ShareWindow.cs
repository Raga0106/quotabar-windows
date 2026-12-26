using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>A picture of the user's use, to save or paste. Nothing is uploaded.</summary>
sealed class ShareWindow : Window
{
    readonly App _host;
    string _metric = "cost", _range = "7", _format = "feed", _note = "";
    readonly TextBox _name;
    readonly ContentControl _preview = new(), _options = new();
    Theme _t = Theme.Current;

    public ShareWindow(App host)
    {
        _host = host;
        Title = L.T("QuotaBar 分享卡片", "QuotaBar 分享卡片", "QuotaBar share card");
        (Width, Height, MinWidth, MinHeight) = (820, 640, 680, 480);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Theme.Font;
        SourceInitialized += (_, _) => Theme.TitleBar(this);
        _name = new TextBox { Text = host.Settings.ShareName, MaxLength = 30, Padding = new(6, 4, 6, 4) };
        AutomationProperties.SetName(_name, L.T("署名", "署名", "Name"));
        _name.TextChanged += (_, _) => { _host.Settings.ShareName = _name.Text; Draw(); };
        Closed += (_, _) => _host.Save();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = new(270) });
        Grid.SetColumn(_options, 1);
        grid.Children.Add(new Viewbox { Child = _preview, Margin = new(24), Stretch = Stretch.Uniform });
        grid.Children.Add(_options);
        Content = grid;
        Render();
    }

    FrameworkElement Card() => ShareCard.View(_host.Spend!, _metric == "cost", _range, _format, _name.Text);
    void Draw() => _preview.Content = _host.Spend is { HasAny: true } ? Card() : QuotaView.Text(_host.Spend is null ? L.T("正在讀取本機紀錄…", "正在读取本机记录…", "Reading the logs on this PC…") : L.T("沒有找到 Claude Code 或 Codex 的紀錄", "没有找到 Claude Code 或 Codex 的记录", "No Claude Code or Codex logs were found"), _t.Muted, 14);

    SpendData? _drawn;

    /// <summary>Called on every tick: rebuilding for nothing would take the cursor out of the name box.</summary>
    public void Update() { if (_t != Theme.Current || _drawn != _host.Spend) Render(); }

    void Render()
    {
        (_t, _drawn) = (Theme.Current, _host.Spend);
        (Background, _name.Background, _name.Foreground, _name.CaretBrush, _name.BorderBrush) = (_t.Back, _t.Back, _t.Text, _t.Text, _t.Muted);
        Theme.TitleBar(this);
        Draw();
        (_name.Parent as Panel)?.Children.Remove(_name);
        var p = new StackPanel { Margin = new(0, 24, 24, 24) };
        void Pick(string title, string now, Action<string> set, params (string Id, string Name)[] choices)
        {
            var head = QuotaView.Text(title, _t.Muted, 12);
            head.Margin = new(0, 0, 0, 5);
            var row = new WrapPanel { Margin = new(-2, 0, 0, 16) };
            foreach (var c in choices) { var b = QuotaView.Link(c.Name, _t, () => { set(c.Id); _note = ""; Render(); }, c.Id == now ? _t.Track : null); b.Margin = new(2, 0, 2, 4); row.Children.Add(b); }
            p.Children.Add(head);
            p.Children.Add(row);
        }
        Pick(L.T("數字", "数字", "Figure"), _metric, v => _metric = v, ("cost", L.T("API 價值", "API 价值", "API value")), ("tokens", L.T("Token 數", "Token 数", "Tokens")));
        Pick(L.T("期間", "时间", "Period"), _range, v => _range = v, ShareCard.Ranges());
        Pick(L.T("比例", "比例", "Shape"), _format, v => _format = v, ("feed", "4:5"), ("square", "1:1"), ("story", "9:16"));
        var label = QuotaView.Text(L.T("署名（可留空）", "署名（可留空）", "Name (optional)"), _t.Muted, 12);
        label.Margin = new(0, 0, 0, 5);
        p.Children.Add(label);
        p.Children.Add(_name);
        if (_host.Spend is { HasAny: true })
        {
            var buttons = QuotaView.Buttons(QuotaView.Link(L.T("複製圖片", "复制图片", "Copy picture"), _t, Copy, _t.Track), QuotaView.Link(L.T("存成 PNG…", "存为 PNG…", "Save as PNG…"), _t, Save, _t.Track));
            buttons.Margin = new(-2, 20, 0, 10);
            p.Children.Add(buttons);
        }
        p.Children.Add(QuotaView.Text(_note != "" ? _note : L.T("圖片只在這台電腦上產生，不會上傳。", "图片只在这台电脑上生成，不会上传。", "The picture is made on this PC and never uploaded."), _t.Muted, 12));
        _options.Content = p;
    }

    void Copy()
    {
        try { Clipboard.SetImage(Charts.Picture(Card(), 2)); _note = L.T("已複製，可以直接貼上。", "已复制，可以直接粘贴。", "Copied. Paste it anywhere."); }
        catch (System.Runtime.InteropServices.ExternalException) { _note = L.T("剪貼簿正被其他程式使用，請再試一次。", "剪贴板正被其他程序使用，请再试一次。", "Another program is using the clipboard. Try again."); }
        Render();
    }

    void Save()
    {
        var d = new Microsoft.Win32.SaveFileDialog { FileName = $"QuotaBar-{DateTime.Today:yyyyMMdd}.png", Filter = "PNG|*.png", DefaultExt = ".png" };
        if (d.ShowDialog(this) != true) return;
        try { Charts.SavePng(Charts.Picture(Card(), 2), d.FileName); _note = L.T("已儲存。", "已保存。", "Saved."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _note = L.T("無法儲存到這個位置。", "无法保存到这个位置。", "It could not be saved there."); }
        Render();
    }
}

static class ShareCard
{
    public static (string Id, string Name)[] Ranges() => [("7", L.T("最近 7 天", "最近 7 天", "Last 7 days")), ("30", L.T("最近 30 天", "最近 30 天", "Last 30 days")), ("90", L.T("最近 3 個月", "最近 3 个月", "Last 3 months")), ("year", L.T("今年", "今年", "This year")), ("365", L.T("過去一年", "过去一年", "Past year"))];

    /// <summary>White, then black from $1,000 or 100M tokens, then blue from $10,000 or 1B.</summary>
    public static string Tier(bool cost, double value) => value >= (cost ? 10_000 : 1e9) ? "BLUE" : value >= (cost ? 1_000 : 1e8) ? "BLACK" : "WHITE";

    /// <summary>540 wide; saved at twice that, 1080 pixels.</summary>
    public static FrameworkElement View(SpendData data, bool cost, string range, string format, string name)
    {
        var today = DateTime.Today;
        var days = range == "90" ? (today - today.AddMonths(-3)).Days : range == "year" ? today.DayOfYear : int.Parse(range);
        var total = data.Total(days);
        var tier = Tier(cost, cost ? total.Cost : total.Tokens);
        var (back, fore) = tier switch { "BLUE" => (Charts.Color("#0E2BC9"), Charts.Color("#F7F5E8")), "BLACK" => (Charts.Color("#090B0D"), Charts.Color("#F7F5E8")), _ => (Charts.Color("#F4F1EA"), Charts.Color("#1A2630")) };
        string Day(DateTime d) => d.ToString(today.AddDays(1 - days).Year == today.Year ? "M/d" : "yyyy/M/d", System.Globalization.CultureInfo.InvariantCulture);
        TextBlock T(string s, double size, double opacity = 1, bool bold = false) { var x = QuotaView.Text(s, fore, size, bold); (x.Opacity, x.TextWrapping) = (opacity, TextWrapping.NoWrap); return x; }

        var badge = new Border { BorderBrush = fore, BorderThickness = new(1), CornerRadius = new(11), Padding = new(10, 3, 10, 3), Opacity = 0.7, Child = T(tier, 11, 1, true) };
        var span = T($"{Ranges().First(r => r.Id == range).Name} · {Day(today.AddDays(1 - days))}–{Day(today)}", 13, 0.65);
        span.Margin = new(0, 6, 0, 0);
        var daily = data.Daily(days);
        double sum = 0;
        var curve = Enumerable.Range(0, days).Select(i => daily.GetValueOrDefault(today.AddDays(i - days + 1))).Select(l => sum += cost ? l.Cost : l.Tokens).Prepend(0).ToList();
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = {
            T(cost ? L.T("AI 寫程式用量，依 API 價格折算", "AI 编码用量，按 API 价格折算", "AI coding, at API prices") : L.T("AI 寫程式工具處理的 token", "AI 编码工具处理的 token", "Tokens through AI coding tools"), 14, 0.7),
            new Viewbox { StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = T(cost ? SpendData.Money(total) : SpendData.Tokens(total.Tokens), format == "square" ? 58 : 68, 1, true) },
            new LineChart { Height = format switch { "story" => 230, "square" => 96, _ => 150 }, Values = curve, Stroke = fore, Thickness = 2.5, Margin = new(0, 14, 0, 16) } } };
        foreach (var l in data.By(days, e => e.Source).Take(4))
        {
            var row = QuotaView.Row(T(l.Name, 15), T(cost ? SpendData.Money(l) : SpendData.Tokens(l.Tokens), 15, 1, true));
            row.Margin = new(0, 4, 0, 4);
            middle.Children.Add(row);
        }
        var facts = new List<string> { L.T($"活躍 {daily.Count} 天", $"活跃 {daily.Count} 天", $"{daily.Count} active days") };
        if (data.By(days, e => e.Model).FirstOrDefault() is { Name: { } top }) facts.Add(top);
        if (cost) facts.Add(L.T("估算，不是帳單", "估算，不是账单", "an estimate, not a bill"));
        var foot = QuotaView.Row(T(string.Join(" · ", facts), 12, 0.7), T(name.Trim(), 12, 1, true));
        foot.Margin = new(0, 12, 0, 0);

        var g = new Grid { Margin = new(34) };
        foreach (var h in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.RowDefinitions.Add(new() { Height = h });
        var end = new StackPanel { Children = { new Border { Height = 1, Background = fore, Opacity = 0.2 }, foot } };
        Grid.SetRow(middle, 1);
        Grid.SetRow(end, 2);
        g.Children.Add(new StackPanel { Children = { QuotaView.Row(T("QuotaBar", 20, 1, true), badge), span } });
        g.Children.Add(middle);
        g.Children.Add(end);
        return new Border { Width = 540, Height = format switch { "square" => 540, "story" => 960, _ => 675 }, Background = back, Child = g };
    }
}
