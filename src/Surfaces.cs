using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using QuotaBarWin.Core;

namespace QuotaBarWin;

static class Native
{
    /// <summary>Keeps a surface out of Alt+Tab and stops it taking focus from the user's work.</summary>
    public static void MakeOverlay(Window w) => w.SourceInitialized += (_, _) =>
    {
        var h = new WindowInteropHelper(w).Handle;
        SetWindowLongPtr(h, -20, GetWindowLongPtr(h, -20) | 0x80 | 0x08000000); // WS_EX_TOOLWINDOW, WS_EX_NOACTIVATE
    };

    public static bool FullscreenAppRunning() => SHQueryUserNotificationState(out var s) == 0 && s is 2 or 3 or 4;

    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtr(nint h, int i, nint v);
}

sealed class CardWindow : FloatingWindow
{
    readonly CardSetting _card;

    public CardWindow(App host, CardSetting card) : base(host, CardViews.Width(card.Style))
    {
        _card = card;
        Width *= card.Scale;
        Title = L.T("QuotaBar 小卡", "QuotaBar 卡片", "QuotaBar card");
        ShowActivated = false;
        Cursor = Cursors.SizeAll;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { Host.TogglePanel(); return; }
            DragMove();
            (_card.Left, _card.Top) = (Left, Top);
            Host.Save();
        };
        Loaded += (_, _) => Place();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        ContextMenu = new ContextMenu();
        ContextMenuOpening += (_, _) => FillMenu();
        FillMenu();
        Render();
    }

    void OnDisplayChanged(object? s, EventArgs e) => Dispatcher.BeginInvoke(Place);

    public void Render()
    {
        var t = Theme.Current;
        var f = QuotaView.Frame(QuotaView.Card(Host, t, DateTimeOffset.Now, _card), t);
        f.LayoutTransform = new ScaleTransform(_card.Scale, _card.Scale);
        Content = f;
    }

    void Place()
    {
        var a = SystemParameters.WorkArea;
        var (vx, vy) = (SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop);
        var nth = Math.Max(0, Host.Settings.Cards.IndexOf(_card));
        Left = Math.Clamp(_card.Left ?? a.Right - ActualWidth - 20 - nth * 30, vx, Math.Max(vx, vx + SystemParameters.VirtualScreenWidth - ActualWidth));
        Top = Math.Clamp(_card.Top ?? a.Top + 20 + nth * 60, vy, Math.Max(vy, vy + SystemParameters.VirtualScreenHeight - ActualHeight));
    }

    void FillMenu()
    {
        ContextMenu!.Items.Clear();
        static MenuItem Item(string text, Action? run, bool check = false)
        {
            var i = new MenuItem { Header = text, IsChecked = check };
            if (run is not null) i.Click += (_, _) => run();
            return i;
        }
        void Change(Action a) { a(); Host.ReloadCards(); }
        MenuItem Group(string text, params MenuItem[] items) { var g = Item(text, null); foreach (var i in items) g.Items.Add(i); return g; }
        var m = ContextMenu.Items;
        m.Add(Group(L.T("樣式", "样式", "Style"), StyleNames().Select(x => Item(x.Name, () => Change(() => _card.Style = x.Id), _card.Style == x.Id)).ToArray()));
        m.Add(Group(L.T("大小", "大小", "Size"), new[] { (0.85, L.T("小", "小", "Small")), (1.0, L.T("中", "中", "Medium")), (1.25, L.T("大", "大", "Large")) }.Select(x => Item(x.Item2, () => Change(() => _card.Scale = x.Item1), _card.Scale == x.Item1)).ToArray()));
        m.Add(Group(L.T("服務", "服务商", "Service"), Host.Providers.Select(p => (p.Id, p.Name)).Prepend(("", L.T("全部", "全部", "All"))).Select(x => Item(x.Item2, () => Change(() => _card.Provider = x.Item1), _card.Provider == x.Item1)).ToArray()));
        m.Add(new Separator());
        m.Add(Item(L.T("新增一張小卡", "新增一张卡片", "Add another card"), () => Host.AddCard(new() { Style = "ring" })));
        m.Add(Item(L.T("保持在最上層", "保持在最上层", "Keep on top"), () => { Host.Settings.CardTopmost ^= true; Host.ApplySettings(); }, Host.Settings.CardTopmost));
        m.Add(Item(L.T("重新整理", "刷新", "Refresh"), () => _ = Host.Refresh()));
        m.Add(Item(L.T("設定…", "设置…", "Settings…"), () => Host.OpenSettings()));
        m.Add(Item(L.T("移除這張小卡", "移除这张卡片", "Remove this card"), () => Host.RemoveCard(_card)));
    }

    public static (string Id, string Name)[] StyleNames() => [("list", L.T("清單", "列表", "List")), ("ring", L.T("圓環", "圆环", "Rings")), ("figure", L.T("大數字", "大数字", "Big figure")), ("gauge", L.T("儀表", "仪表", "Gauge")), ("trend", L.T("花費趨勢", "花费趋势", "Spend trend")), ("daily", L.T("每日 token", "每日 token", "Tokens by day")), ("ranking", L.T("最快用完", "最快用完", "Closest to the limit"))];
}

