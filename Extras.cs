using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace DeskWidget;

public record DiskInfo(string Name, string Text, double Percent);

/// <summary>0.7.0 新增的功能：網路速度、硬碟空間、待辦清單、番茄鐘、空氣品質、快下雨提醒。</summary>
public partial class MainViewModel
{
    private static readonly HttpClient ExtraHttp = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly CultureInfo InvC = CultureInfo.InvariantCulture;

    // ───────── 網路速度與硬碟空間 ─────────

    private long _netRx = -1, _netTx = -1;
    private DateTime _netAt, _diskAt;
    private string _netDown = "—", _netUp = "—";
    public string NetDownText { get => _netDown; private set => Set(ref _netDown, value); }
    public string NetUpText { get => _netUp; private set => Set(ref _netUp, value); }
    public ObservableCollection<DiskInfo> Disks { get; } = new();

    private static string Speed(double bytesPerSecond) =>
        bytesPerSecond >= 1024 * 1024 ? $"{bytesPerSecond / 1024 / 1024:0.0} MB/s"
        : bytesPerSecond >= 1024 ? $"{bytesPerSecond / 1024:0} KB/s" : $"{bytesPerSecond:0} B/s";

    private void TickExtras(DateTime now)
    {
        TickPomodoro(now);
        TickMedia(now);
        TickUpdate(now);
        TickInfo(now);
        try
        {
            if (Settings.ShowSystem && Settings.ShowNet)
            {
                // 把所有連線中的實體網路介面加總，和上一次相減就是這段時間的流量
                long rx = 0, tx = 0;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPStatistics();
                    rx += st.BytesReceived; tx += st.BytesSent;
                }
                double secs = (now - _netAt).TotalSeconds;
                if (_netRx >= 0 && secs is > 0.2 and < 30 && rx >= _netRx && tx >= _netTx)
                {
                    NetDownText = Speed((rx - _netRx) / secs);
                    NetUpText = Speed((tx - _netTx) / secs);
                }
                _netRx = rx; _netTx = tx; _netAt = now;
            }
            if (Settings.ShowSystem && Settings.ShowDisk && (now - _diskAt).TotalSeconds >= 30)
            {
                _diskAt = now;
                var list = new List<DiskInfo>();
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0) continue;
                    double total = d.TotalSize / 1073741824.0, free = d.AvailableFreeSpace / 1073741824.0;
                    list.Add(new DiskInfo(d.Name.TrimEnd('\\'), $"剩 {free:0} / {total:0} GB", Math.Clamp(100 * (1 - free / total), 0, 100)));
                }
                if (list.Count != Disks.Count || !list.SequenceEqual(Disks))
                {
                    Disks.Clear();
                    foreach (var d in list) Disks.Add(d);
                }
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // ───────── 待辦清單 ─────────

    public bool HasTodos => Settings.Todos.Count > 0;
    public string TodoSummary
    {
        get
        {
            int left = Settings.Todos.Count(t => !t.Done);
            return Settings.Todos.Count == 0 ? "" : left == 0 ? "全部完成了喵" : $"還有 {left} 件";
        }
    }
    private void RaiseTodos() { Raise(nameof(HasTodos)); Raise(nameof(TodoSummary)); }

    public void AddTodo(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        var item = new TodoItem { Text = text };
        item.PropertyChanged += (_, _) => Raise(nameof(TodoSummary));
        Settings.Todos.Add(item);
    }

    public void RemoveTodo(TodoItem item) => Settings.Todos.Remove(item);

    public void ClearDoneTodos()
    {
        for (int i = Settings.Todos.Count - 1; i >= 0; i--)
            if (Settings.Todos[i].Done) Settings.Todos.RemoveAt(i);
    }

    // ───────── 番茄鐘 ─────────

    private DateTime? _pomodoroEnd;
    private bool _pomodoroBreak;
    private string _pomodoroText = "", _pomodoroLabel = "番茄鐘";
    public string PomodoroText { get => _pomodoroText; private set => Set(ref _pomodoroText, value); }
    public string PomodoroLabel { get => _pomodoroLabel; private set => Set(ref _pomodoroLabel, value); }
    public bool PomodoroRunning => _pomodoroEnd.HasValue;

