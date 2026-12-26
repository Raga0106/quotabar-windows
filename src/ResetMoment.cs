using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>One service's quota starting again. Before and Now are the used percentages.</summary>
public sealed record ResetBanner(ProviderState Provider, string Label, int Others, double Before, double Now);

/// <summary>What the dock and the island show for a few seconds when a quota resets, in the service's own colour.</summary>
static class ResetMoment
{
    static TextBlock Chip(Theme t, Brush color) => QuotaView.Text("↻ " + L.T("剛剛重置", "刚刚重置", "Just reset"), color, 11, true);
    static string Label(ResetBanner b) => b.Label + (b.Others > 0 ? L.T($"，另有 {b.Others} 個", $"，另有 {b.Others} 个", $" and {b.Others} more") : "");

    public static UIElement Callout(ResetBanner b, Theme t)
    {
        var color = Charts.Color(b.Provider.Def.Color);
        var bar = new Border { Background = color, CornerRadius = new(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 208 * (100 - b.Now) / 100 };
        Motion.Play(bar, FrameworkElement.WidthProperty, 208 * (100 - b.Before) / 100, bar.Width, 1, 0.35);
        var figure = new StackPanel { Orientation = Orientation.Horizontal, Children = { new CountUp(100 - b.Before, 100 - b.Now, t.Text, 32), QuotaView.Text(L.T("% 可用 · ", "% 可用 · ", "% left · ") + Label(b), t.Muted, 12) } };
        return new StackPanel { Width = 208, Children = {
            QuotaView.Row(QuotaView.Text(b.Provider.Name, t.Text, 13, true), Chip(t, color)), figure,
            new Grid { Height = 5, Margin = new(0, 2, 0, 6), Children = { new Border { Background = t.Track, CornerRadius = new(2.5) }, bar } },
            QuotaView.Text(L.T($"之前只剩 {100 - b.Before:0}%", $"之前只剩 {100 - b.Before:0}%", $"{100 - b.Before:0}% was left before"), t.Muted, 11) } };
    }

    public static UIElement Banner(ResetBanner b, Theme t)
    {
        var color = Charts.Color(b.Provider.Def.Color);
        var ring = new Ring { Width = 46, Height = 46, Thickness = 5, Track = t.Track, Fill = color, Used = 100 - b.Now };
        Motion.Play(ring, Ring.UsedProperty, 100 - b.Before, 100 - b.Now, 1, 0.35);
        var number = new CountUp(100 - b.Before, 100 - b.Now, t.Text, 14) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var words = new StackPanel { Margin = new(14, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Children = { QuotaView.Text(L.T("額度已重置", "额度已重置", "Quota has reset"), t.Text, 14, true), QuotaView.Text($"{b.Provider.Name} · {Label(b)}", t.Muted, 12) } };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { new Grid { Children = { ring, number } }, words } };
    }

    /// <summary>A sweep round the dock's ring that fills it once and fades.</summary>
    public static Ring Sweep(ResetBanner b, double size)
    {
        var r = new Ring { Width = size, Height = size, Thickness = size / 11, Track = Brushes.Transparent, Fill = Charts.Color(b.Provider.Def.Color), IsHitTestVisible = false, Opacity = 0 };
        if (!Motion.On) return r;
        Motion.Play(r, Ring.UsedProperty, 0, 100, 0.95, 0.1);
        r.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.6)) { BeginTime = TimeSpan.FromSeconds(1.7), FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd });
        r.Opacity = 1;
        return r;
    }
}