/// <summary>Rings at the screen's edge. Only a thin handle shows until the pointer reaches it.</summary>
sealed class DockWindow : FloatingWindow
{
    const double Full = 64, Handle = 7;
    readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly System.Windows.Controls.Primitives.Popup _popup = new() { AllowsTransparency = true, StaysOpen = true };
    readonly Dictionary<string, (Grid Ring, FrameworkElement Item)> _items = [];
    bool _open, _moment;

    public DockWindow(App host) : base(host, Handle)
    {
        Title = L.T("QuotaBar 停靠條", "QuotaBar 停靠条", "QuotaBar dock");
        Topmost = true;
        ShowActivated = false;
        Native.MakeOverlay(this);
        MouseEnter += (_, _) => { _leave.Stop(); Open(true); };
        MouseLeave += (_, _) => _leave.Start();
        MouseLeftButtonUp += (_, _) => Host.TogglePanel();
        _leave.Tick += (_, _) => { _leave.Stop(); if (!IsMouseOver && !_moment) Open(false); };
        SizeChanged += (_, _) => Place();
        Closed += (_, _) => { _leave.Stop(); _popup.IsOpen = false; };
        Render();
    }

    internal void Open(bool on)
    {
        if (_open == on) return;
        _open = on;
        _popup.IsOpen = false;
        Width = on ? Full : Handle;
        Render();
    }

    /// <summary>Slides out, sweeps the service's ring full and shows what came back.</summary>
    public async Task Celebrate(ResetBanner b)
    {
        _moment = true;
        Open(true);
        UpdateLayout();
        if (_items.TryGetValue(b.Provider.Id, out var x))
        {
            x.Ring.Children.Add(ResetMoment.Sweep(b, x.Ring.Width));
            ShowPopup(QuotaView.Frame(ResetMoment.Callout(b, Theme.Dark), Theme.Dark), x.Item);
        }
        await Task.Delay(TimeSpan.FromSeconds(6));
        _moment = false;
        _popup.IsOpen = false;
        if (IsMouseOver) Render(); else Open(false);
    }

    void ShowPopup(UIElement child, UIElement beside)
    {
        var left = Host.Settings.DockLeft;
        (_popup.Child, _popup.PlacementTarget, _popup.Placement) = (child, beside, left ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left);
        _popup.HorizontalOffset = left ? 14 : -14;
        _popup.IsOpen = true;
    }

    void Place()
    {
        var a = SystemParameters.WorkArea;
        Left = Host.Settings.DockLeft ? a.Left : a.Right - ActualWidth;
        Top = a.Top + (a.Height - ActualHeight) / 2;
    }

    public void Render()
    {
        var (t, now, s) = (Theme.Dark, DateTimeOffset.Now, Host.Settings);
        var corner = s.DockLeft ? new CornerRadius(0, 12, 12, 0) : new CornerRadius(12, 0, 0, 12);
        if (!_open)
        {
            _items.Clear();
            var top = Host.Providers.Max(p => p.Highest(now));
            var bar = new Border { Height = 110, Background = top is { } v ? t.Level(v, s) : t.Muted, CornerRadius = corner, Opacity = 0.85 };
            if (top >= s.Critical && SystemParameters.ClientAreaAnimation) bar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, 0.35, TimeSpan.FromSeconds(1)) { AutoReverse = true, RepeatBehavior = new(3) });
            Content = bar;
            return;
        }
        if (_popup.IsOpen || _moment && _items.Count > 0) return; // don't rebuild under the pointer or an animation
        _items.Clear();
        var stack = new StackPanel { Margin = new(8, 10, 8, 10) };
        foreach (var p in Host.Providers)
        {
            var ring = QuotaView.RingFor(p, s, t, now, 44);
            ring.Margin = new(0, 4, 0, 0);
            var item = new StackPanel { Background = Brushes.Transparent, Children = { ring, new TextBlock { Text = p.Name, FontSize = 9.5, FontFamily = Theme.Font, Foreground = t.Muted, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 48, Margin = new(0, 2, 0, 2) } } };
            item.MouseEnter += (_, _) =>
            {
                var f = QuotaView.Frame(QuotaView.Provider(Host, p, t, DateTimeOffset.Now, compact: true), t);
                f.Width = 240;
                if (!_moment) ShowPopup(f, item);
            };
            item.MouseLeave += (_, _) => { if (!_moment) _popup.IsOpen = false; };
            _items[p.Id] = ((Grid)ring, item);
            stack.Children.Add(item);
        }
        Content = new Border { Background = t.Back, BorderBrush = t.Line, BorderThickness = new(1), CornerRadius = corner, Child = stack };
    }
}

