using System.Drawing;
using System.Runtime.InteropServices;
using QuotaBarWin.Core;
using Forms = System.Windows.Forms;

namespace QuotaBarWin;

sealed class TrayIcon : IDisposable
{
    readonly App _app;
    readonly Forms.NotifyIcon _icon;
    string? _shown;
    System.Windows.Threading.DispatcherTimer? _flash;

    public TrayIcon(App app)
    {
        _app = app;
        _icon = new Forms.NotifyIcon();
        BuildMenu();
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) app.TogglePanel(); };
        _icon.BalloonTipClicked += (_, _) => app.TogglePanel();
        Update();
        _icon.Visible = true;
    }

    public void BuildMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        if (_app.Updater is { State: UpdateState.Ready } u)
        {
            menu.Items.Add(QuotaView.RestartText(u), null, (_, _) => u.Restart());
            menu.Items.Add(new Forms.ToolStripSeparator());
        }
        menu.Items.Add(L.T("開啟面板", "打开面板", "Open panel"), null, (_, _) => _app.TogglePanel());
        menu.Items.Add(L.T("用量統計", "用量统计", "Usage"), null, (_, _) => _app.OpenUsage());
        menu.Items.Add(L.T("重置日曆", "重置日历", "Reset calendar"), null, (_, _) => _app.OpenResets());
        menu.Items.Add(L.T("分享卡片", "分享卡片", "Share card"), null, (_, _) => _app.OpenShare());
        menu.Items.Add(L.T("重新整理", "刷新", "Refresh"), null, (_, _) => _ = _app.Refresh());
        menu.Items.Add(new Forms.ToolStripSeparator());
        Forms.ToolStripMenuItem Toggle(string text, Func<bool> get, Action flip)
        {
            var i = new Forms.ToolStripMenuItem(text, null, (_, _) => { flip(); _app.ApplySettings(); });
            menu.Opening += (_, _) => i.Checked = get();
            menu.Items.Add(i);
            return i;
        }
        Toggle(L.T("桌面小卡", "桌面卡片", "Desktop cards"), () => _app.Settings.ShowCard, () => _app.Settings.ShowCard ^= true);
        Toggle(L.T("邊緣停靠條", "边缘停靠条", "Edge dock"), () => _app.Settings.ShowDock, () => _app.Settings.ShowDock ^= true);
        Toggle(L.T("瀏海島", "刘海岛", "Island"), () => _app.Settings.ShowIsland, () => _app.Settings.ShowIsland ^= true);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(L.T("設定…", "设置…", "Settings…"), null, (_, _) => _app.OpenSettings());
        menu.Items.Add(L.T("結束", "退出", "Quit"), null, (_, _) => _app.Shutdown());
        var old = _icon.ContextMenuStrip;
        _icon.ContextMenuStrip = menu;
        old?.Dispose();
        _shown = null;
    }

    public void Update()
    {
        var now = DateTimeOffset.Now;
        var remaining = _app.Settings.ShowRemaining;
        var parts = _app.Providers.Select(p => p.Name + " " + (p.Highest(now) is { } h ? $"{(remaining ? 100 - h : h):0}%" + (remaining ? L.T("（剩餘）", "（剩余）", " left") : "") : "–"));
        var chosen = _app.Providers.Where(p => p.Id == _app.Settings.TrayProvider).ToList();
        var from = (chosen.Count > 0 ? chosen : _app.Providers.ToList()).MaxBy(p => p.Highest(now) ?? -1);
        var top = from?.Highest(now);
        var tip = string.Join("\n", parts);
        _icon.Text = tip.Length > 127 ? tip[..127] : tip.Length == 0 ? "QuotaBar" : tip;

        var live = from?.Snapshot?.Windows.Where(w => !w.IsExpired(now)).OrderBy(w => w.Length ?? TimeSpan.Zero).ToList() ?? [];
        var level = Level(top);
        double? Shown(double? v) => remaining ? 100 - v : v;
        var style = _app.Settings.TrayStyle;
        Reading At(double? v) => new(Shown(v), Level(v));
        Reading[] windows = live.Count == 0 ? [new(null, 0)] : [At(live[0].UsedPercent), At(live[^1].UsedPercent)];
        var each = _app.Providers.Take(3).Select(p => At(p.Highest(now))).DefaultIfEmpty(new(null, 0)).ToArray();
        var key = $"{style}|{At(top)}|{string.Join(",", windows)}|{string.Join(",", each)}";
        if (key == _shown || _flash is not null) return;
        _shown = key;
        using var bmp = TrayArt.Draw(style, At(top), windows, each);
        Show(bmp);
    }

    void Show(Bitmap bmp)
    {
        var handle = bmp.GetHicon();
        var old = _icon.Icon;
        using (var borrowed = Icon.FromHandle(handle)) _icon.Icon = (Icon)borrowed.Clone();
        DestroyIcon(handle);
        old?.Dispose();
    }

    /// <summary>Fills a ring once in the service's colour, then goes back to the usual icon.</summary>
    public void Flash(string color)
    {
        if (_flash is not null) return;
        var frame = 0;
        _flash = new() { Interval = TimeSpan.FromMilliseconds(60) };
        _flash.Tick += (_, _) =>
        {
            if (++frame > 30 || !Motion.On) { _flash!.Stop(); _flash = null; _shown = null; Update(); return; }
            using var bmp = TrayArt.Ring(Math.Min(100, frame * 5), ColorTranslator.FromHtml(color));
            Show(bmp);
        };
        _flash.Start();
    }

    int Level(double? used) => used is not { } v ? 0 : v >= _app.Settings.Critical ? 3 : v >= _app.Settings.Warn ? 2 : 1;

    public void Say(string title, string body) => _icon.ShowBalloonTip(8000, title, body, Forms.ToolTipIcon.Info);

    public void Notify(string title, string body) => _icon.ShowBalloonTip(8000, title, body, Forms.ToolTipIcon.Warning);

    public void Notify(string provider, Alert a)
    {
        var w = a.Window;
        var reset = w.ResetsAt is { } r ? L.T($"{QuotaView.At(r, DateTimeOffset.Now)} 重置", $"{QuotaView.At(r, DateTimeOffset.Now)} 重置", $"Resets {QuotaView.At(r, DateTimeOffset.Now)}") : "";
        var (title, body, icon) = a.Kind switch
        {
            AlertKind.Reset => ($"{provider} {w.Label} " + L.T("額度已重置", "额度已重置", "quota has reset"), L.T("目前已用 ", "目前已用 ", "Used now: ") + $"{w.UsedPercent:0}%", Forms.ToolTipIcon.Info),
            AlertKind.Pace => ($"{provider} {w.Label} " + L.T("額度可能提前用完", "额度可能提前用完", "quota may run out early"),
                (Pace.RunsOutAt(w, DateTimeOffset.Now) is { } at ? L.T("照目前速度，用完時間約 ", "按当前速度，用完时间约 ", "At this pace it runs out around ") + QuotaView.At(at, DateTimeOffset.Now) + L.T("。", "。", ". ") : "") + reset, Forms.ToolTipIcon.Warning),
            AlertKind.Critical when w.UsedPercent >= 100 => ($"{provider} {w.Label} " + L.T("額度已用完", "额度已用完", "quota is used up"), reset, Forms.ToolTipIcon.Error),
            AlertKind.Critical => ($"{provider} {w.Label} " + L.T("額度快用完了", "额度快用完了", "quota is almost used up"), $"{w.UsedPercent:0}% · {reset}", Forms.ToolTipIcon.Error),
            _ => ($"{provider} {w.Label} " + L.T("額度已用 ", "额度已用 ", "quota used: ") + $"{w.UsedPercent:0}%", reset, Forms.ToolTipIcon.Warning),
        };
        _icon.ShowBalloonTip(8000, title, body == "" ? " " : body, icon);
    }

    public void Dispose() { _flash?.Stop(); _icon.Visible = false; _icon.Dispose(); }

    [DllImport("user32.dll")] static extern bool DestroyIcon(nint handle);
}
