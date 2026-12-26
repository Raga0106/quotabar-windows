using Microsoft.Win32;

namespace QuotaBarWin;

static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "QuotaBarWin";
    static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Name) is not null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
        }
    }

    /// <summary>For the uninstaller: leaves an entry that belongs to another copy alone.</summary>
    public static void Remove()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Key, true);
        if (k?.GetValue(Name) is string s && s.Equals(Command, StringComparison.OrdinalIgnoreCase)) k.DeleteValue(Name, false);
    }

    /// <summary>Keeps the entry pointing here after the exe has been moved.</summary>
    public static void Repair() { if (Enabled) Enabled = true; }
}
