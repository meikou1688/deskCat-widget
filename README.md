# 桌面小工具（DeskWidget）

Windows 10／11 的桌面小工具：天氣、CPU／GPU／記憶體監控、便利貼、提醒與 Google 日曆行程，通知由趴在面板上緣的三花貓告知。

![桌面小工具畫面](docs/screenshot.png)

> **目前狀態：0.5.0**
> 每次推送都會在 GitHub 的 Windows 環境自動建置並試跑（確認能啟動、沒有錯誤記錄，上圖就是試跑時擷取的畫面）。0.4.0 新增的飯糰動作只在試跑畫面中確認過有出現，喵叫聲沒有人實際聽過；0.3.0 新增的拖曳調整大小、啟用 CPU 溫度流程、說明頁與安裝程式，也還沒有人實際操作測試過，遇到問題歡迎回報。

## 功能

- **面板**：可拖曳移動，拖曳邊緣、底部把手或下方角落調整大小；背景透明度、內容縮放、置頂、固定位置都可以調整，並會記住。
- **一鍵隱藏與叫出**：預設快捷鍵 `Ctrl + Alt + W`（可更改），或點系統匣圖示。
- **硬體監控**：CPU、GPU（NVIDIA／AMD／Intel）、記憶體的使用率與溫度。讀不到的數值會顯示「無法取得」，不會顯示假數值；記憶體沒有溫度感測器時只顯示使用量。
- **天氣**：目前天氣與三天預報，可搜尋城市。
- **便利貼**：新增、編輯、換色、刪除，自動儲存。
- **提醒與通知**：自訂提醒（可每天重複）、溫度過高警示、行程開始前提醒。三花貓會冒出對話泡泡，可以按「知道了」或「延後 5 分」。
- **會活動的三花貓**：走動、跳躍、舔毛、喵喵叫、吃飯、爬、磨爪、睡覺。在面板裡各張卡片之間活動（也可改成整個桌面），滑鼠靠近會變透明、不會擋住點擊；可關閉，喵叫聲可調音量或靜音。
- **Google 日曆**：貼上日曆的「iCal 格式的私人網址」即可顯示接下來的行程，只讀取、不修改。

## 下載與安裝

到 [Releases](../../releases) 下載：

- `DeskWidget-Setup-x.y.z.exe`：安裝程式，含開始功能表捷徑與解除安裝，不需要系統管理員權限。
- `DeskWidget-x.y.z-portable-win-x64.zip`：免安裝版，解壓縮後執行 `DeskWidget.exe`。

程式沒有數位簽章，Windows 可能顯示「Windows 已保護您的電腦」，請按「其他資訊」再按「仍要執行」。

## 關於 CPU 溫度

