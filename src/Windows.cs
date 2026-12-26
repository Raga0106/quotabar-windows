using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuotaBarWin.Core;

namespace QuotaBarWin;

abstract class FloatingWindow : Window
{
    protected readonly App Host;
    protected FloatingWindow(App host, double width)
    {
        Host = host;
        Width = width;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        UseLayoutRounding = true;
    }
}

sealed class PanelWindow : FloatingWindow
{
    DateTime _hiddenAt;

    public PanelWindow(App host) : base(host, 340)
    {
        Title = L.T("QuotaBar 面板", "QuotaBar 面板", "QuotaBar panel");
        Topmost = true;
        Deactivated += (_, _) => HidePanel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) HidePanel(); };
        SizeChanged += (_, _) => Place();
    }

    public void Toggle()
    {
        // Clicking the tray icon first deactivates (hides) an open panel; that same click must not reopen it.
        if (IsVisible) HidePanel();
        else if ((DateTime.UtcNow - _hiddenAt).TotalMilliseconds > 300) ShowNearTray();
    }

    public void ShowNearTray() { Render(); Show(); Place(); Activate(); }
    public void Render()
    {
        var t = Theme.Current;
        // The contents are rebuilt, so put keyboard focus back on the same button.
        var focused = Keyboard.FocusedElement is Button b && IsAncestorOf(b) ? AutomationProperties.GetName(b) : null;
        var offset = (Content as Border)?.Child is ScrollViewer old ? old.VerticalOffset : 0;
        var scroll = new ScrollViewer { Content = QuotaView.Panel(Host, t, DateTimeOffset.Now), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        MaxHeight = SystemParameters.WorkArea.Height - 24;
        Content = QuotaView.Frame(scroll, t);
        scroll.ScrollToVerticalOffset(offset);
        if (focused is null) return;
        UpdateLayout();
        Find(this, focused)?.Focus();
    }

    static Button? Find(DependencyObject root, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is Button b && AutomationProperties.GetName(b) == name) return b;
            if (Find(c, name) is { } found) return found;
        }
        return null;
    }

    void HidePanel() { if (!IsVisible) return; _hiddenAt = DateTime.UtcNow; Hide(); }
    void Place()
    {
        var a = SystemParameters.WorkArea;
        Left = a.Right - ActualWidth - 12;
        Top = a.Bottom - ActualHeight - 12;
    }
}
