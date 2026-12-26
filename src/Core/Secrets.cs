using System.Runtime.InteropServices;
using System.Text;

namespace QuotaBarWin.Core;

/// <summary>Pasted keys, kept in Windows Credential Manager and never written to a file.</summary>
public static class Secrets
{
    static string Target(string id) => "QuotaBarWin/" + id;

    // Windows allows 2,560 bytes an entry, and a Cookie header is often longer, so long values take several.
    const int Part = 1200, MaxParts = 16;
    static string Name(string id, int part) => part == 0 ? id : $"{id}#{part}";

    public static string? Read(string id)
    {
        var all = new StringBuilder();
        for (var i = 0; i < MaxParts && Entry(Target(Name(id, i))) is { } e; i++) all.Append(Encoding.Unicode.GetString(e.Blob));
        return all.Length == 0 ? null : all.ToString();
    }

    /// <summary>An entry another app wrote as UTF-8, with its user name.</summary>
    public static (string User, string Value)? ReadForeign(string target) =>
        Entry(target) is { User.Length: > 0, Blob.Length: > 0 } e ? (e.User, Encoding.UTF8.GetString(e.Blob).Trim()) : null;

    static (string User, byte[] Blob)? Entry(string target)
    {
        if (!CredRead(target, 1, 0, out var p)) return null;
        try
        {
            var c = Marshal.PtrToStructure<Credential>(p);
            var bytes = new byte[c.BlobSize];
            if (bytes.Length > 0) Marshal.Copy(c.Blob, bytes, 0, bytes.Length);
            return (c.UserName ?? "", bytes);
        }
        finally { CredFree(p); }
    }

    /// <summary>Saves the key, or removes it when empty. Returns false when Windows refuses.</summary>
    public static bool Write(string id, string? value)
    {
        value = value?.Trim() ?? "";
        if (value.Length > Part * MaxParts) return false;
        var parts = value.Chunk(Part).Select(c => new string(c)).ToList();
        for (var i = 0; i < parts.Count; i++) if (!Save(Name(id, i), parts[i])) return false;
        for (var i = parts.Count; i < MaxParts; i++)
            if (!CredDelete(Target(Name(id, i)), 1, 0)) return Marshal.GetLastWin32Error() == 1168; // not found: nothing further
        return true;
    }

    static bool Save(string id, string value)
    {
        var bytes = Encoding.Unicode.GetBytes(value);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new Credential { Type = 1, TargetName = Target(id), UserName = id, Blob = blob, BlobSize = bytes.Length, Persist = 2 };
            return CredWrite(ref c, 0);
        }
        finally { Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length); Marshal.FreeHGlobal(blob); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Credential
    {
        public int Flags, Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public int BlobSize;
        public nint Blob;
        public int Persist, AttributeCount;
        public nint Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredRead(string target, int type, int flags, out nint credential);
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredWrite(ref Credential credential, int flags);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CredDelete(string target, int type, int flags);
    [DllImport("advapi32.dll")] static extern void CredFree(nint p);
}
