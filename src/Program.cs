using QuotaBarWin.Core;
using Velopack;

namespace QuotaBarWin;

static class Program
{
    /// <summary>Set when this start came straight after an install or an update.</summary>
    public static bool FirstRun { get; private set; }
    public static bool Updated { get; private set; }

    [STAThread]
    static void Main()
    {
        // The installer starts the exe with its own arguments; Run handles those and exits before any window exists.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => CleanUp())
            .OnFirstRun(_ => FirstRun = true)
            .OnRestarted(_ => Updated = true)
            .SetAutoApplyOnStartup(!App.AlreadyRunning()) // a second start only opens the panel; it must not replace the running copy
            .Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    /// <summary>Pasted keys and Cookies are as good as a sign-in, so they don't outlive the app. Settings stay.</summary>
    static void CleanUp()
    {
        Autostart.Remove();
        foreach (var p in Providers.All) Secrets.Write(p.Id, null);
    }
}