    public void StartPomodoro(bool isBreak)
    {
        _pomodoroBreak = isBreak;
        _pomodoroEnd = DateTime.Now.AddMinutes(isBreak ? Settings.BreakMinutes : Settings.FocusMinutes);
        PomodoroLabel = isBreak ? "休息中" : "專心中";
        Raise(nameof(PomodoroRunning));
        TickPomodoro(DateTime.Now);
    }

    public void StopPomodoro()
    {
        _pomodoroEnd = null;
        PomodoroText = "";
        PomodoroLabel = "番茄鐘";
        Raise(nameof(PomodoroRunning));
    }

    private void TickPomodoro(DateTime now)
    {
        if (_pomodoroEnd is not { } end) return;
        var left = end - now;
        if (left > TimeSpan.Zero)
        {
            PomodoroText = $"{(int)left.TotalMinutes:00}:{left.Seconds:00}";
            return;
        }
        bool wasBreak = _pomodoroBreak;
        StopPomodoro();
        // 由飯糰告知；有程式全螢幕時會先收著，離開全螢幕再補
        PushNotice("番茄鐘", wasBreak ? "休息結束，可以開始下一輪了喵" : $"專心 {Settings.FocusMinutes} 分鐘到了，休息一下喵");
    }

    // ───────── 空氣品質與快下雨提醒（Open-Meteo，免金鑰，CC BY 4.0） ─────────

    private string _airText = "";
    private DateTime _lastRainAlert = DateTime.MinValue;
    public string AirText { get => _airText; private set { if (Set(ref _airText, value)) Raise(nameof(HasAir)); } }
    public bool HasAir => _airText.Length > 0 && Settings.ShowAir;

    private static string AqiLevel(double aqi) => aqi <= 50 ? "良好" : aqi <= 100 ? "普通" : aqi <= 150 ? "對敏感族群不健康"
        : aqi <= 200 ? "不健康" : aqi <= 300 ? "非常不健康" : "危害";

    private async Task RefreshAirAndRainAsync()
    {
        string at = $"latitude={Settings.Latitude.ToString(InvC)}&longitude={Settings.Longitude.ToString(InvC)}";
        if (Settings.ShowAir)
        {
            try
            {
                using var doc = JsonDocument.Parse(await ExtraHttp.GetStringAsync(
                    $"https://air-quality-api.open-meteo.com/v1/air-quality?{at}&current=us_aqi,pm2_5&timezone=auto"));
                var cur = doc.RootElement.GetProperty("current");
                double? aqi = cur.TryGetProperty("us_aqi", out var a) && a.ValueKind == JsonValueKind.Number ? a.GetDouble() : null;
                double? pm = cur.TryGetProperty("pm2_5", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : null;
                AirText = aqi is { } v ? $"空氣品質 AQI {v:0}（{AqiLevel(v)}）" + (pm is { } m ? $" · PM2.5 {m:0}" : "") : "";
            }
            catch { AirText = ""; }
        }
        else AirText = "";
        Raise(nameof(HasAir));

        if (!Settings.RainAlert) return;
        try
        {
            // 每 15 分鐘一筆的降雨量預報：現在沒下、接下來一小時會下，就提醒一次（三小時內不重複）
            using var doc = JsonDocument.Parse(await ExtraHttp.GetStringAsync(
                $"https://api.open-meteo.com/v1/forecast?{at}&current=precipitation&minutely_15=precipitation&forecast_minutely_15=5&timezone=auto"));
            double now = doc.RootElement.GetProperty("current").GetProperty("precipitation").GetDouble();
            double next = 0;
            foreach (var v in doc.RootElement.GetProperty("minutely_15").GetProperty("precipitation").EnumerateArray())
                if (v.ValueKind == JsonValueKind.Number) next += v.GetDouble();
            if (now < 0.1 && next >= 0.3 && DateTime.Now - _lastRainAlert > TimeSpan.FromHours(3))
            {
                _lastRainAlert = DateTime.Now;
                PushNotice("天氣", "接下來一小時可能會下雨，出門記得帶傘喵");
            }
        }
        catch { }
    }

    // ───────── 音樂控制 ─────────

    private DateTime _mediaAt;
    private bool _mediaBusy, _hasMedia, _mediaPlaying, _volumeFromSystem;
    private string _mediaTitle = "", _mediaArtist = "";
    private double _volume = 50;
    public bool HasMedia { get => _hasMedia; private set { if (Set(ref _hasMedia, value)) Raise(nameof(NoMedia)); } }
    public bool NoMedia => !_hasMedia;
    public bool MediaPlaying { get => _mediaPlaying; private set { if (Set(ref _mediaPlaying, value)) Raise(nameof(PlayGlyph)); } }
    public string PlayGlyph => _mediaPlaying ? "\uE769" : "\uE768";
    public string MediaTitle { get => _mediaTitle; private set => Set(ref _mediaTitle, value); }
    public string MediaArtist { get => _mediaArtist; private set { if (Set(ref _mediaArtist, value)) Raise(nameof(HasArtist)); } }
    public bool HasArtist => _mediaArtist.Length > 0;
    public double Volume
    {
        get => _volume;
        set { if (Set(ref _volume, value) && !_volumeFromSystem) MediaService.SetVolume(value); }
    }

    private async void TickMedia(DateTime now)
    {
        if (!Settings.ShowMusic || _mediaBusy || (now - _mediaAt).TotalSeconds < 2) return;
        _mediaAt = now; _mediaBusy = true;
        try
        {
            var m = await MediaService.GetAsync();
            HasMedia = m.HasSession;
            MediaPlaying = m.Playing;
            MediaTitle = m.Title.Length > 0 ? m.Title : m.HasSession ? "（沒有曲名）" : "";
            MediaArtist = m.Artist;
            if (MediaService.GetVolume() is { } v && Math.Abs(v - _volume) >= 1)
            {
                _volumeFromSystem = true;
                Volume = v;
                _volumeFromSystem = false;
            }
        }
        catch (Exception ex) { App.Log(ex); }
        finally { _mediaBusy = false; }
    }

    public async Task MediaCommandAsync(string what)
    {
        if (what == "toggle") await MediaService.ToggleAsync();
        else if (what == "next") await MediaService.NextAsync();
        else await MediaService.PreviousAsync();
        _mediaAt = DateTime.MinValue;
    }

    // ───────── 自動更新 ─────────

    private readonly DateTime _startedAt = DateTime.Now;
    private DateTime _updateCheckedAt = DateTime.MinValue;
    private UpdateInfo? _update;
    private bool _updateBusy;
    private string _updateStatus = "";
    public string UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }
    public bool UpdateAvailable => _update != null;
    public bool UpdateBusy { get => _updateBusy; private set => Set(ref _updateBusy, value); }
    public string UpdateActionText => _update != null && UpdateService.CanInstall(_update) ? "下載並安裝" : "開啟下載頁";
    public UpdateInfo? Update => _update;

