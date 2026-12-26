using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using QuotaBarWin.Core;

namespace QuotaBarWin;

public partial class App : Application
{
    const string InstanceName = "QuotaBarWin.SingleInstance";
    static readonly TimeSpan Every = TimeSpan.FromMinutes(5);
    static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuotaBarWin", "settings.json");

    static string Cache(string file) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuotaBarWin", file);

    public List<ProviderState> Providers { get; } = [];
    public SpendData? Spend { get; set; }
    public Settings Settings { get; private set; } = new() { Cards = [new()] };
    public bool Refreshing { get; private set; }
    public DateTimeOffset? LastRefresh { get; private set; }

    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(15) };
    Mutex? _mutex;
    EventWaitHandle? _openSignal;
    AlertEngine _alerts = new();
    TrayIcon? _tray;
    PanelWindow? _panel;
    readonly List<CardWindow> _cards = [];
    DockWindow? _dock;
    IslandWindow? _island;
    UsageWindow? _usageWindow;
    ResetWindow? _resetWindow;
    ShareWindow? _shareWindow;
    DateTimeOffset _statusRead;
    readonly Queue<ResetBanner> _banners = new();
    bool _playing;
    SettingsWindow? _settingsWindow;
    internal Updater? Updater { get; private set; }
    Hotkey? _hotkey;
    public bool HotkeyTaken { get; private set; }

    public static bool AlreadyRunning() { if (!Mutex.TryOpenExisting(InstanceName, out var m)) return false; m.Dispose(); return true; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--render", var dir]) { Preview.Render(this, dir); Shutdown(); return; }

        _openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Open");
        _mutex = new Mutex(true, InstanceName, out var first);
        if (!first) { _openSignal.Set(); Shutdown(); return; } // the running copy shows its panel instead

        Settings = Settings.Load(SettingsPath);
        L.Current = L.Resolve(Settings.Language);
        Currency.Current = Settings.Currency;
        Settings.Enabled ??= Core.Providers.All.Where(p => p.Verified && p.Detected()).Select(p => p.Id).DefaultIfEmpty("codex").ToList();
        SyncProviders();
        _alerts = new AlertEngine(Settings.Alerts);
        Updater = new Updater(this);
        Autostart.Repair();
        _tray = new TrayIcon(this);
        _panel = new PanelWindow(this);
        ThreadPool.RegisterWaitForSingleObject(_openSignal, (_, _) => Dispatcher.BeginInvoke(_panel.ShowNearTray), null, -1, false);
        _hotkey = new Hotkey(TogglePanel);
        ApplySettings();

        var fullscreen = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        fullscreen.Tick += (_, _) => { foreach (var w in Overlays) w.Visibility = Native.FullscreenAppRunning() ? Visibility.Hidden : Visibility.Visible; };
        fullscreen.Start();
        _tick.Tick += (_, _) => { if (Due(DateTimeOffset.Now)) _ = Refresh(); else Render(); if (Settings.AutoUpdate) _ = Updater.Check(false); };
        _tick.Start();
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        _ = Refresh();
        if (Program.FirstRun) _panel.ShowNearTray(); // otherwise nothing but a tray icon shows that the install worked
        if (Program.Updated) _tray.Say(L.T("QuotaBar 已更新", "QuotaBar 已更新", "QuotaBar was updated"), L.T($"目前是 {Version} 版", $"当前是 {Version} 版", $"This is version {Version}"));
    }

    public static string Version => typeof(App).Assembly.GetName().Version!.ToString(3);

    internal void UpdateChanged()
    {
        _tray?.BuildMenu();
        _settingsWindow?.UpdateChanged();
        Render();
    }

    internal void TellUpdateReady(string version) => _tray?.Say(L.T($"QuotaBar {version} 已下載", $"QuotaBar {version} 已下载", $"QuotaBar {version} is downloaded"),
        L.T("重新啟動 QuotaBar 就會更新，可以從面板操作。", "重新启动 QuotaBar 就会更新，可以从面板操作。", "It installs when QuotaBar restarts. You can do that from the panel."));

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        _hotkey?.Dispose();
        _tray?.Dispose();
        base.OnExit(e);
    }

    void OnPreferenceChanged(object? s, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(Render);
    void OnPowerChanged(object? s, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(() => LastRefresh = null);
    }

    bool Due(DateTimeOffset now)
    {
        if (LastRefresh is not { } last || now - last >= Every || now < last) return true;
        // Read again soon after a window resets, but not more than once a minute.
        return now - last >= TimeSpan.FromMinutes(1) &&
               Providers.Any(p => p.Snapshot?.Windows.Any(w => w.IsExpired(now) && w.ResetsAt > last) == true);
    }

    public async Task Refresh()
    {
        if (Refreshing) return;
        Refreshing = true;
        Render();
        await Task.WhenAll(Providers.ToList().Select(p => Read(p, p.Def.Fetch)).Append(NeedsSpend ? ReadSpend() : Task.CompletedTask).Append(ReadStatus()).Append(NeedsRates ? Currency.Load(Cache("rates.json")) : Task.CompletedTask));
        CheckMoney();
        LastRefresh = DateTimeOffset.Now;
        Refreshing = false;
        Save();
        Render();
    }

    bool NeedsSpend => Settings.ShowSpend || Settings.ShowIsland || _usageWindow is not null || _shareWindow is not null || Settings.DailyBudget > 0 || Settings.MonthlyBudget > 0 || Settings.ShowCard && Settings.Cards.Any(c => c.Style is "trend" or "daily");
    bool NeedsRates => Settings.Currency != "USD" || Settings.BalanceFloor > 0 || Settings.BudgetCurrency != "USD" && (Settings.DailyBudget > 0 || Settings.MonthlyBudget > 0);

    async Task ReadStatus()
    {
        if (!Settings.ShowStatus || DateTimeOffset.Now - _statusRead < TimeSpan.FromMinutes(10)) return;
        _statusRead = DateTimeOffset.Now;
        await Task.WhenAll(Providers.ToList().Select(async p => p.Status = await Task.Run(() => ServiceStatus.Fetch(p.Id))));
    }

    void CheckMoney()
    {
        var s = Settings;
        if (Spend is { } spend && (s.DailyBudget > 0 || s.MonthlyBudget > 0))
        {
            double? In(int days) => Currency.Convert(spend.Total(days).Cost, "USD", s.BudgetCurrency);
            foreach (var a in Budget.Check(s.DailyBudget, s.MonthlyBudget, In(1), In(DateTime.Today.Day), s.BudgetSaid, DateTime.Now))
                _tray?.Notify((a.Month, a.Level) switch { (false, 80) => L.T("今日花費已達預算的 80%", "今日花费已达预算的 80%", "80% of today's budget is spent"), (false, _) => L.T("今日花費超過預算", "今日花费超过预算", "Today's budget is passed"), (_, 80) => L.T("本月花費已達預算的 80%", "本月花费已达预算的 80%", "80% of this month's budget is spent"), _ => L.T("本月花費超過預算", "本月花费超过预算", "This month's budget is passed") },
                    $"{Currency.Format(a.Spent, s.BudgetCurrency)} / {Currency.Format(a.Limit, s.BudgetCurrency)} · " + L.T("依公開價目估算", "按公开价目估算", "estimated at list prices"));
        }
        foreach (var p in Providers)
            if (p is { Error: null, Snapshot: { } snap } && Budget.FellBelow(p.Id, Budget.Balance(snap, s.FloorCurrency), s.BalanceFloor, s.LowBalance))
                _tray?.Notify($"{p.Name} " + L.T("餘額過低", "余额过低", "balance is low"), string.Join(" · ", snap.Facts!.Where(f => f.Amount is not null).Select(f => f.Value)) + L.T("，低於你設定的 ", "，低于你设置的 ", ", below the ") + Currency.Format(s.BalanceFloor!.Value, s.FloorCurrency) + L.T("", "", " you set"));
    }

    public async Task SetCurrency(string code)
    {
        Settings.Currency = Currency.Current = code;
        Save();
        if (NeedsRates) await Currency.Load(Cache("rates.json"));
        Render();
    }

    /// <summary>Plays the reset animation on whichever of the tray, dock and island are shown, one service at a time.</summary>
    public async Task Celebrate(ResetBanner b)
    {
        if (!Settings.ResetMotion) return;
        _banners.Enqueue(b);
        if (_playing) return;
        _playing = true;
        while (_banners.TryDequeue(out var next))
        {
            _tray?.Flash(next.Provider.Def.Color);
            await Task.WhenAll(_dock?.Celebrate(next) ?? Task.CompletedTask, _island?.Celebrate(next) ?? Task.CompletedTask);
        }
        _playing = false;
    }

    public void PreviewReset()
    {
        var p = Providers.FirstOrDefault(x => x.Snapshot is { Windows.Count: > 0 });
        if (p is not null) _ = Celebrate(new(p, p.Snapshot!.Windows[0].Label, 0, 96, 0));
    }

    async Task Read(ProviderState p, Func<Task<ProviderSnapshot>> read)
    {
        try
        {
            p.Snapshot = await Task.Run(read);
            (p.Error, p.Fix) = (null, Fix.None);
        }
        catch (QuotaException e) { (p.Error, p.Fix) = (e.Message, e.Fix); return; }
        catch (Exception e) { (p.Error, p.Fix) = (L.T("讀取失敗：", "读取失败：", "Could not be read: ") + e.Message, Fix.None); return; }
        if (UsageLog.Weekly(p.Snapshot) is { } week)
        {
            if (!Settings.Usage.TryGetValue(p.Id, out var log)) Settings.Usage[p.Id] = log = new();
            log.Record(week, DateTimeOffset.Now);
        }
        var alerts = _alerts.Evaluate(p.Id, p.Snapshot, Settings.Warn, Settings.Critical, DateTimeOffset.Now);
        foreach (var a in alerts)
            if (a.Kind switch { AlertKind.Reset => Settings.NotifyReset, AlertKind.Pace => Settings.NotifyPace, _ => true }) _tray?.Notify(p.Name, a);
        if (alerts.Any(a => a.Kind is AlertKind.Warning or AlertKind.Critical)) _ = _island?.Announce();
        var resets = alerts.Where(a => a.Kind == AlertKind.Reset).ToList();
        foreach (var a in resets) p.Resets[a.Window.Key] = DateTimeOffset.Now;
        if (resets.MaxBy(a => a.Before) is { } most) _ = Celebrate(new(p, most.Window.Label, resets.Count - 1, most.Before, most.Window.UsedPercent));
    }

    public async Task FixProvider(ProviderState p)
    {
        try
        {
            if (p.Fix == Fix.Install) { OpenSite(p.Def); return; }
            if (p.Fix == Fix.Key) { OpenSettings("providers"); return; }
            await CliClient.Login(p.Id);
        }
        catch (System.ComponentModel.Win32Exception) { return; }
        await Refresh();
    }

    public void Render()
    {
        _tray?.Update();
        if (_panel is { IsVisible: true }) _panel.Render();
        foreach (var c in _cards) c.Render();
        _dock?.Render();
        _island?.Render();
        _usageWindow?.Render();
        _resetWindow?.Render();
        _shareWindow?.Update();
        _settingsWindow?.ApplyTheme();
    }

    public void Save() { Settings.Alerts = _alerts.Memory; Settings.Save(SettingsPath); }

    public void ApplySettings()
    {
        if (Settings.ShowCard && _cards.Count == 0)
            foreach (var c in Settings.Cards) { var w = new CardWindow(this, c); _cards.Add(w); w.Show(); }
        else if (!Settings.ShowCard) RebuildCards();
        if (Settings.ShowDock) { if (_dock is null) { _dock = new DockWindow(this); _dock.Show(); } } else { _dock?.Close(); _dock = null; }
        if (Settings.ShowIsland) { if (_island is null) { _island = new IslandWindow(this); _island.Show(); } } else { _island?.Close(); _island = null; }
        HotkeyTaken = _hotkey?.Set(Settings.Hotkey) == false;
        foreach (var c in _cards) c.Topmost = Settings.CardTopmost;
        Save();
        Render();
    }

    IEnumerable<Window> Overlays => _cards.Where(_ => Settings.CardTopmost).Cast<Window>().Concat(new Window?[] { _dock, _island }.OfType<Window>());

    async Task ReadSpend()
    {
        var events = await Task.Run(() => Core.Spend.Scan(DateTime.Today.AddDays(-364)));
        Spend = new(events, await Pricing.Load(Cache("prices.json")));
    }

    public static void OpenSite(ProviderDef p) => OpenUrl(p.Site);
    public static void OpenUrl(string url) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    void SyncProviders()
    {
        var wanted = Settings.Enabled!.Select(id => Core.Providers.All.FirstOrDefault(p => p.Id == id)).OfType<ProviderDef>().ToList();
        var next = wanted.Select(d => Providers.FirstOrDefault(p => p.Id == d.Id) ?? new ProviderState(d)).ToList();
        Providers.Clear();
        Providers.AddRange(next);
    }

    public void AddCard(CardSetting c) { Settings.Cards.Add(c); Settings.ShowCard = true; RebuildCards(); ApplySettings(); }
    public void RemoveCard(CardSetting c)
    {
        if (Settings.Cards.Count > 1) Settings.Cards.Remove(c); else Settings.ShowCard = false;
        RebuildCards();
        ApplySettings();
    }
    public void ReloadCards() { RebuildCards(); ApplySettings(); }
    void RebuildCards() { foreach (var c in _cards) c.Close(); _cards.Clear(); }

    /// <summary>After the language or the list of services changed: names in the readings are in the old language.</summary>
    public void ReloadAll()
    {
        L.Current = L.Resolve(Settings.Language);
        SyncProviders();
        RebuildCards();
        foreach (var w in new Window?[] { _dock, _island, _usageWindow, _resetWindow, _shareWindow }) w?.Close();
        (_dock, _island) = (null, null);
        _tray?.BuildMenu();
        _statusRead = default; // its words are in the old language
        ApplySettings();
        _ = RefreshSoon();
    }

    async Task RefreshSoon() { while (Refreshing) await Task.Delay(200); await Refresh(); }

    public void OpenUsage()
    {
        if (_usageWindow is null)
        {
            _usageWindow = new UsageWindow(this);
            _usageWindow.Closed += (_, _) => _usageWindow = null;
            _usageWindow.Show();
            if (Spend is null) _ = RefreshSoon();
        }
        _usageWindow.Activate();
    }

    public void OpenResets()
    {
        if (_resetWindow is null)
        {
            _resetWindow = new ResetWindow(this);
            _resetWindow.Closed += (_, _) => _resetWindow = null;
            _resetWindow.Show();
        }
        _resetWindow.Activate();
    }

    public void OpenShare()
    {
        if (_shareWindow is null)
        {
            _shareWindow = new ShareWindow(this);
            _shareWindow.Closed += (_, _) => _shareWindow = null;
            _shareWindow.Show();
            if (Spend is null) _ = RefreshSoon();
        }
        _shareWindow.Activate();
    }

    public void TogglePanel() => _panel?.Toggle();

    public void OpenSettings(string? page = null)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        if (page is not null) _settingsWindow.Select(page);
        _settingsWindow.Activate();
    }
}
