using System.Windows.Media;
using Microsoft.Win32;

namespace QuotaBarWin;

sealed record Theme(Brush Back, Brush Text, Brush Muted, Brush Track, Brush Line, Brush Good, Brush Warn, Brush Bad)
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI");
    static readonly Theme Light = Make("#FBFCFB", "#17201D", "#5C6863", "#E1E7E4", "#DCE2DF", "#1B8A62", "#B86E00", "#C93A32");
    public static readonly Theme Dark = Make("#1B211F", "#EDF1EF", "#9DA9A4", "#343D39", "#323A37", "#3CC795", "#F0A93B", "#FF6F66");

    public static bool? ForceDark { get; set; }

    public static bool IsDark => Current == Dark;

    public static Theme Current
    {
        get
        {
            if (ForceDark is { } d) return d ? Dark : Light;
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is 0 ? Dark : Light;
        }
    }

    public Brush Level(double used, Core.Settings s) => used >= s.Critical ? Bad : used >= s.Warn ? Warn : Good;

    public static void TitleBar(System.Windows.Window w)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        var dark = IsDark ? 1 : 0;
        if (handle != 0) DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    static Theme Make(params string[] c)
    {
        var b = c.Select(x => { var v = new SolidColorBrush((Color)ColorConverter.ConvertFromString(x)); v.Freeze(); return (Brush)v; }).ToArray();
        return new(b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7]);
    }
}