    private void TickUpdate(DateTime now)
    {
        // 啟動 20 秒後查第一次，之後每天一次
        if (StoreEdition.IsStore) return;   // 商店版只由 Microsoft Store 更新
        if (!Settings.CheckUpdates || (now - _startedAt).TotalSeconds < 20 || (now - _updateCheckedAt).TotalHours < 24) return;
        _ = CheckUpdateAsync(false);
    }

    public async Task CheckUpdateAsync(bool manual)
    {
        if (UpdateBusy || StoreEdition.IsStore) return;
        _updateCheckedAt = DateTime.Now;
        UpdateBusy = true;
        if (manual) UpdateStatus = "正在查詢最新版本…";
        try
        {
            _update = await UpdateService.CheckAsync();
            Raise(nameof(UpdateAvailable)); Raise(nameof(UpdateActionText));
            if (_update == null) { UpdateStatus = manual ? "已經是最新版本了。" : ""; return; }
            UpdateStatus = $"有新版本 {_update.Version}（目前 {UpdateService.CurrentVersion}）。" +
                (UpdateService.CanInstall(_update) ? "按「下載並安裝」後會核對檔案再開啟安裝程式，設定都會保留。" : "免安裝版請到下載頁取得新版，設定都會保留。");
            if (Settings.UpdateNotified != _update.Version)
            {
                Settings.UpdateNotified = _update.Version;
                PushNotice("有新版本", $"桌面小工具 {_update.Version} 出來了，到設定就可以更新喵");
            }
        }
        catch (Exception ex)
        {
            if (manual) UpdateStatus = "查不到最新版本，可能是網路沒有連線：" + ex.Message;
        }
        finally { UpdateBusy = false; }
    }