/// <summary>A pill at the top centre of the screen that opens into the full readings.</summary>
sealed class IslandWindow : FloatingWindow
{
    readonly DispatcherTimer _enter = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(500) };
    UIElement? _banner;
    bool _open, _hold;

    public IslandWindow(App host) : base(host, 360)
    {
        Title = L.T("QuotaBar 瀏海島", "QuotaBar 刘海岛", "QuotaBar island");
        SizeToContent = SizeToContent.WidthAndHeight;
        Topmost = true;
        ShowActivated = false;
        Native.MakeOverlay(this);
        MouseEnter += (_, _) => { _leave.Stop(); if (!_open) _enter.Start(); };
        MouseLeave += (_, _) => { _enter.Stop(); _leave.Start(); };
        MouseLeftButtonUp += (_, _) => { if (!_open) { _banner = null; Open(true); } };
        _enter.Tick += (_, _) => { _enter.Stop(); if (_banner is null) Open(true); };
        _leave.Tick += (_, _) => { _leave.Stop(); if (!IsMouseOver && !_hold) Open(false); };
        SizeChanged += (_, _) => { Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - ActualWidth) / 2; Top = SystemParameters.WorkArea.Top; };
        Closed += (_, _) => { _enter.Stop(); _leave.Stop(); };
        Render();
    }

    internal void Open(bool on) { _open = on; Render(); }

    /// <summary>A banner for a few seconds, unless the island is already open under the pointer.</summary>
    public async Task Celebrate(ResetBanner b)
    {
        if (_open) return;
        var mine = ResetMoment.Banner(b, Theme.Dark);
        _banner = mine;
        Render();
        await Task.Delay(TimeSpan.FromSeconds(6));
        if (_banner != mine) return;
        _banner = null;
        Render();
    }

    /// <summary>Opens by itself for a few seconds when a quota first passes a threshold.</summary>
    public async Task Announce()
    {
        if (_open || _hold) return;
        _hold = true;
        Host.Settings.IslandPage = "quota";
        Open(true);
        await Task.Delay(TimeSpan.FromSeconds(6));
        _hold = false;
        if (!IsMouseOver) Open(false);
    }

    public void Render()
    {
        var (t, now, s) = (Theme.Dark, DateTimeOffset.Now, Host.Settings);
        UIElement inside;
        if (_banner is not null && !_open)
        {
            if (Content is Border { Child: { } shown } && shown == _banner) return; // keep its animation running
            inside = _banner;
        }
        else if (_open)
            inside = new ScrollViewer { Width = 460, MaxHeight = SystemParameters.WorkArea.Height - 80, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = IslandView.Open(Host, t, now) };
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var p in Host.Providers.OrderByDescending(p => p.Highest(now) ?? -1).Take(3))
            {
                var used = p.Highest(now);
                row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new(row.Children.Count == 0 ? 0 : 16, 0, 0, 0), Children = {
                    QuotaView.Text(p.Name + "  ", t.Text, 12), QuotaView.Text(used is { } u ? $"{(s.ShowRemaining ? 100 - u : u):0}%" : "–", used is { } v ? t.Level(v, s) : t.Muted, 12.5, true) } });
            }
            inside = row;
        }
        var big = _open || _banner is not null;
        Content = new Border { Background = Brushes.Black, CornerRadius = new(0, 0, big ? 18 : 13, big ? 18 : 13), Padding = big ? new(18, 14, 18, 14) : new(18, 5, 18, 6), Child = inside,
            BorderThickness = new(1, 0, 1, 1), BorderBrush = Host.Providers.Max(p => p.Highest(now)) is { } most && most >= s.Warn ? t.Level(most, s) : Brushes.Transparent };
    }
}
