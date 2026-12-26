# QuotaBar for Windows

在 Windows 系統匣、桌面小卡、螢幕邊緣或頂端，一眼看到 AI 編碼服務的額度。介面有繁體中文、简体中文和 English。

這是**非官方**版本，參考 macOS 的 [QuotaBar](https://quota.bar)（MIT）重新撰寫。

## 下載
到 [Releases](https://github.com/Raga0106/quotabar-windows/releases/latest) 下載其中一個：
- **`QuotaBarForWindows-win-Setup.exe`（建議）**：開啟後直接安裝，不需要管理員權限，也不必先安裝其他東西。
- `QuotaBarForWindows-win-Portable.zip`：免安裝，解壓縮後開啟 `QuotaBar for Windows.exe`。

兩種都會自動檢查更新。

程式沒有數位簽章，第一次開啟時 Windows 可能會顯示 SmartScreen 警告。

## 支援的服務（34 個）
| 讀取方式 | 服務 |
|---|---|
| 本機已登入的 CLI 或 App | Codex、Claude、Antigravity、GitHub Copilot\*、Cursor\*、Grok\*、Windsurf\*、Kiro CLI\*、Zed\*、JetBrains AI\*、火山方舟\* |
| 本機登入，或貼上金鑰 | OpenCode Go\*、Cline\*、Kilo Code\*、Amp\*、Factory Droid\*、Command Code\*、Nous Portal\* |
| 本機登入，或貼上 Cookie | Augment\*、Trae CN\* |
| 貼上 API Key 或 token | z.ai\*、智谱 GLM\*、Kimi Code\*、MiniMax\*、DeepSeek\*、OpenRouter\*、SiliconFlow\*、Warp\*、OpenAI API\*、Claude Platform\*、Manus\* |
| 貼上網站 Cookie | Qwen Cloud\*、阿里云百炼\*、小米 MiMo\* |

\* 實驗性：照原版的讀法實作，解析用範例資料測試過，尚未用真實帳號驗證。

Cookie 等同登入狀態，請當成密碼保管；它會過期，過期後要重新貼上。

## 功能
- **看額度**：系統匣圖示（12 種樣式）、面板、多張桌面小卡（7 種樣式、3 種大小）、邊緣停靠條、瀏海島（額度、用量、總覽三頁，4 種圖表）。快捷鍵 `Ctrl+Alt+Q`。
- **看時間**：重置日曆、速度預測、額度重置時的動畫。
- **看花費**：Claude Code 和 Codex 的用量統計，可用 11 種貨幣顯示；用量分享卡片可複製或存成 PNG。花費都是依公開價目估算，不是帳單。
- **提醒**：用量門檻、速度過快、額度重置、每日與每月預算、餘額過低。
- **服務狀態**：服務故障時，在面板顯示原因並連到官方狀態頁。MiniMax、Augment 等沒有可用公開狀態資料的服務不顯示。

## 更新
每天檢查一次新版本，在背景下載，**等你重新啟動 QuotaBar 才會更新**。也可以按面板上的「重新啟動並更新」，或在「設定 → 關於」立即檢查或關閉自動檢查。

下載的檔案會先核對雜湊值，損壞就不安裝。這只能防止檔案損壞；程式沒有數位簽章，所以更新的安全性取決於發佈用的 GitHub 帳號。

## 解除安裝
從 Windows「設定 → 應用程式」移除 **QuotaBar for Windows**。開機啟動項目和你貼上的金鑰、Cookie 會一起刪除。
設定和快取會留下，要完全清除請刪除 `%APPDATA%\QuotaBarWin` 和 `%LOCALAPPDATA%\QuotaBarWin`。

## 隱私
額度只向各服務的官方端查詢。貼上的金鑰和 Cookie 存在 Windows 認證管理員。用量在本機計算，不會上傳；分享卡片也只在本機產生。

除此之外只有這幾種連線，內容都不含你的資料：
- 模型價目：每天從 GitHub 下載一次。
- 新版本：每天向發佈用的 GitHub 專案檢查一次，可在設定關閉。
- 服務狀態：最多每 10 分鐘讀取一次你啟用的服務的公開狀態頁，可在設定關閉。
- 匯率：只有選了美元以外的幣別，或設定了餘額提醒時，每天從 [open.er-api.com](https://www.exchangerate-api.com) 下載一次。

## 開發
```powershell
dotnet run --project tests                 # 單元測試
dotnet run --project tests -- --live       # 讀取這台電腦上找到的服務
dotnet run --project tests -- --spend      # 掃描本機用量紀錄
dotnet run --project tests -- --status     # 讀取各服務的狀態頁和匯率
```

### 發佈新版本
需要 .NET 8 SDK、PowerShell 7，以及這個專案的寫入權限。自己改版發佈時，請先把 `src/QuotaBarWin.csproj` 的 `<UpdateSource>` 換成你的專案。

1. 提高 `src/QuotaBarWin.csproj` 的 `<Version>`。
2. 打包。`release/` 請保留上一版的檔案，才能做出小份的差異更新：
   ```powershell
   ./pack.ps1
   ```
3. 上傳並公開。這一步之後，已安裝的使用者就會收到更新：
   ```powershell
   dotnet vpk upload github --outputDir release --repoUrl https://github.com/Raga0106/quotabar-windows --tag v<版本> --publish --token (gh auth token)
   ```
