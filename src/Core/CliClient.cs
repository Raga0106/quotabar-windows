using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace QuotaBarWin.Core;

/// <summary>Asks the official CLIs for usage. They sign in by themselves; no token is read here.</summary>
public static class CliClient
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public static async Task<ProviderSnapshot> Codex()
    {
        var exe = Find("codex") ?? throw new QuotaException(L.T("找不到 Codex CLI，請先安裝", "找不到 Codex CLI，请先安装", "Codex CLI not found. Install it first."), Fix.Install);
        var result = await Talk(exe, "app-server",
            """{"id":1,"method":"initialize","params":{"clientInfo":{"name":"quotabar-win","version":"0.1.0"}}}""",
            (msg, send) =>
            {
                if (msg.Num("id") == 1)
                {
                    if (msg.Get("error") is { } e) throw CodexError(e);
                    send("""{"method":"initialized"}""");
                    send("""{"id":2,"method":"account/rateLimits/read"}""");
                }
                if (msg.Num("id") != 2) return null;
                if (msg.Get("error") is { } err) throw CodexError(err);
                return msg.Get("result");
            });
        return CodexParser.Parse(result, DateTimeOffset.Now);
    }

    static QuotaException CodexError(JsonElement e)
    {
        var m = e.Str("message") ?? "?";
        return m.Contains("auth", StringComparison.OrdinalIgnoreCase)
            ? new(L.T("尚未登入 Codex。請按下方的「登入」", "尚未登录 Codex。请按下方的「登录」", "Codex is not signed in. Choose Sign in below."), Fix.Login)
            : new(L.T("Codex 讀取失敗：", "Codex 读取失败：", "Codex could not be read: ") + (m.Length > 120 ? m[..120] + "…" : m));
    }

    public static async Task<ProviderSnapshot> Claude()
    {
        var exe = Find("claude") ?? throw new QuotaException(L.T("找不到 Claude Code CLI，請先安裝", "找不到 Claude Code CLI，请先安装", "Claude Code CLI not found. Install it first."), Fix.Install);
        var response = await Talk(exe,
            "-p --input-format stream-json --output-format stream-json --verbose --no-session-persistence --strict-mcp-config --setting-sources=",
            """{"type":"control_request","request_id":"usage","request":{"subtype":"get_usage"}}""",
            (msg, _) =>
            {
                if (msg.Str("type") != "control_response" || msg.Get("response") is not { } r) return null;
                if (r.Str("subtype") != "success") throw new QuotaException(L.T("這版 Claude Code 不支援額度查詢，請更新到最新版", "这个版本的 Claude Code 不支持额度查询，请更新到最新版", "This Claude Code cannot report usage. Update it to the latest version."));
                return r.Get("response");
            });
        return ClaudeParser.Parse(response, DateTimeOffset.Now);
    }

    static async Task<JsonElement> Talk(string exe, string args, string first, Func<JsonElement, Action<string>, JsonElement?> onMessage)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuotaBarWin", "cli");
        Directory.CreateDirectory(dir); // an empty folder, so no project's configuration is loaded
        var script = !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo
        {
            FileName = script ? Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe" : exe,
            Arguments = script ? $"/d /s /c \"\"{exe}\" {args}\"" : args,
            WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
        };
        using var p = Process.Start(info) ?? throw new QuotaException(L.T("無法啟動 ", "无法启动 ", "Could not start ") + Path.GetFileName(exe));
        using var cts = new CancellationTokenSource(Timeout);
        try
        {
            p.ErrorDataReceived += (_, _) => { }; // drained so that a full pipe can't block the CLI
            p.BeginErrorReadLine();
            void Send(string line) { p.StandardInput.Write(line + "\n"); p.StandardInput.Flush(); }
            Send(first);
            while (await p.StandardOutput.ReadLineAsync(cts.Token) is { } line)
            {
                JsonElement msg;
                try { using var doc = JsonDocument.Parse(line); msg = doc.RootElement.Clone(); }
                catch (JsonException) { continue; }
                if (onMessage(msg, Send) is { } done) return done;
            }
            throw new QuotaException(Path.GetFileNameWithoutExtension(exe) + L.T(" 沒有回傳額度就結束了", " 没有返回额度就结束了", " ended without reporting usage"));
        }
        catch (OperationCanceledException) { throw new QuotaException(L.T("讀取逾時，稍後會再試", "读取超时，稍后会再试", "Timed out. It will be tried again.")); }
        catch (IOException) { throw new QuotaException(Path.GetFileNameWithoutExtension(exe) + L.T(" 意外結束", " 意外结束", " ended unexpectedly")); }
        finally
        {
            try { p.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
        }
    }

    /// <summary>Runs a tool once and returns its output; null when it can't start or takes too long.</summary>
    public static async Task<(int Code, string Output)?> Run(string exe, string args, int seconds)
    {
        var dir = Path.Combine(Path.GetTempPath(), "QuotaBarWin");
        Directory.CreateDirectory(dir);
        var script = !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = script ? "cmd.exe" : exe, Arguments = script ? $"/d /s /c \"\"{exe}\" {args}\"" : args, WorkingDirectory = dir,
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        });
        if (p is null) return null;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            p.StandardInput.Close();
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            var text = await p.StandardOutput.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);
            return (p.ExitCode, text);
        }
        catch (OperationCanceledException) { p.Kill(entireProcessTree: true); return null; }
    }

    /// <summary>Opens the official CLI's own sign-in in a console window and waits for it to close.</summary>
    public static async Task Login(string id)
    {
        if (Find(id switch { "copilot" => "gh", "volcengine" => "arkcli", "augment" => "auggie", "kiro" => "kiro-cli", _ => id }) is not { } exe) return;
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            Arguments = $"/d /s /c \"\"{exe}\" {(id is "claude" or "copilot" or "volcengine" ? "auth login" : "login")} & pause\"",
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseShellExecute = false,
        });
        if (p is not null) await p.WaitForExitAsync();
    }

    public static string? Find(string name)
    {
        string Folder(Environment.SpecialFolder f, string sub) => Path.Combine(Environment.GetFolderPath(f), sub);
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Folder(Environment.SpecialFolder.UserProfile, @".local\bin"))
            // The Claude installer follows HOME, which other software may point away from the user profile.
            .Append(Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "", @".local\bin"))
            .Append(Folder(Environment.SpecialFolder.ApplicationData, "npm"))
            .Append(Folder(Environment.SpecialFolder.LocalApplicationData, @"Microsoft\WinGet\Links"))
            .Append(Folder(Environment.SpecialFolder.LocalApplicationData, @"agy\bin"))
            .Append(Folder(Environment.SpecialFolder.ProgramFiles, "GitHub CLI"));
        return dirs.SelectMany(d => new[] { ".exe", ".cmd" }.Select(x => Path.Combine(d.Trim('"'), name + x))).FirstOrDefault(File.Exists);
    }
}
