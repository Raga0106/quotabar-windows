using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace QuotaBarWin;

sealed class Ring : FrameworkElement
{
    public static readonly DependencyProperty UsedProperty = DependencyProperty.Register(nameof(Used), typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Used { get => (double)GetValue(UsedProperty); set => SetValue(UsedProperty, value); }
    public double Thickness { get; init; }
    public Brush? Track { get; init; }
    public Brush? Fill { get; init; }

    protected override void OnRender(DrawingContext dc)
    {
        var r = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);
        var pen = new Pen(Fill, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (Used >= 99.5) { dc.DrawEllipse(null, pen, c, r, r); return; }
        if (Used <= 0) return;
        var a = Used / 100 * Math.PI * 2;
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(new(c.X, c.Y - r), false, false);
            g.ArcTo(new(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new(r, r), 0, Used > 50, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, pen, arc);
    }
}

/// <summary>A line over a faint fill, from zero to the highest value.</summary>
sealed class LineChart : FrameworkElement
{
    public IReadOnlyList<double> Values { get; init; } = [];
    public Brush Stroke { get; init; } = Brushes.White;
    public double Thickness { get; init; } = 2;

    protected override void OnRender(DrawingContext dc)
    {
        var (w, h, top) = (ActualWidth, ActualHeight - Thickness, Values.Count > 0 ? Values.Max() : 0);
        if (Values.Count < 2 || w <= 0 || h <= 0) return;
        Point At(int i) => new(i * w / (Values.Count - 1), Thickness / 2 + (top > 0 ? h * (1 - Values[i] / top) : h));
        Geometry Path(bool closed)
        {
            var path = new StreamGeometry();
            using var g = path.Open();
            g.BeginFigure(At(0), closed, closed);
            for (var i = 1; i < Values.Count; i++) g.LineTo(At(i), true, true);
            if (closed) { g.LineTo(new(w, h + Thickness), false, false); g.LineTo(new(0, h + Thickness), false, false); }
            return path;
        }
        dc.PushOpacity(0.12);
        dc.DrawGeometry(Stroke, null, Path(true));
        dc.Pop();
        dc.DrawGeometry(null, new Pen(Stroke, Thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Path(false));
    }
}

/// <summary>A number that counts up to its value.</summary>
sealed class CountUp : TextBlock
{
    static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(CountUp), new(0.0, (d, e) => ((CountUp)d).Text = $"{(double)e.NewValue:0}"));

    public CountUp(double from, double to, Brush color, double size)
    {
        (Foreground, FontSize, FontFamily, FontWeight) = (color, size, Theme.Font, FontWeights.SemiBold);
        Text = $"{to:0}";
        SetValue(ValueProperty, to);
        Motion.Play(this, ValueProperty, from, to, 1.0, 0.35);
    }
}

static class Motion
{
    /// <summary>Off when Windows is set to show no animations.</summary>
    public static bool On => SystemParameters.ClientAreaAnimation;

    public static void Play(UIElement e, DependencyProperty p, double from, double to, double seconds, double delay = 0)
    {
        if (!On) return;
        e.BeginAnimation(p, new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { BeginTime = TimeSpan.FromSeconds(delay), EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.HoldEnd });
    }
}

static class Charts
{
    public static Brush Color(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }

    public static Grid Bar(double percent, Brush fill, Brush track, double height)
    {
        percent = Math.Clamp(percent, 0, 100);
        var g = new Grid { Height = height };
        g.ColumnDefinitions.Add(new() { Width = new(percent, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new() { Width = new(100 - percent, GridUnitType.Star) });
        var back = new Border { Background = track, CornerRadius = new(height / 2) };
        Grid.SetColumnSpan(back, 2);
        g.Children.Add(back);
        g.Children.Add(new Border { Background = fill, CornerRadius = new(height / 2), MinWidth = percent > 0 ? height : 0 });
        return g;
    }

    /// <summary>Segments that light up in turn. Any use at all lights the first.</summary>
    public static UniformGrid Steps(double percent, Brush fill, Brush track, double height, int count = 20)
    {
        var lit = percent <= 0 ? 0 : Math.Clamp((int)Math.Round(percent / 100 * count), 1, count);
        var g = new UniformGrid { Rows = 1, Height = height };
        for (var i = 0; i < count; i++) g.Children.Add(new Border { Background = i < lit ? fill : track, CornerRadius = new(1.5), Margin = new(0, 0, i == count - 1 ? 0 : 2, 0) });
        return g;
    }

    public static RenderTargetBitmap Picture(FrameworkElement e, double scale)
    {
        e.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        e.Arrange(new(e.DesiredSize));
        e.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)Math.Round(e.ActualWidth * scale), (int)Math.Round(e.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(e);
        return bmp;
    }

    public static void SavePng(BitmapSource picture, string path)
    {
        using var file = File.Create(path);
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } }.Save(file);
    }
}
