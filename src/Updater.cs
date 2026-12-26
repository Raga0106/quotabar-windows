using System.Reflection;
using System.Text.RegularExpressions;
using QuotaBarWin.Core;
using Velopack;
using Velopack.Sources;

namespace QuotaBarWin;

enum UpdateState { Idle, Checking, Downloading, Current, Ready, Failed }

/// <summary>Looks for a newer version, downloads it in the background and installs it when the user restarts the app.</summary>
sealed class Updater
{
    /// <summary>Set when the app is built: a GitHub "owner/name", or a folder or address when testing. Empty when there is nowhere to look.</summary>
    static readonly string Source = typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateSource")?.Value ?? "";
    static bool OnGitHub => Regex.IsMatch(Source, @"^[\w.-]+/[\w.-]+$");
    /// <summary>Where a person can download a version by hand.</summary>
    public static string? Page => OnGitHub ? $"https://github.com/{Source}/releases/latest" : null;

    readonly App _host;
    readonly UpdateManager? _manager;
    VelopackAsset? _asset;
    DateTimeOffset _next;

    public UpdateState State { get; private set; }
    public string Version => _asset?.Version.ToString() ?? "";
    public bool CanUpdate => _manager is not null;

    public Updater(App host)
    {
        _host = host;
        if (Source == "") return;
        IUpdateSource from = OnGitHub ? new GithubSource("https://github.com/" + Source, null, false) : Path.IsPathRooted(Source) ? new SimpleFileSource(new(Source)) : new SimpleWebSource(Source);
        var m = new UpdateManager(from);
        if (!m.IsInstalled) return; // a loose exe has nothing that could replace it
        _manager = m;
        if ((_asset = m.UpdatePendingRestart) is not null) State = UpdateState.Ready;
    }

    /// <summary>Once a day by itself, an hour after a failure, or whenever the user asks.</summary>
    public async Task Check(bool asked)
    {
        if (_manager is null || State is UpdateState.Checking or UpdateState.Downloading || !asked && DateTimeOffset.Now < _next) return;
        var had = _asset?.Version;
        try
        {
            Set(UpdateState.Checking);
            if (await Task.Run(_manager.CheckForUpdatesAsync) is { } found)
            {
                if (found.TargetFullRelease.Version != had)
                {
                    Set(UpdateState.Downloading);
                    await Task.Run(() => _manager.DownloadUpdatesAsync(found));
                    _asset = found.TargetFullRelease;
                    _host.TellUpdateReady(Version);
                }
            }
            _next = DateTimeOffset.Now.AddDays(1);
            Set(_asset is null ? UpdateState.Current : UpdateState.Ready);
        }
        catch (Exception) // offline, a rate limit, a damaged download: the installed version keeps working
        {
            _next = DateTimeOffset.Now.AddHours(1);
            Set(_asset is null ? UpdateState.Failed : UpdateState.Ready);
        }
    }

    public void Restart()
    {
        if (_manager is null || _asset is null) return;
        _host.Save();
        try { _manager.WaitExitThenApplyUpdates(_asset, silent: true, restart: true); }
        catch (Exception) { Set(UpdateState.Failed); return; }
        _host.Shutdown();
    }

    void Set(UpdateState s) { State = s; _host.UpdateChanged(); }
}
