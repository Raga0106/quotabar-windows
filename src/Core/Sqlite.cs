using System.Runtime.InteropServices;

namespace QuotaBarWin.Core;

/// <summary>Reads one value from a SQLite file with the engine that ships in Windows.</summary>
static class Sqlite
{
    public static string? Value(string path, string sql, string parameter)
    {
        if (!File.Exists(path) || sqlite3_open_v2(path, out var db, 1, null) != 0) return null; // 1 = read only
        try
        {
            sqlite3_busy_timeout(db, 1000);
            if (sqlite3_prepare_v2(db, sql, -1, out var st, 0) != 0) return null;
            try
            {
                sqlite3_bind_text(st, 1, parameter, -1, -1);
                return sqlite3_step(st) == 100 ? Marshal.PtrToStringUTF8(sqlite3_column_text(st, 0)) : null;
            }
            finally { sqlite3_finalize(st); }
        }
        finally { sqlite3_close(db); }
    }

    const string Dll = "winsqlite3.dll";
    [DllImport(Dll)] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, string? vfs);
    [DllImport(Dll)] static extern int sqlite3_busy_timeout(nint db, int ms);
    [DllImport(Dll)] static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int n, out nint st, nint tail);
    [DllImport(Dll)] static extern int sqlite3_bind_text(nint st, int i, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, int n, nint destructor);
    [DllImport(Dll)] static extern int sqlite3_step(nint st);
    [DllImport(Dll)] static extern nint sqlite3_column_text(nint st, int i);
    [DllImport(Dll)] static extern int sqlite3_finalize(nint st);
    [DllImport(Dll)] static extern int sqlite3_close(nint db);
}