    /// <summary>下載並核對新版安裝程式，回傳檔案路徑；不能在程式內安裝時回傳 null（由視窗開啟下載頁）。</summary>
    public async Task<string?> DownloadUpdateAsync()
    {
        if (_update is not { } u || UpdateBusy) return null;
        if (StoreEdition.IsStore || !UpdateService.CanInstall(u)) return null;
        UpdateBusy = true;
        try
        {
            int last = -1;
            string file = await UpdateService.DownloadAsync(u, p =>
            {
                int pct = (int)(p * 100);
                if (pct != last) { last = pct; UpdateStatus = $"正在下載 {u.Version}… {pct}%"; }
            });
            UpdateStatus = "檔案核對無誤，正在開啟安裝程式…";
            return file;
        }
        catch (Exception ex)
        {
            UpdateStatus = "更新沒有完成：" + ex.Message + "。可以改到下載頁手動下載。";
            return "";
        }
        finally { UpdateBusy = false; }
    }

    // ───────── 資訊：世界時鐘、匯率與股票、新聞 ─────────

    private DateTime _infoAt = DateTime.MinValue;
    private int _clockMinute = -1;
    private bool _infoBusy, _infoHooked;
    private string _marketNote = "", _newsNote = "";
    public ObservableCollection<ClockItem> Clocks { get; } = new();
    public ObservableCollection<MarketItem> Market { get; } = new();
    public ObservableCollection<NewsItem> News { get; } = new();
    public string MarketNote { get => _marketNote; private set => Set(ref _marketNote, value); }
    public string NewsNote { get => _newsNote; private set { if (Set(ref _newsNote, value)) Raise(nameof(HasNewsNote)); } }
    public bool HasNewsNote => _newsNote.Length > 0;

    public void RefreshClocks()
    {
        Clocks.Clear();
        foreach (var c in InfoService.Clocks(Settings.WorldCities, DateTime.Now)) Clocks.Add(c);
    }

    public void ToggleWorldCity(string name, bool on)
    {
        if (on && !Settings.WorldCities.Contains(name)) Settings.WorldCities.Add(name);
        if (!on) Settings.WorldCities.Remove(name);
        RefreshClocks();
        ScheduleSave();
    }

    private void TickInfo(DateTime now)
    {
        if (!_infoHooked)
        {
            _infoHooked = true;
            // 改了幣別、股票代號或新聞來源，就馬上重新抓
            Settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(AppSettings.FxCodes) or nameof(AppSettings.StockCodes) or nameof(AppSettings.NewsFeed)
                    or nameof(AppSettings.ShowMarket) or nameof(AppSettings.ShowNews))
                    _infoAt = DateTime.MinValue;
            };
        }
        if (Settings.ShowWorld && now.Minute != _clockMinute) { _clockMinute = now.Minute; RefreshClocks(); }
        if ((now - _infoAt).TotalMinutes >= 30 && !_infoBusy) _ = RefreshInfoAsync();
    }

    public async Task RefreshInfoAsync()
    {
        _infoBusy = true;
        _infoAt = DateTime.Now;
        try
        {
            if (Settings.ShowMarket)
            {
                var items = new List<MarketItem>();
                var notes = new List<string>();
                try
                {
                    var (fx, date) = await InfoService.RatesAsync(InfoService.Codes(Settings.FxCodes, 8));
                    items.AddRange(fx);
                    if (fx.Count > 0) notes.Add($"匯率為 1 外幣兌新台幣的參考匯率（{date}，Frankfurter）");
                }
                catch { notes.Add("匯率暫時抓不到"); }
                try
                {
                    var (st, date) = await InfoService.StocksAsync(InfoService.Codes(Settings.StockCodes, 8));
                    items.AddRange(st);
                    if (st.Count > 0) notes.Add($"台股為 {date} 收盤價，不是即時報價（臺灣證券交易所）");
                }
                catch { notes.Add("台股資料暫時抓不到"); }
                Market.Clear();
                foreach (var i in items) Market.Add(i);
                MarketNote = string.Join("；", notes);
            }
            if (Settings.ShowNews)
            {
                try
                {
                    var news = await InfoService.NewsAsync(Settings.NewsFeed, 5);
                    News.Clear();
                    foreach (var n in news) News.Add(n);
                    NewsNote = news.Count == 0 ? "這個來源沒有讀到新聞，請到設定換一個來源。" : "";
                }
                catch { News.Clear(); NewsNote = "新聞暫時抓不到，請確認網路或到設定換一個來源。"; }
            }
        }
        finally { _infoBusy = false; }
    }
}
