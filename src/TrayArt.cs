using System.Drawing;
using System.Drawing.Drawing2D;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>A figure as shown (used or left), and the alert level it is drawn in: 0 unknown, 1 fine, 2 warning, 3 critical.</summary>
readonly record struct Reading(double? Number, int Level);

/// <summary>The tray icon's styles, drawn at 32 pixels; Windows scales them to the taskbar.</summary>
static class TrayArt
{
    public static (string Id, string Name)[] Styles() => [
        ("number", L.T("數字", "数字", "Number")), ("ring", L.T("圓環", "圆环", "Ring")), ("pie", L.T("圓餅", "饼图", "Pie")), ("battery", L.T("電池", "电池", "Battery")),
        ("bars", L.T("短期＋長期", "短期＋长期", "Short and long")), ("rings", L.T("同心圓環", "同心圆环", "Nested rings")), ("stack", L.T("各服務長條", "各服务商长条", "Bar per service")),
        ("stairs", L.T("階梯", "阶梯", "Steps")), ("stepring", L.T("階梯圓環", "阶梯圆环", "Stepped ring")), ("stepbars", L.T("階梯長條", "阶梯长条", "Stepped bars")), ("stepbattery", L.T("階梯電池", "阶梯电池", "Stepped battery")),
        ("logo", L.T("只顯示標誌", "只显示标志", "Logo only"))];

    // Mid-tones that hold up on both the light and the dark taskbar.
    static Color Bright(int level) => ColorTranslator.FromHtml(level switch { 3 => "#E5484D", 2 => "#F0A93B", 1 => "#2FA97C", _ => "#8A9691" });
    static readonly Color Track = Color.FromArgb(110, 138, 150, 145);

    /// <param name="top">The tightest quota of the chosen service.</param>
    /// <param name="windows">That service's shortest and longest quota.</param>
    /// <param name="each">The tightest quota of the first three services.</param>
    public static Bitmap Draw(string style, Reading top, Reading[] windows, Reading[] each)
    {
        if (style == "ring") return Ring(top.Number, Bright(top.Level));
        var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var back = new SolidBrush(Track);
        using var fore = new SolidBrush(Bright(top.Level));
        var n = (float)Math.Clamp(top.Number ?? 0, 0, 100);
        int Lit(double? v, int of) => v is > 0 and var x ? Math.Clamp((int)Math.Round(x / 100 * of), 1, of) : 0;
        void Rows(Reading[] rows, float height, float gap)
        {
            var y = (32 - rows.Length * height - (rows.Length - 1) * gap) / 2;
            foreach (var r in rows)
            {
                using var b = new SolidBrush(Bright(r.Level));
                Pill(g, back, 1, y, 30, height);
                if (r.Number > 0) Pill(g, b, 1, y, Math.Max(height, 30 * (float)r.Number.Value / 100), height);
                y += height + gap;
            }
        }
        switch (style)
        {
            case "bars": Rows([windows[0], windows[^1]], 9, 4); break;
            case "stack": Rows(each, each.Length > 2 ? 7 : 9, each.Length > 2 ? 3.5f : 4); break;
            case "rings":
                for (var i = 0; i < each.Length; i++)
                {
                    var (inset, width) = each.Length == 1 ? (4f, 6f) : (2.5f + i * (each.Length == 2 ? 7 : 5), each.Length == 2 ? 4.5f : 3.4f);
                    Arc(g, each[i].Number, Bright(each[i].Level), inset, width);
                }
                break;
            case "pie":
                g.FillEllipse(back, 2, 2, 28, 28);
                if (n >= 99.5) g.FillEllipse(fore, 2, 2, 28, 28); else if (n > 0) g.FillPie(fore, 2, 2, 28, 28, -90, n * 3.6f);
                break;
            case "battery" or "stepbattery":
                using (var line = new Pen(Bright(top.Level), 2.4f)) using (var shell = Rounded(1.5f, 7, 25.5f, 18, 4)) g.DrawPath(line, shell);
                g.FillRectangle(fore, 28.5f, 12.5f, 3, 7);
                if (style == "battery") { if (n > 0) g.FillRectangle(fore, 4.5f, 10, Math.Max(1.5f, 19.5f * n / 100), 12); }
                else for (var i = 0; i < 4; i++) g.FillRectangle(i < Lit(top.Number, 4) ? fore : back, 4.5f + i * 5, 10, 4, 12);
                break;
            case "stairs":
                for (var i = 0; i < 5; i++) { var h = 8 + i * 5.5f; g.FillRectangle(i < Lit(top.Number, 5) ? fore : back, 1 + i * 6.2f, 31 - h, 5, h); }
                break;
            case "stepring":
                for (var i = 0; i < 8; i++) { using var pen = new Pen(i < Lit(top.Number, 8) ? Bright(top.Level) : Track, 6.5f); g.DrawArc(pen, 4, 4, 24, 24, -90 + i * 45 + 5, 35); }
                break;
            case "stepbars":
                for (var row = 0; row < 2; row++)
                {
                    var r = windows[row == 0 ? 0 : windows.Length - 1];
                    using var b = new SolidBrush(Bright(r.Level));
                    for (var i = 0; i < 5; i++) g.FillRectangle(i < Lit(r.Number, 5) ? b : back, 1 + i * 6.2f, 4 + row * 13.5f, 5, 10.5f);
                }
                break;
            case "logo":
                using (var green = new SolidBrush(ColorTranslator.FromHtml("#1B7F5B"))) using (var tile = Rounded(0, 0, 31, 31, 7)) g.FillPath(green, tile);
                foreach (var (y, w) in new[] { (7f, 19f), (14f, 13f), (21f, 16f) }) Pill(g, Brushes.White, 6, y, w, 4.5f);
                break;
            default: Number(g, top); break;
        }
        return bmp;
    }

    public static Bitmap Ring(double? number, Color color)
    {
        var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Arc(g, number, color, 4, 6);
        return bmp;
    }

    static void Arc(Graphics g, double? number, Color color, float inset, float width)
    {
        using var back = new Pen(Track, width);
        using var fore = new Pen(color, width);
        var size = 32 - inset * 2;
        g.DrawEllipse(back, inset, inset, size, size);
        if (number is > 0 and var n) g.DrawArc(fore, inset, inset, size, size, -90, (float)(Math.Min(100, n) * 3.6));
    }

    static void Number(Graphics g, Reading r)
    {
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var back = new SolidBrush(ColorTranslator.FromHtml(r.Level switch { 3 => "#C93A32", 2 => "#F0A93B", 1 => "#1B7F5B", _ => "#6B7772" }));
        using var shape = Rounded(0, 0, 31, 31, 6);
        g.FillPath(back, shape);
        var text = r.Number is { } u ? $"{u:0}" : "–";
        using var font = new Font("Segoe UI", text.Length > 2 ? 15 : 20, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fore = new SolidBrush(r.Level == 2 ? Color.FromArgb(35, 25, 5) : Color.White);
        using var center = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(text, font, fore, new RectangleF(-4, 0, 40, 32), center);
    }

    static void Pill(Graphics g, Brush b, float x, float y, float w, float h) { using var p = Rounded(x, y, w, h, h / 2 - 0.01f); g.FillPath(b, p); }

    static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        var d = r * 2;
        p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