Windows 沒有提供讀取 CPU 溫度的正式方法，必須透過驅動程式加上系統管理員權限直接讀硬體。本軟體使用 LibreHardwareMonitor，它需要 [PawnIO](https://pawnio.eu) 驅動程式。

- 本軟體**不包含** PawnIO。在設定的「CPU 溫度」按下按鈕時，才會從 PawnIO 官方發行頁下載安裝程式，並先檢查數位簽章。
- 勾選「以後自動用系統管理員身分啟動」會建立一個名為 `DeskWidget` 的排程工作，只需同意一次權限確認；取消勾選就會移除。
- 不啟用時，其他功能（包含顯示卡溫度）都能正常使用。
- 如果已經開著 LibreHardwareMonitor 或 Core Temp，小工具會直接使用它們的 CPU 溫度。

## 隱私

- 設定、便利貼與提醒存在 `%AppData%\DeskWidget\settings.json`，只留在本機。
- 日曆網址等同密碼，會以 Windows DPAPI（目前使用者）加密後才寫入設定檔。
- 天氣查詢只會把城市名稱與經緯度送到 Open-Meteo。

## 從原始碼建置

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```powershell
# 單一執行檔（免安裝版）
dotnet publish -c Release -o publish

# 資料夾版本，給安裝程式使用
dotnet publish -c Release -o publish-folder -p:PublishSingleFile=false
```

安裝程式使用 [NSIS](https://nsis.sourceforge.io) 3：

```powershell
makensis /DSRC=. /DPUBLISH=publish-folder /DOUTFILE=DeskWidget-Setup.exe installer\DeskWidget.nsi
```

安裝程式會把 `licenses` 資料夾一併放進安裝目錄，建置前請先把它複製到 `publish-folder\licenses`。

### 專案結構

| 檔案 | 內容 |
| --- | --- |
| `App.xaml` | 配色、樣式與三花貓造型 |
| `MainWindow.xaml` | 面板版面 |
| `MainViewModel.cs` | 畫面狀態、提醒、通知 |
| `SensorService.cs` | 硬體讀數與備援來源 |
| `WeatherService.cs`、`CalendarService.cs` | 天氣與日曆 |
| `Elevation.cs` | 系統管理員啟動的排程工作、安裝程式簽章檢查 |
| `AppInfo.cs` | 版本、版權宣告、改版歷程、第三方元件聲明 |
| `Pet/` | 會活動的三花貓：造型與動作（`PetRenderer`）、行為（`PetBrain`）、視窗與聲音（`PetWindow`）。貓圖放在 `Assets/cat/`（圖片加 `sprites.json` 對應表，由 `PetSprites` 載入），沒有圖時用內建造型 |
| `tools/import_cat.py` | 把設計交付的貓圖匯入 `Assets/cat/`（只留用到的圖並縮小） |
| `installer/` | NSIS 安裝程式腳本與圖片 |
| `tests/CalTest/` | 日曆解析與天氣的簡易測試 |
| `tests/PetPreview/` | 把三花貓的動作畫成 SVG 預覽，並模擬 30 分鐘的行為 |

## 改版歷程

### 0.5.0（2026-12-31）

- 面板拉寬到一定寬度會自動分成兩欄：便利貼、行程、提醒和通知排到左邊，天氣和系統監控在右邊；拉窄就恢復一欄。記憶體用量的數字不再被切掉。
- 設定的標題旁會顯示目前的版本號，方便確認有沒有更新成功。
- 背景有六組色調可以選（奶油蜜橘、雲朵白、薄荷青、櫻花粉、晴空藍、晚霞），在設定的「背景色調」點色票切換，會記住選擇。
- 新增「鎖定版面」：勾選後不能拖曳邊緣、也不能用 Ctrl＋滾輪或滑桿調整大小，設定會記住。
- 有其他程式全螢幕（遊戲、影片、簡報）時不跳通知也不出聲，離開全螢幕後再由飯糰補上。

### 0.4.1（2026-12-30）

- 喵叫聲換成真貓的錄音，也可以在設定換成自己的叫聲檔（mp3 或 wav）。
- 修正飯糰爬麻繩柱的動作：依圖片實際的爪子、腳和圓盤位置對位，爬的時候一步一格、腳不再滑動，爬上去後確實趴在圓盤上，休息完直接跳回地面。
- 貓跳台換成兩根柱子撐著寬圓盤的款式，趴得下也站得穩；它只立在面板裡面，爬的時候可能暫時蓋到上方的內容，爬完就收起來。

### 0.4.0（2026-12-30）

- 時間上方的飯糰會眨眼、偶爾擺尾巴；貓跳台換成和飯糰相配的毛絨畫風，而且只會出現在不遮住文字和數字的位置。
- 時間上方固定的飯糰和面板裡會活動的飯糰同時存在，可以在設定分別開關；通知和過熱警示由時間上方那隻告知。
- 三花貓換上新造型，名字叫「飯糰」：面板裡活動的貓、通知的貓、說明頁與程式圖示都換成新的樣子，走路、跳躍、舔毛、喵叫、吃飯糰、磨爪、攀爬都是逐格動畫。
- 三花貓會自己活動了：在面板裡各張卡片之間走動、跳躍、舔毛、喵喵叫、吃飯、磨爪、睡覺，還會爬貓跳台。
- 牠只會在不擋住文字和數字的空位停下來，滑鼠移到牠身上時還會變透明，也不會攔截點擊；也可以在設定改成在整個桌面活動。
- 新增喵叫聲，可調整音量、試聽或靜音。小工具隱藏時貓會停止活動，不佔用資源。

### 0.3.0（2026-12-30）

- 面板可以直接拖曳左右邊緣、上緣、底部把手與下方兩個角落來調整大小。
- 新增「啟用 CPU 溫度」流程，以及自動用系統管理員身分啟動的選項。
- CPU、GPU、記憶體感測器分開啟動；NVIDIA 顯示卡加入 nvidia-smi 備援；可讀取 LibreHardwareMonitor 或 Core Temp 的 CPU 溫度。
- 新增感測器診斷報告、說明頁、改版歷程、版權宣告與第三方元件聲明。
- 新增安裝程式與解除安裝。

### 0.2.0（2026-12-30）

- 套用「雲朵白」外觀與三花貓吉祥物，通知改由對話泡泡告知。
- 透明度只作用在背景。

### 0.1.0（2026-12-30）

- 第一版：桌面面板、硬體監控、天氣、便利貼、提醒、Google 日曆。

## 版權與授權

© 2026 Meikou Live Studio. All rights reserved.

本儲存庫公開原始碼供參考，**目前沒有採用開源授權**。未經版權所有人同意，請勿重製、修改或散布本軟體的程式、介面、標誌與三花貓吉祥物。

### 第三方元件

下列元件與資料屬於各自的作者，依各自的授權使用，完整條款在 [`licenses`](licenses) 資料夾。

| 元件 | 授權 |
| --- | --- |
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)、RAMSPDToolkit-NDD、DiskInfoToolkit、BlackSharp.Core | MPL-2.0（未修改） |
| HidSharp、NodaTime | Apache-2.0 |
| Ical.Net、.NET 8 與 WPF、Mono.Posix.NETStandard | MIT |
| 天氣資料：[Open-Meteo.com](https://open-meteo.com) | CC BY 4.0 |
| PawnIO（namazso） | 未隨附，由使用者自行選擇是否從官方下載 |
