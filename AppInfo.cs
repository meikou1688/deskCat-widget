namespace DeskWidget;

public record ChangeEntry(string Version, string Date, string[] Items);
public record ThirdParty(string Name, string License, string Note);

/// <summary>產品名稱、版權宣告、改版歷程與第三方元件聲明。要修改這些文字只需要改這個檔案。</summary>
public static class AppInfo
{
    public const string Name = "桌面小工具";
    public const string Owner = "Meikou Live Studio";
    public const string Copyright = "© 2026 Meikou Live Studio. All rights reserved.";

    public static string Version =>
        typeof(AppInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";

    public static string Title => $"{Name} {Version}";

    public static ChangeEntry[] Changes { get; } =
    {
        new("0.6.0", "2026-12-31", new[]
        {
            "天氣可以「使用我的位置」：在設定的天氣城市按下後，用 Windows 的定位服務取得目前位置（只用約一公里精度的座標查天氣，地名在本機判斷），之後每次啟動自動更新；Windows 定位沒開時會說明怎麼開啟，也可以繼續手動選城市。",
            "「最近的通知」只顯示最新 10 筆，更早的收起來，按「＋」展開、再按一次收合（最多保留 50 筆）。",
            "修正記憶體溫度誤報：有些記憶體會把「溫度上限」也列成感測器，之前被當成目前溫度，所以一直顯示剛好 85°C 並跳警示。現在只採用實際溫度。",
            "溫度警示的文字改成「達到警示溫度」。",
        }),
        new("0.5.1", "2026-12-31", new[]
        {
            "修正拉大面板後一移動就縮回原本大小：移動和調整大小改由小工具自己處理，不再被 Windows 的視窗貼齊功能還原。",
            "日期加上農曆（含閏月），旁邊的「？」會說明今天的黃曆：是不是吉日、宜、忌、沖煞、吉神凶煞。內容依傳統算法推算，僅供參考。",
            "面板縮到最小時，時間、日期和按鈕都能完整顯示（日期移到時間下面一行；最小寬度會跟著介面縮放調整）。",
            "修正設定頁開著或面板縮窄時，飯糰會留在面板外面的半空中：沒有地方可以站的時候牠會先躲起來，有位置再出來。",
            "修正時間上方的飯糰在溫度持續偏高時一直炸毛：現在只在溫度警示跳出來的那段時間炸毛，之後恢復平常的樣子。",
            "快捷鍵的名稱改成看得懂的寫法（例如 Ctrl + /）。",
            "修正快速拉大又縮小面板後，飯糰卡在同一個動作停不下來：版面變動時牠會先原地待著，穩定後再繼續活動。",
            "寬版的兩欄改成依各區塊的高度平均分配：天氣和系統監控在右欄，其餘區塊會自動補到比較矮的那一欄，不再全部堆在左邊。",
        }),
        new("0.5.0", "2026-12-31", new[]
        {
            "面板拉寬到一定寬度會自動分成兩欄：便利貼、行程、提醒和通知排到左邊，天氣和系統監控在右邊；拉窄就恢復一欄。記憶體用量的數字不再被切掉。",
            "設定的標題旁會顯示目前的版本號，方便確認有沒有更新成功。",
            "背景有六組色調可以選（奶油蜜橘、雲朵白、薄荷青、櫻花粉、晴空藍、晚霞），在設定的「背景色調」點色票切換，會記住選擇。",
            "新增「鎖定版面」：勾選後不能拖曳邊緣、也不能用 Ctrl＋滾輪或滑桿調整大小，設定會記住。",
            "有其他程式全螢幕（遊戲、影片、簡報）時不跳通知也不出聲，離開全螢幕後再由飯糰補上。",
        }),
        new("0.4.1", "2026-12-30", new[]
        {
            "喵叫聲換成真貓的錄音，也可以在設定換成自己的叫聲檔（mp3 或 wav）。",
            "修正飯糰爬麻繩柱的動作：依圖片實際的爪子、腳和圓盤位置對位，爬的時候一步一格、腳不再滑動，爬上去後確實趴在圓盤上，休息完直接跳回地面。",
            "貓跳台換成兩根柱子撐著寬圓盤的款式，趴得下也站得穩；它只立在面板裡面，爬的時候可能暫時蓋到上方的內容，爬完就收起來。",
        }),
        new("0.4.0", "2026-12-30", new[]
        {
            "時間上方的飯糰會眨眼、偶爾擺尾巴；貓跳台換成和飯糰相配的毛絨畫風，而且只會出現在不遮住文字和數字的位置。",
            "時間上方固定的飯糰和面板裡會活動的飯糰同時存在，可以在設定分別開關；通知和過熱警示由時間上方那隻告知。",
            "三花貓換上新造型，名字叫「飯糰」：面板裡活動的貓、通知的貓、說明頁與程式圖示都換成新的樣子，走路、跳躍、舔毛、喵叫、吃飯糰、磨爪、攀爬都是逐格動畫。",
            "三花貓會自己活動了：在面板裡各張卡片之間走動、跳躍、舔毛、喵喵叫、吃飯、磨爪、睡覺，還會爬貓跳台。",
            "牠只會在不擋住文字和數字的空位停下來，滑鼠移到牠身上時還會變透明，也不會攔截點擊；也可以在設定改成在整個桌面活動。",
            "新增喵叫聲，可調整音量、試聽或靜音。小工具隱藏時貓會停止活動，不佔用資源。",
        }),
        new("0.3.0", "2026-12-30", new[]
        {
            "面板可以直接拖曳左右邊緣、上緣、底部把手與下方兩個角落來拉長、縮短、加寬。",
            "新增「啟用 CPU 溫度」：可在小工具內下載官方 PawnIO 安裝程式，並可設定以後自動用系統管理員身分啟動。",
            "CPU、GPU、記憶體感測器改為分開啟動，其中一類失敗不影響其他類。",
            "NVIDIA 顯示卡加入 nvidia-smi 備援來源；CPU 溫度可讀取正在執行的 LibreHardwareMonitor 或 Core Temp。",
            "新增感測器診斷報告。",
            "新增說明頁、改版歷程、版權宣告與第三方元件聲明。",
            "新增安裝程式與解除安裝。",
        }),
        new("0.2.0", "2026-12-30", new[]
        {
            "套用「雲朵白」外觀：白色直式面板、橫條量表與溫度膠囊、微微傾斜的便利貼。",
            "三花貓吉祥物趴在面板上緣，有平常、提醒、過熱、睡覺四種表情。",
            "通知改由三花貓的對話泡泡告知，可以按「知道了」或「延後 5 分」。",
            "透明度只作用在背景，文字與圖示保持清楚。",
        }),
        new("0.1.0", "2026-12-30", new[]
        {
            "第一版：可拖曳、可調整大小與透明度的桌面面板，快捷鍵與系統匣圖示可一鍵隱藏與叫出。",
            "CPU、GPU、記憶體的使用率與溫度。",
            "天氣與三天預報。",
            "便利貼、自訂提醒、溫度過高警示。",
            "Google 日曆行程與行程提醒。",
        }),
    };

    public static ThirdParty[] ThirdParties { get; } =
    {
        new("內建喵叫聲（Cat Purr & Meow，Kerzoven）", "CC0", "真貓錄音，來自 opengameart.org/content/cat-purr-meow；經過剪輯、降噪與調高音調"),
        new("lunar-csharp 1.7.2", "MIT", "© 2022 6tail。黃曆的宜忌、沖煞、吉神凶煞"),
        new("LibreHardwareMonitorLib 0.9.6", "MPL-2.0",
            "硬體感測。原始碼：github.com/LibreHardwareMonitor/LibreHardwareMonitor（未修改）"),
        new("RAMSPDToolkit-NDD、DiskInfoToolkit、BlackSharp.Core", "MPL-2.0", "LibreHardwareMonitorLib 的相依元件（未修改）"),
        new("HidSharp 2.6.4", "Apache-2.0", "© James F. Bellinger。LibreHardwareMonitorLib 的相依元件"),
        new("Ical.Net 4.3.1", "MIT", "© ical-org maintainers and contributors。解析日曆"),
        new("NodaTime 3.2.0", "Apache-2.0", "© Jon Skeet。Ical.Net 的相依元件"),
        new(".NET 8 與 WPF、Mono.Posix.NETStandard", "MIT", "© .NET Foundation and Contributors、Microsoft"),
        new("Open-Meteo", "CC BY 4.0", "天氣資料來源：Open-Meteo.com"),
        new("PawnIO", "未隨附", "namazso 的驅動程式。本軟體不包含它，只在你按下按鈕時從官方發行頁下載"),
    };
}
