using System.IO;
using System.Runtime.InteropServices;

namespace DeskWidget;

/// <summary>
/// Microsoft Store 版（MSIX 套件）和 GitHub 版是同一份程式，執行時看自己有沒有套件身分來決定行為。
/// 商店版依商店政策：只由商店更新（不自己下載安裝程式）、不下載或安裝驅動程式、不以系統管理員身分執行、
/// 不建立排程工作；開機啟動改用 Windows 的「啟動應用程式」機制。
/// </summary>
public static class StoreEdition
{
    public const string StartupTaskId = "DeskWidgetStartup";
    public const string PrivacyUrl = "https://github.com/meikou1688/deskCat-widget/blob/main/PRIVACY.md";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, char[]? name);

    /// <summary>真的以 MSIX 套件執行（有套件身分）。</summary>
    public static bool IsPackaged { get; } = DetectPackaged();

    /// <summary>採用商店版的行為。測試時可用環境變數 DESKWIDGET_STORE=1 在未封裝的程式上預覽畫面。</summary>
    public static bool IsStore { get; } = IsPackaged || Environment.GetEnvironmentVariable("DESKWIDGET_STORE") == "1";

    public static bool IsNotStore => !IsStore;

    private static bool DetectPackaged()
    {
        try
        {
            int length = 0;
            // 沒有套件身分時回傳 APPMODEL_ERROR_NO_PACKAGE (15700)；有的話回傳 ERROR_INSUFFICIENT_BUFFER (122)
            return GetCurrentPackageFullName(ref length, null) != 15700;
        }
        catch { return false; }
    }

    /// <summary>
    /// 要交給其他程式（例如記事本）開啟的檔案放這裡。
    /// 套件內寫到 %AppData% 的檔案會被 Windows 轉存到套件自己的位置，其他程式照原路徑找不到。
    /// </summary>
    public static string SharedFileDir
    {
        get
        {
            if (IsPackaged)
            {
                try { return Windows.Storage.ApplicationData.Current.TemporaryFolder.Path; }
                catch (Exception ex) { App.Log(ex); }
            }
            return SettingsStore.Dir;
        }
    }

    public static string EditionText => IsStore ? "Microsoft Store 版" : "";

    public static string CpuTempButton => IsStore ? "CPU 溫度說明…" : "啟用 CPU 溫度…";

    public static string CpuTempIntro => IsStore
        ? "Windows 沒有提供讀取 CPU 溫度的正式方法。Microsoft Store 版不會安裝驅動程式，也不會以系統管理員身分執行，所以不會自己去讀。"
        : "Windows 沒有提供讀取 CPU 溫度的正式方法，要靠驅動程式加上系統管理員權限直接讀硬體。需要下面兩個條件，其他功能都不需要。";

    public static string CpuTempOtherTools => IsStore
        ? "想看 CPU 溫度，請另外開著 LibreHardwareMonitor 或 Core Temp，小工具會直接顯示它們讀到的數值。顯示卡溫度與各項使用率不受影響。"
        : "如果你已經開著 LibreHardwareMonitor 或 Core Temp，小工具會直接使用它們的 CPU 溫度，不需要上面的步驟。";

    public static string CpuTempHelp => IsStore
        ? "Windows 沒有提供讀取 CPU 溫度的正式方法。Microsoft Store 版不會安裝驅動程式，也不會以系統管理員身分執行；想看 CPU 溫度，請另外開著 LibreHardwareMonitor 或 Core Temp，小工具會直接顯示它們讀到的數值。顯示卡溫度與各項使用率不需要這些步驟。記憶體沒有溫度感測器的機種只顯示使用量。"
        : "Windows 沒有提供讀取 CPU 溫度的正式方法，需要 PawnIO 驅動程式加上系統管理員權限。到設定的「CPU 溫度」依序按「下載並安裝 PawnIO」和「以系統管理員身分重新啟動」；勾選「以後自動用系統管理員身分啟動」後只需同意一次。顯示卡溫度與各項使用率不需要這些步驟。記憶體沒有溫度感測器的機種只顯示使用量。";

    public static string DataHelp =>
        (IsStore
            ? "設定、便利貼與提醒存在這台電腦上、這個應用程式自己的資料夾（settings.json），解除安裝時會一併移除。"
            : "設定、便利貼與提醒存在 %AppData%\\DeskWidget\\settings.json，只留在這台電腦。") +
        "天氣查詢只會送出城市名稱與經緯度。完整說明請見隱私權政策。";

    // ───────── 開機啟動（商店版） ─────────

    /// <summary>目前是否會在登入時啟動。</summary>
    public static async Task<bool> GetStartupAsync()
    {
        if (!IsPackaged) return false;
        try
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(StartupTaskId);
            return task.State is Windows.ApplicationModel.StartupTaskState.Enabled
                or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    /// <summary>開啟或關閉開機啟動。回傳 (實際狀態, 要顯示給使用者的說明)。</summary>
    public static async Task<(bool On, string Message)> SetStartupAsync(bool on)
    {
        if (!IsPackaged) return (false, "");
        try
        {
            var task = await Windows.ApplicationModel.StartupTask.GetAsync(StartupTaskId);
            if (!on)
            {
                task.Disable();
                return (false, "");
            }
            var state = await task.RequestEnableAsync();
            return state switch
            {
                Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy => (true, ""),
                Windows.ApplicationModel.StartupTaskState.DisabledByUser =>
                    (false, "開機啟動之前在 Windows 被關掉了。請到 Windows 的「設定 > 應用程式 > 啟動」把桌面小工具打開。"),
                Windows.ApplicationModel.StartupTaskState.DisabledByPolicy =>
                    (false, "這台電腦的管理原則不允許開機啟動。"),
                _ => (false, ""),
            };
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return (false, "無法變更開機啟動設定。");
        }
    }
}
