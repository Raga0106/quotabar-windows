using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaBarWin.Core;

namespace QuotaBarWin;

/// <summary>Every change applies at once; there is no Save button.</summary>
sealed class SettingsWindow : Window
{
    readonly App _host;
    string _page = "general";
    Theme _t = Theme.Current;

    public SettingsWindow(App host)
    {
        _host = host;
        (Width, Height, MinWidth, MinHeight) = (640, 620, 560, 420);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        (FontFamily, FontSize) = (Theme.Font, 13);
        SourceInitialized += (_, _) => Theme.TitleBar(this);
        Build();
    }

    public void Select(string page) { _page = page; Build(); }

    public void UpdateChanged() { if (_page == "about") Build(); }

    public void ApplyTheme() { if (_t != Theme.Current) Build(); }

    void Build()
    {
        _t = Theme.Current;
        Title = L.T("QuotaBar 設定", "QuotaBar 设置", "QuotaBar settings");
        (Background, Foreground) = (_t.Back, _t.Text);
        Theme.TitleBar(this);
        var nav = new StackPanel { Width = 130, Margin = new(12, 16, 0, 0) };
        foreach (var (id, name) in new[] { ("general", L.T("一般", "通用", "General")), ("providers", L.T("服務", "服务商", "Services")), ("display", L.T("顯示", "显示", "Display")), ("alerts", L.T("提醒", "提醒", "Alerts")), ("about", L.T("關於", "关于", "About")) })
        {
            var b = QuotaView.Link(name, _t, () => Select(id), id == _page ? _t.Track : null);
            b.Margin = new(0, 0, 0, 4);
            nav.Children.Add(b);
        }
        var body = new StackPanel { Margin = new(24, 18, 24, 24) };
        switch (_page) { case "providers": Services(body); break; case "display": Display(body); break; case "alerts": Alerts(body); break; case "about": About(body); break; default: General(body); break; }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new());
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(nav);
        grid.Children.Add(scroll);
        Content = grid;
    }

    void General(StackPanel p)
    {
        var s = _host.Settings;
        Choice(p, L.T("語言", "语言", "Language"), [("auto", L.T("跟隨系統", "跟随系统", "Same as Windows")), ("hant", "繁體中文"), ("hans", "简体中文"), ("en", "English")], s.Language, v => { s.Language = v; _host.ReloadAll(); Build(); });
        Check(p, L.T("開機時自動啟動", "开机时自动启动", "Start with Windows"), Autostart.Enabled, v => Autostart.Enabled = v);
        Check(p, L.T($"用 {Hotkey.Name} 開關面板", $"用 {Hotkey.Name} 开关面板", $"Open or close the panel with {Hotkey.Name}"), s.Hotkey, v => { s.Hotkey = v; _host.ApplySettings(); Build(); });
        if (_host.HotkeyTaken) Note(p, L.T("這個快捷鍵已被其他程式使用。", "这个快捷键已被其他程序使用。", "Another program already uses this shortcut."), _t.Bad);
        Check(p, L.T("顯示剩餘額度，而不是已用額度", "显示剩余额度，而不是已用额度", "Show what is left instead of what is used"), s.ShowRemaining, v => { s.ShowRemaining = v; _host.ApplySettings(); });
        Check(p, L.T("顯示服務狀態（正常或故障）", "显示服务状态（正常或故障）", "Show whether each service is up"), s.ShowStatus, v => { s.ShowStatus = v; _host.ApplySettings(); if (v) _ = _host.Refresh(); });
        Choice(p, L.T("花費的幣別", "花费的货币", "Currency for spend"), Currency.Codes.Select(c => (c, $"{Currency.Name(c)} {c}")).ToArray(), s.Currency, v => { _ = _host.SetCurrency(v); Build(); });
        if (s.Currency != "USD") Note(p, L.T("依每日參考匯率換算，和刷卡匯率不同。匯率來源：Exchange Rate API。", "按每日参考汇率换算，和刷卡汇率不同。汇率来源：Exchange Rate API。", "Converted at a daily reference rate, which differs from a card's. Rates By Exchange Rate API."));
        Check(p, L.T("在面板顯示花費估算", "在面板显示花费估算", "Show estimated spend in the panel"), s.ShowSpend, v => { s.ShowSpend = v; _host.ApplySettings(); });
        Note(p, L.T("從這台電腦上的 Claude Code 和 Codex 紀錄計算。", "从这台电脑上的 Claude Code 和 Codex 记录计算。", "Worked out from the Claude Code and Codex logs on this PC."));
    }

    void Services(StackPanel p)
    {
        Note(p, L.T("勾選要顯示的服務。標示「實驗性」的還沒有用真實帳號驗證過。", "勾选要显示的服务商。标有“实验性”的还没有用真实账号验证过。", "Choose the services to show. Those marked experimental have not been checked against a live account."));
        foreach (var d in Core.Providers.All)
        {
            var on = _host.Settings.Enabled!.Contains(d.Id);
            var name = new StackPanel { Orientation = Orientation.Horizontal, Children = { QuotaView.Text(d.Name, _t.Text, 13) } };
            if (!d.Verified) { var x = QuotaView.Text(L.T("實驗性", "实验性", "Experimental"), _t.Muted, 11); x.Margin = new(8, 0, 0, 0); name.Children.Add(x); }
            var box = new CheckBox { Content = name, IsChecked = on, Foreground = _t.Text, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(box, d.Name);
            OnToggle(box, v =>
            {
                if (v) _host.Settings.Enabled!.Add(d.Id); else _host.Settings.Enabled!.Remove(d.Id);
                _host.ReloadAll();
                Build();
            });
            UIElement how = d.UsesKey ? KeyRow(d) : QuotaView.Text(d.Detected() ? L.T("在這台電腦上找到了", "在这台电脑上找到了", "Found on this PC") : L.T("讀取本機已登入的 CLI 或 App", "读取本机已登录的 CLI 或 App", "Reads a signed-in CLI or app on this PC"), _t.Muted, 12);
            var state = _host.Providers.FirstOrDefault(x => x.Id == d.Id);
            var row = new StackPanel { Children = { box } };
            if (on || !d.UsesKey) { ((FrameworkElement)how).Margin = new(20, 4, 0, 0); row.Children.Add(how); }
            if (on && d.Hint is { } hint) { var x = QuotaView.Text(hint(), _t.Muted, 12); x.Margin = new(20, 4, 0, 0); row.Children.Add(x); }
            if (on && _host.Settings.ShowStatus && state?.Status is { } st)
            {
                var x = QuotaView.Link($"{ServiceStatus.Word(st.Level)} · " + L.T("開啟狀態頁", "打开状态页", "Open the status page"), _t, () => App.OpenUrl(st.Page));
                ((TextBlock)x.Content).Foreground = QuotaView.StatusColor(st.Level, _t);
                (x.HorizontalAlignment, x.Margin) = (HorizontalAlignment.Left, new(12, 2, 0, 0));
                row.Children.Add(x);
            }
            if (on && state?.Error is { } e) { var x = QuotaView.Text(e, _t.Warn, 12); x.Margin = new(20, 4, 0, 0); row.Children.Add(x); }
            p.Children.Add(new Border { Child = row, BorderBrush = _t.Line, BorderThickness = new(0, 0, 0, 1), Padding = new(0, 10, 0, 10) });
        }
    }

    UIElement KeyRow(ProviderDef d)
    {
        var has = Secrets.Read(d.Id) is not null;
        var box = new PasswordBox { Width = 210, Padding = new(6, 3, 6, 3), Background = _t.Back, Foreground = _t.Text, BorderBrush = _t.Muted, CaretBrush = _t.Text };
        AutomationProperties.SetName(box, d.Name + (d.Cookie ? " Cookie" : " API Key"));
        var row = new WrapPanel { Children = { box } };
        row.Children.Add(QuotaView.Link(d.Cookie ? L.T("儲存 Cookie", "保存 Cookie", "Save Cookie") : has ? L.T("更換金鑰", "更换密钥", "Replace key") : L.T("儲存金鑰", "保存密钥", "Save key"), _t, () => { if (box.Password.Trim() != "") Store(box.Password); }, _t.Track));
        if (has) row.Children.Add(QuotaView.Link(L.T("移除", "移除", "Remove"), _t, () => Store(null)));
        row.Children.Add(QuotaView.Link(d.Cookie ? L.T("開啟網站", "打开网站", "Open site") : L.T("取得金鑰", "获取密钥", "Get a key"), _t, () => App.OpenSite(d)));
        var all = new StackPanel { Children = { row } };
        void Say(string s) { var x = QuotaView.Text(s, _t.Muted, 12); x.Margin = new(0, 4, 0, 0); all.Children.Add(x); }
        if (!has && d.Detected()) Say(L.T("已找到這台電腦上的登入，不必填寫", "已找到这台电脑上的登录，不必填写", "Found a sign-in on this PC, so nothing needs entering"));
        if (d.Cookie) Say(L.T("Cookie 等同你的登入，請當成密碼保管。取得方式：登入網站後按 F12，在「網路」分頁點一個請求，複製要求標頭裡的 Cookie。", "Cookie 等同你的登录，请当成密码保管。获取方式：登录网站后按 F12，在“网络”标签页点一个请求，复制请求标头里的 Cookie。", "A Cookie is your sign-in, so treat it like a password. To get it: sign in to the site, press F12, open Network, pick a request and copy Cookie from its request headers."));
        return all;
        void Store(string? key)
        {
            if (!Secrets.Write(d.Id, key)) { MessageBox.Show(this, L.T("Windows 認證管理員無法儲存這個金鑰。", "Windows 凭据管理器无法保存这个密钥。", "Windows Credential Manager could not save this key."), Title); return; }
            _host.ReloadAll();
            Build();
        }
    }

    void Display(StackPanel p)
    {
        var s = _host.Settings;
        Head(p, L.T("系統匣圖示", "托盘图标", "Tray icon"));
        TrayStyles(p);
        Choice(p, L.T("顯示哪個服務", "显示哪个服务商", "Service"), _host.Providers.Select(x => (x.Id, x.Name)).Prepend(("", L.T("用量最高的", "用量最高的", "The highest"))).ToArray(), s.TrayProvider, v => { s.TrayProvider = v; _host.ApplySettings(); });
        Head(p, L.T("桌面小卡", "桌面卡片", "Desktop cards"));
        Check(p, L.T("顯示桌面小卡", "显示桌面卡片", "Show desktop cards"), s.ShowCard, v => { s.ShowCard = v; _host.ApplySettings(); });
        Check(p, L.T("保持在最上層", "保持在最上层", "Keep on top"), s.CardTopmost, v => { s.CardTopmost = v; _host.ApplySettings(); });
        Note(p, L.T("在小卡上按右鍵可以換樣式、大小、服務，或新增更多張。", "在卡片上点右键可以换样式、大小、服务商，或添加更多张。", "Right-click a card to change its style, size or service, or to add more."));
        Head(p, L.T("螢幕邊緣停靠條", "屏幕边缘停靠条", "Edge dock"));
        Check(p, L.T("顯示停靠條", "显示停靠条", "Show the dock"), s.ShowDock, v => { s.ShowDock = v; _host.ApplySettings(); });
        Choice(p, L.T("位置", "位置", "Side"), [("right", L.T("右側", "右侧", "Right")), ("left", L.T("左側", "左侧", "Left"))], s.DockLeft ? "left" : "right", v => { s.DockLeft = v == "left"; if (s.ShowDock) { s.ShowDock = false; _host.ApplySettings(); s.ShowDock = true; } _host.ApplySettings(); });
        Head(p, L.T("瀏海島", "刘海岛", "Island"));
        Check(p, L.T("在螢幕頂端顯示瀏海島", "在屏幕顶端显示刘海岛", "Show the island at the top of the screen"), s.ShowIsland, v => { s.ShowIsland = v; _host.ApplySettings(); });
        Choice(p, L.T("額度頁的圖表", "额度页的图表", "Chart on the quota page"), IslandView.ChartStyles.Select(c => (c, IslandView.ChartName(c))).ToArray(), s.IslandChart, v => { s.IslandChart = v; _host.ApplySettings(); });
        Head(p, L.T("重置動畫", "重置动画", "Reset animation"));
        Check(p, L.T("額度重置時播放動畫", "额度重置时播放动画", "Play an animation when a quota resets"), s.ResetMotion, v => { s.ResetMotion = v; _host.Save(); Build(); });
        Note(p, L.T("會出現在系統匣圖示、停靠條和瀏海島上，看你開了哪些。", "会出现在托盘图标、停靠条和刘海岛上，看你开了哪些。", "Shown on the tray icon, and on the dock and island when they are on."));
        if (s.ResetMotion) { var b = QuotaView.Link(L.T("預覽一次", "预览一次", "Preview it"), _t, _host.PreviewReset, _t.Track); b.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(b); }
    }

    void Alerts(StackPanel p)
    {
        var s = _host.Settings;
        var error = Note(p, "", _t.Bad);
        void Number(string label, double value, Func<double, (double, double)> pair)
        {
            var box = new TextBox { Text = $"{value:0.#}", Width = 60, Padding = new(6, 3, 6, 3), HorizontalContentAlignment = HorizontalAlignment.Right, Background = _t.Back, Foreground = _t.Text, BorderBrush = _t.Muted, CaretBrush = _t.Text };
            box.TextChanged += (_, _) =>
            {
                var ok = double.TryParse(box.Text, out var v) && Core.Settings.ValidThresholds(pair(v).Item1, pair(v).Item2);
                error.Text = ok ? "" : L.T("門檻要在 1 到 100 之間，而且警告要低於緊急。", "阈值要在 1 到 100 之间，而且警告要低于紧急。", "Use 1 to 100, with the warning below the critical level.");
                if (!ok) return;
                (s.Warn, s.Critical) = pair(v);
                _host.ApplySettings();
            };
            Labelled(p, label, box);
        }
        Number(L.T("警告門檻（已用 %）", "警告阈值（已用 %）", "Warning at (% used)"), s.Warn, v => (v, s.Critical));
        Number(L.T("緊急門檻（已用 %）", "紧急阈值（已用 %）", "Critical at (% used)"), s.Critical, v => (s.Warn, v));
        Check(p, L.T("照目前速度會提前用完時通知", "按当前速度会提前用完时通知", "Tell me when a quota is on course to run out early"), s.NotifyPace, v => { s.NotifyPace = v; _host.Save(); });
        Check(p, L.T("額度重置時通知", "额度重置时通知", "Tell me when a quota resets"), s.NotifyReset, v => { s.NotifyReset = v; _host.Save(); });
        Head(p, L.T("花費與餘額", "花费与余额", "Spend and balance"));
        var bad = Note(p, L.T("留空表示不提醒。預算在用到 80% 和超過時各通知一次，依本機紀錄估算。", "留空表示不提醒。预算在用到 80% 和超过时各通知一次，按本机记录估算。", "Leave empty for none. A budget notifies at 80% and once passed, estimated from the logs on this PC."));
        var help = bad.Text;
        void Amount(string label, double? value, string code, Action<double?> set)
        {
            var box = new TextBox { Text = value is { } x ? $"{x:0.##}" : "", Width = 90, Padding = new(6, 3, 6, 3), HorizontalContentAlignment = HorizontalAlignment.Right, Background = _t.Back, Foreground = _t.Text, BorderBrush = _t.Muted, CaretBrush = _t.Text };
            box.TextChanged += (_, _) =>
            {
                var empty = box.Text.Trim() == "";
                var ok = double.TryParse(box.Text, out var v) && v > 0 && double.IsFinite(v);
                (bad.Text, bad.Foreground) = empty || ok ? (help, _t.Muted) : (L.T("請輸入大於 0 的金額，或留空。", "请输入大于 0 的金额，或留空。", "Enter an amount above 0, or leave it empty."), _t.Bad);
                if (!empty && !ok) return;
                set(empty ? null : v);
                _host.Save();
            };
            Labelled(p, label + L.T($"（{Currency.Name(code)}）", $"（{Currency.Name(code)}）", $" ({Currency.Name(code)})"), box);
        }
        if (s.DailyBudget is null && s.MonthlyBudget is null) s.BudgetCurrency = s.Currency;
        if (s.BalanceFloor is null) s.FloorCurrency = s.Currency;
        Amount(L.T("每日預算", "每日预算", "Daily budget"), s.DailyBudget, s.BudgetCurrency, v => s.DailyBudget = v);
        Amount(L.T("每月預算", "每月预算", "Monthly budget"), s.MonthlyBudget, s.BudgetCurrency, v => s.MonthlyBudget = v);
        Amount(L.T("餘額低於這個金額時通知", "余额低于这个金额时通知", "Tell me when a balance falls below"), s.BalanceFloor, s.FloorCurrency, v => s.BalanceFloor = v);
    }

    /// <summary>Every icon style as a picture to pick from.</summary>
    void TrayStyles(StackPanel p)
    {
        var wrap = new WrapPanel { Margin = new(-3, 0, 0, 8) };
        foreach (var (id, name) in TrayArt.Styles())
        {
            using var bmp = TrayArt.Draw(id, new(64, 1), [new(64, 1), new(86, 2)], [new(64, 1), new(86, 2), new(35, 1)]);
            using var data = new MemoryStream();
            bmp.Save(data, System.Drawing.Imaging.ImageFormat.Png);
            data.Position = 0;
            var picture = System.Windows.Media.Imaging.BitmapFrame.Create(data, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var b = QuotaView.Link(name, _t, () => { _host.Settings.TrayStyle = id; _host.ApplySettings(); Build(); }, _host.Settings.TrayStyle == id ? _t.Track : null);
            var label = QuotaView.Text(name, _t.Text, 11);
            (label.TextAlignment, label.Margin) = (TextAlignment.Center, new(0, 5, 0, 0));
            (b.Content, b.Width, b.Margin) = (new StackPanel { Children = { new Image { Source = picture, Width = 26, Height = 26 }, label } }, 96, new(3, 0, 0, 3));
            wrap.Children.Add(b);
        }
        p.Children.Add(wrap);
    }

    void About(StackPanel p)
    {
        Head(p, $"QuotaBar for Windows {App.Version}");
        Note(p, L.T("非官方 Windows 版，參考 macOS 的 QuotaBar（quota.bar，MIT 授權）重新撰寫。", "非官方 Windows 版，参考 macOS 的 QuotaBar（quota.bar，MIT 许可）重新编写。", "An unofficial Windows version, rewritten after QuotaBar for macOS (quota.bar, MIT license)."));
        Head(p, L.T("更新", "更新", "Updates"));
        Updates(p, _host.Updater!);
        Head(p, L.T("隱私", "隐私", "Privacy"));
        Note(p, L.T("額度只向各服務的官方端查詢。貼上的金鑰和 Cookie 存在 Windows 認證管理員，不寫進檔案。用量在本機計算，不會上傳。模型價目每天從 GitHub 下載一次。安裝版每天檢查一次新版本，可以關閉。開啟服務狀態時，會讀取你啟用的服務的公開狀態頁；選了美元以外的幣別或設定餘額提醒時，每天從 open.er-api.com 下載一次匯率。這些請求都不含你的資料。",
            "额度只向各服务商的官方端查询。粘贴的密钥和 Cookie 存在 Windows 凭据管理器，不写进文件。用量在本机计算，不会上传。模型价目每天从 GitHub 下载一次。安装版每天检查一次新版本，可以关闭。开启服务状态时，会读取你启用的服务商的公开状态页；选了美元以外的货币或设置余额提醒时，每天从 open.er-api.com 下载一次汇率。这些请求都不含你的数据。",
            "Quotas are asked only of each service itself. Pasted keys and Cookies are kept in Windows Credential Manager, not in a file. Use is worked out on this PC and never uploaded. Model prices are downloaded from GitHub once a day. An installed copy looks for a new version once a day, which you can turn off. With service status on, the public status pages of the services you use are read. With a currency other than dollars or a balance alert, exchange rates are downloaded from open.er-api.com once a day. None of these requests carries anything about you."));
    }

    void Updates(StackPanel p, Updater u)
    {
        void Button(string text, Action click) { var b = QuotaView.Link(text, _t, click, _t.Track); (b.HorizontalAlignment, b.Margin) = (HorizontalAlignment.Left, new(0, 2, 0, 6)); p.Children.Add(b); }
        if (!u.CanUpdate)
        {
            Note(p, L.T("這個版本不會自動更新。", "这个版本不会自动更新。", "This copy does not update itself."));
            if (Updater.Page is { } page) Button(L.T("開啟下載頁", "打开下载页", "Open the download page"), () => App.OpenUrl(page));
            return;
        }
        Check(p, L.T("自動檢查並下載更新", "自动检查并下载更新", "Check for and download updates by itself"), _host.Settings.AutoUpdate, v => { _host.Settings.AutoUpdate = v; _host.Save(); });
        Note(p, u.State switch
        {
            UpdateState.Checking => L.T("正在檢查…", "正在检查…", "Checking…"),
            UpdateState.Downloading => L.T("找到新版本，正在下載…", "找到新版本，正在下载…", "Found a new version. Downloading…"),
            UpdateState.Current => L.T("已經是最新版本。", "已经是最新版本。", "This is the newest version."),
            UpdateState.Ready => L.T($"{u.Version} 版已下載，重新啟動後就會更新。", $"{u.Version} 版已下载，重新启动后就会更新。", $"Version {u.Version} is downloaded and installs when QuotaBar restarts."),
            UpdateState.Failed => L.T("更新沒有成功，請檢查網路後再試一次。目前的版本可以繼續使用。", "更新没有成功，请检查网络后再试一次。当前版本可以继续使用。", "The update did not work. Check your connection and try again. This version keeps working."),
            _ => L.T("每天檢查一次，下載後等你重新啟動才會更新。", "每天检查一次，下载后等你重新启动才会更新。", "Checked once a day. A download installs only when you restart."),
        }, u.State == UpdateState.Failed ? _t.Bad : null);
        if (u.State == UpdateState.Ready) Button(QuotaView.RestartText(u), u.Restart);
        else if (u.State is not (UpdateState.Checking or UpdateState.Downloading)) Button(L.T("立即檢查", "立即检查", "Check now"), () => _ = u.Check(true));
    }

    void Head(StackPanel p, string s) => p.Children.Add(new TextBlock { Text = s, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new(0, p.Children.Count == 0 ? 0 : 20, 0, 6) });

    TextBlock Note(StackPanel p, string s, Brush? color = null)
    {
        var n = QuotaView.Text(s, color ?? _t.Muted, 12);
        n.Margin = new(0, 2, 0, 6);
        p.Children.Add(n);
        return n;
    }

    void Check(StackPanel p, string s, bool on, Action<bool> set)
    {
        var c = new CheckBox { Content = new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap }, IsChecked = on, Foreground = _t.Text, Margin = new(0, 5, 0, 5), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(c, s);
        OnToggle(c, set);
        p.Children.Add(c);
    }

    /// <summary>Not Click: a screen reader or voice control flips the box without one.</summary>
    static void OnToggle(CheckBox c, Action<bool> set) { c.Checked += (_, _) => set(true); c.Unchecked += (_, _) => set(false); }

    void Choice(StackPanel p, string label, (string Id, string Name)[] options, string current, Action<string> set)
    {
        var c = new ComboBox { Width = 170, Padding = new(6, 3, 6, 3) };
        foreach (var o in options) c.Items.Add(o.Name);
        c.SelectedIndex = Math.Max(0, Array.FindIndex(options, o => o.Id == current));
        c.SelectionChanged += (_, _) => set(options[c.SelectedIndex].Id);
        Labelled(p, label, c);
    }

    void Labelled(StackPanel p, string label, Control box)
    {
        AutomationProperties.SetName(box, label);
        DockPanel.SetDock(box, Dock.Right);
        p.Children.Add(new DockPanel { Margin = new(0, 4, 0, 4), Children = { box, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } } });
    }
}
