using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace DeskWidget;

public record UpdateInfo(string Version, string PageUrl, string SetupUrl, string SetupName, string Sha256, long Size);

/// <summary>
/// 自動更新：只向這個專案在 GitHub 的公開發行頁查最新版本。
/// 不會自己安裝：要使用者按下按鈕才下載，下載後核對 GitHub 公布的 SHA-256 才執行安裝程式。
/// 設定存在 %AppData%，安裝新版不會動到。
/// </summary>
public static class UpdateService
{
    public const string Repo = "meikou1688/deskCat-widget";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";
    private static readonly HttpClient Http = Make();

    private static HttpClient Make()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("DeskWidget-updater");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// <summary>有 Uninstall.exe 代表是用安裝程式裝的；免安裝版只開啟下載頁。</summary>
    public static bool IsInstalled => File.Exists(Path.Combine(AppContext.BaseDirectory, "Uninstall.exe"));

    public static string CurrentVersion =>
        Environment.GetEnvironmentVariable("DESKWIDGET_FAKE_VERSION") is { Length: > 0 } v ? v : AppInfo.Version;

    public static bool IsNewer(string latest, string current) =>
        Version.TryParse(latest, out var a) && Version.TryParse(current, out var b) && a > b;

    /// <summary>查最新的正式版；沒有比較新的就回傳 null。查不到會丟出例外。</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
        var r = doc.RootElement;
        string version = (r.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V');
        if (!IsNewer(version, CurrentVersion)) return null;
        string page = r.TryGetProperty("html_url", out var hu) ? hu.GetString() ?? ReleasesPage : ReleasesPage;
        string url = "", name = "", sha = ""; long size = 0;
        if (r.TryGetProperty("assets", out var assets))
            foreach (var a in assets.EnumerateArray())
            {
                string n = a.GetProperty("name").GetString() ?? "";
                if (!n.StartsWith("DeskWidget-Setup", StringComparison.OrdinalIgnoreCase) || !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                name = n;
                url = a.GetProperty("browser_download_url").GetString() ?? "";
                size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
                string digest = a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String ? dg.GetString() ?? "" : "";
                sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : "";
            }
        // 下載網址必須是這個專案自己的發行檔
        if (!url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) url = "";
        return new UpdateInfo(version, page, url, name, sha, size);
    }

    /// <summary>可以在程式內下載安裝：安裝版，而且 GitHub 有公布這個檔案的 SHA-256。</summary>
    public static bool CanInstall(UpdateInfo u) => IsInstalled && u.SetupUrl.Length > 0 && u.Sha256.Length == 64;

    /// <summary>下載安裝程式並核對 SHA-256；不符就刪掉並丟出例外。回傳檔案路徑。</summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, Action<double>? progress = null)
    {
        string dir = Path.Combine(Path.GetTempPath(), "DeskWidget-update");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, $"DeskWidget-Setup-{u.Version}.exe");
        using (var resp = await Http.GetAsync(u.SetupUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? u.Size;
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(file);
            var buf = new byte[81920];
            long done = 0; int n;
            while ((n = await src.ReadAsync(buf)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n));
                done += n;
                if (total > 0) progress?.Invoke(Math.Min(1.0, (double)done / total));
            }
        }
        string actual;
        await using (var f = File.OpenRead(file)) actual = Convert.ToHexString(await SHA256.HashDataAsync(f));
        if (!actual.Equals(u.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(file); } catch { }
            throw new InvalidDataException("下載的檔案和 GitHub 公布的 SHA-256 不一致");
        }
        return file;
    }
}
