# QuotaBar for Windows：設計與實作計畫

> 這是第一版（只有 Codex 和 Claude）的設計紀錄。目前的功能請看 README 和 roadmap。

## 目的
在 Windows 上抬眼就看到 Codex 與 Claude 的剩餘額度與重置時間。使用者已核准此設計（Codex＋Claude）。

## 作法與取捨
- **C# / .NET 8 WPF（採用）**：原生系統匣、省資源、可打包成單一 exe。
- Electron：介面好做，但常駐記憶體高。
- Python：系統匣與打包較不穩定。

## 資料來源（都不讀取也不保存 token）
- Codex：`codex app-server` → `account/rateLimits/read`。
- Claude：`claude -p --input-format stream-json --output-format stream-json --verbose --no-session-persistence`
  → control request `get_usage`。Anthropic 不允許第三方程式收集登入 token，所以由官方 CLI 自行驗證。
  此查詢在官方 SDK 標示為實驗性，未來可能改變。

## 規則
- 每 5 分鐘更新一次，可手動。單次查詢逾時 30 秒，結束時清掉整個子程序樹。
- 失敗時保留上次數字並標示「資料未更新」；從未成功則顯示原因，絕不顯示 0%。
- 重置時間已過的視窗不再當成目前用量。
- 通知：80%、95%、重置，各在每個重置週期只發一次；門檻可調。首次啟動只提醒目前最高的一級。
- 系統匣圖示顯示各服務中最高的用量；黃＝警告、紅＝緊急、灰＝無資料。
- 桌面小卡可拖曳、置頂、關閉；位置會記住，螢幕改變時拉回可見範圍。
- 設定存於 `%APPDATA%\QuotaBarWin\settings.json`；損毀時用預設值。
- 開機啟動預設關閉（HKCU Run）。

## 不做
花費統計、排行榜、瀏海島、其他服務。

## 檔案
- `src/Core/Models.cs`：`QuotaWindow`、`ProviderSnapshot`
- `src/Core/Parsers.cs`：`CodexParser.Parse`、`ClaudeParser.Parse`
- `src/Core/CliClient.cs`：尋找並執行 CLI、逾時處理
- `src/Core/AlertEngine.cs`：通知判斷
- `src/Core/Settings.cs`：設定讀寫
- `src/App.xaml.cs`、`TrayIcon.cs`、`QuotaView.cs`、視窗：介面
- `tests/`：解析、通知、設定的測試

## 步驟
1. 先寫解析、通知、設定的測試，再實作到通過。
2. CLI 查詢，對真實 Codex 帳號驗證。
3. 系統匣、面板、小卡、設定視窗。
4. 執行、截圖、發佈單一 exe。

## 特別檢查
CLI 未安裝；未登入；逾時；欄位為 null 或缺少；視窗在兩次更新之間重置。
