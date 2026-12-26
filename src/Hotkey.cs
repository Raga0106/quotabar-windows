using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace QuotaBarWin;

/// <summary>Ctrl+Alt+Q from anywhere.</summary>
sealed class Hotkey : IDisposable
{
    public const string Name = "Ctrl+Alt+Q";
    const int Id = 1, WmHotkey = 0x0312;
    const uint Alt = 1, Control = 2, NoRepeat = 0x4000;
    readonly HwndSource _source = new(new HwndSourceParameters("QuotaBar hotkey") { ParentWindow = -3 }); // message-only
    bool _on;

    public Hotkey(Action pressed) => _source.AddHook((nint _, int msg, nint _, nint _, ref bool handled) =>
    {
        if (msg == WmHotkey) { handled = true; pressed(); }
        return 0;
    });

    /// <summary>Returns false when another program already owns the shortcut.</summary>
    public bool Set(bool on)
    {
        if (on == _on) return true;
        if (!on) { UnregisterHotKey(_source.Handle, Id); _on = false; return true; }
        return _on = RegisterHotKey(_source.Handle, Id, Alt | Control | NoRepeat, 'Q');
    }

    public void Dispose() { Set(false); _source.Dispose(); }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd, int id);
}
