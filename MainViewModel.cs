using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace DeskWidget;

public partial class MainViewModel : Observable
{
    private const string Dim = "#6B7180", Cool = "#4A4F5E", Warm = "#9A5B00", Hot = "#C62828";

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _clock, _saveTimer, _weatherTimer, _calendarTimer;
    private readonly SensorService _sensors = new();
    private readonly HashSet<string> _notifiedEvents = new();
    private DateTime _lastTempAlert = DateTime.MinValue;
    private List<AgendaItem> _allAgenda = new();

    public AppSettings Settings { get; }
    public ObservableCollection<ForecastDay> Forecast { get; } = new();
    public ObservableCollection<AgendaItem> Agenda { get; } = new();
    public ObservableCollection<GeoResult> CityResults { get; } = new();
    public bool IsAdmin { get; } = SensorService.IsAdministrator;
    public bool IsNotAdmin => !IsAdmin;
    public bool IsStore => StoreEdition.IsStore;
    public bool IsNotStore => !StoreEdition.IsStore;
    public bool ShowRestartAdmin => IsNotAdmin && IsNotStore;

    /// <summary>要跳出系統通知時觸發（標題、內容）。</summary>
    public event Action<string, string>? Notify;

    public MainViewModel(AppSettings settings)
    {
        Settings = settings;

        Settings.PropertyChanged += (_, _) => ScheduleSave();
        Track(Settings.Notes);
        Track(Settings.Reminders);
        Track(Settings.Todos);
        Settings.Todos.CollectionChanged += (_, _) => RaiseTodos();
        foreach (var t in Settings.Todos) t.PropertyChanged += (_, _) => Raise(nameof(TodoSummary));
        Settings.Notices.CollectionChanged += (_, _) => { ScheduleSave(); Raise(nameof(HasNotices)); RaiseNotices(); };
        Settings.Reminders.CollectionChanged += (_, _) => Raise(nameof(HasReminders));

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SettingsStore.Save(Settings); };

        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => Tick();

        _weatherTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        _weatherTimer.Tick += async (_, _) => await RefreshWeatherAsync();

        _calendarTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        _calendarTimer.Tick += async (_, _) => await RefreshCalendarAsync();

        _sensors.Updated += snap => _ui.BeginInvoke(() => Apply(snap));
    }

    public void Start()
    {
        Tick();
        _clock.Start();
        _weatherTimer.Start();
        _calendarTimer.Start();
        _sensors.Start();
        if (Settings.UseMyLocation) _ = UseMyLocationAsync(quiet: true); else _ = RefreshWeatherAsync();
        _ = RefreshCalendarAsync();
    }

    public void Shutdown()
    {
        _sensors.Dispose();
        _saveTimer.Stop();
        SettingsStore.Save(Settings);
    }

    // ───────── 儲存 ─────────

    public void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void Track<T>(ObservableCollection<T> list) where T : INotifyPropertyChanged
    {
        foreach (var item in list) item.PropertyChanged += ItemChanged;
        list.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) return;
            if (e.OldItems != null) foreach (INotifyPropertyChanged i in e.OldItems) i.PropertyChanged -= ItemChanged;
            if (e.NewItems != null) foreach (INotifyPropertyChanged i in e.NewItems) i.PropertyChanged += ItemChanged;
            ScheduleSave();
        };
    }

    private void ItemChanged(object? sender, PropertyChangedEventArgs e) => ScheduleSave();

    // ───────── 時鐘、提醒 ─────────

    private string _timeText = "", _dateText = "";
    private DateTime _almanacDate;
    private string _lunarText = "", _almanacTitle = "", _almanacLuck = "", _almanacBody = "";
    private bool _almanacGood = true;
    /// <summary>農曆日期，例如「農曆十一月廿三」。</summary>
    public string LunarText { get => _lunarText; private set => Set(ref _lunarText, value); }
    public string AlmanacTitle { get => _almanacTitle; private set => Set(ref _almanacTitle, value); }
    public string AlmanacLuck { get => _almanacLuck; private set => Set(ref _almanacLuck, value); }
    public string AlmanacBody { get => _almanacBody; private set => Set(ref _almanacBody, value); }
    public bool AlmanacGood { get => _almanacGood; private set => Set(ref _almanacGood, value); }

    public string TimeText { get => _timeText; private set => Set(ref _timeText, value); }
    public string DateText { get => _dateText; private set => Set(ref _dateText, value); }

    private void Tick()
    {
        var now = DateTime.Now;
        FlushHeld();
        TickExtras(now);
        TimeText = now.ToString("HH:mm");
        DateText = $"{now:M月d日} {WeatherService.WeekdayName(now.DayOfWeek)}";
        if (now.Date != _almanacDate)
        {
            _almanacDate = now.Date;
            LunarText = Almanac.LunarDate(now);
            var day = Almanac.Today(now);
            AlmanacTitle = day?.Title ?? LunarText;
            AlmanacLuck = day?.Luck ?? "今天的黃曆資料算不出來。";
            AlmanacGood = day?.Good ?? true;
            AlmanacBody = day == null ? "" : string.Join("\n", day.Lines);
        }

        foreach (var r in Settings.Reminders.Where(r => r.Due <= now).ToList())
        {
            // 過期超過一天的單次提醒（例如電腦關機期間）仍然通知一次，再移除
            PushNotice("提醒", r.Text);
            if (r.Daily)
            {
                var next = r.Due;
                while (next <= now) next = next.AddDays(1);
                r.Due = next;
            }
            else
            {
                Settings.Reminders.Remove(r);
            }
        }

        int lead = Settings.EventLeadMinutes;
        if (lead > 0)
        {
            foreach (var ev in _allAgenda)
            {
                if (ev.AllDay || ev.Start <= now || ev.Start - now > TimeSpan.FromMinutes(lead)) continue;
                if (!_notifiedEvents.Add(ev.Key)) continue;
                int mins = Math.Max(1, (int)Math.Ceiling((ev.Start - now).TotalMinutes));
                PushNotice("Google 日曆", $"{ev.Title} {mins} 分鐘後開始喵（{ev.Start:HH:mm}）");
            }
        }

        if (BubbleVisible && now >= _bubbleUntil) DismissBubble();
        if (now.Second == 0)
        {
            TrimAgenda();
            UpdateMood();
        }
    }

    /// <summary>全螢幕期間先收著的通知，離開全螢幕後補上。</summary>
    private readonly List<(DateTime Time, string Title, string Message, bool Hot)> _held = new();
    /// <summary>判斷現在是不是有程式全螢幕（測試時可以換掉）。</summary>
    public Func<bool> IsFullScreen { get; set; } = NativeMethods.FullScreenBusy;

    /// <summary>離開全螢幕後，把收著的通知補上：每一則都記進通知清單，泡泡顯示最新的一則。</summary>
    private void FlushHeld()
    {
        if (_held.Count == 0 || IsFullScreen()) return;
        var held = _held.ToArray();
        _held.Clear();
        foreach (var h in held) Show(h.Time, h.Title, h.Message, h.Hot, h.Equals(held[^1]));
    }

    public void PushNotice(string title, string message, bool hot = false)
    {
        var now = DateTime.Now;
        // 有程式全螢幕時不打擾：不跳泡泡、不出聲，等離開全螢幕再補
        if (IsFullScreen())
        {
            _held.Add((now, title, message, hot));
            if (_held.Count > 20) _held.RemoveAt(0);
            return;
        }
        Show(now, title, message, hot, true);
    }

    private void Show(DateTime now, string title, string message, bool hot, bool announce)
    {
        Settings.Notices.Insert(0, new NoticeItem { Time = now, Title = title, Message = message });
        while (Settings.Notices.Count > MaxNotices) Settings.Notices.RemoveAt(Settings.Notices.Count - 1);

        if (!announce) return;
        // 由三花貓的對話泡泡告知
        BubbleText = message;
        BubbleSub = $"{now:HH:mm} · {title}";
        _bubbleHot = hot;
        _bubbleUntil = DateTime.Now.AddSeconds(90);
        BubbleVisible = true;
        UpdateMood();
        Notify?.Invoke(title, message);
    }

    // ───────── 三花貓與對話泡泡 ─────────

    private bool _bubbleVisible, _bubbleHot, _overheating;
    private DateTime _bubbleUntil;
    private string _bubbleText = "", _bubbleSub = "", _catMood = "calm";
    public bool BubbleVisible { get => _bubbleVisible; private set => Set(ref _bubbleVisible, value); }
    public string BubbleText { get => _bubbleText; private set => Set(ref _bubbleText, value); }
    public string BubbleSub { get => _bubbleSub; private set => Set(ref _bubbleSub, value); }
    public string CatMood { get => _catMood; private set => Set(ref _catMood, value); }

    public void DismissBubble()
    {
        BubbleVisible = false;
        UpdateMood();
    }

    /// <summary>「延後 5 分」：五分鐘後再提醒一次同樣的內容。</summary>
    public void SnoozeBubble()
    {
        if (BubbleText.Length > 0)
            Settings.Reminders.Add(new ReminderItem { Text = BubbleText, Due = DateTime.Now.AddMinutes(5) });
        DismissBubble();
    }

    private void UpdateMood()
    {
        int hour = DateTime.Now.Hour;
        CatMood = BubbleVisible ? (_bubbleHot ? "hot" : "alert")
            : hour < 6 ? "sleep"
            : "calm";
    }

    public bool HasNotices => Settings.Notices.Count > 0;

    // 最近的通知：平常只顯示最新的 10 筆，更舊的收起來，按「＋」展開、再按一次收合
    private const int MaxNotices = 50, ShownNoticeCount = 10;
    private bool _noticesExpanded;
    public bool NoticesExpanded
    {
        get => _noticesExpanded;
        set { if (Set(ref _noticesExpanded, value)) RaiseNotices(); }
    }
    public IEnumerable<NoticeItem> ShownNotices => _noticesExpanded ? Settings.Notices.ToList() : Settings.Notices.Take(ShownNoticeCount).ToList();
    public bool HasMoreNotices => Settings.Notices.Count > ShownNoticeCount;
    public string MoreNoticesText => _noticesExpanded ? "－ 收合" : $"＋ 看更早的 {Settings.Notices.Count - ShownNoticeCount} 筆";
    private void RaiseNotices()
    {
        if (Settings.Notices.Count <= ShownNoticeCount) _noticesExpanded = false;
        Raise(nameof(ShownNotices)); Raise(nameof(HasMoreNotices)); Raise(nameof(MoreNoticesText)); Raise(nameof(NoticesExpanded));
    }
    public bool HasReminders => Settings.Reminders.Count > 0;

    private string _reminderStatus = "";
    public string ReminderStatus { get => _reminderStatus; private set => Set(ref _reminderStatus, value); }

    /// <summary>時間可以寫 HH:mm，或寫數字代表幾分鐘後。</summary>
    public bool AddReminder(string text, string when, bool daily)
    {
        text = text.Trim();
        when = when.Trim().Replace('：', ':');
        if (text.Length == 0) { ReminderStatus = "請先輸入提醒內容。"; return false; }

        DateTime due;
        var m = Regex.Match(when, @"^(\d{1,2}):(\d{2})$");
        if (m.Success && int.Parse(m.Groups[1].Value) < 24 && int.Parse(m.Groups[2].Value) < 60)
        {
            due = DateTime.Today.AddHours(int.Parse(m.Groups[1].Value)).AddMinutes(int.Parse(m.Groups[2].Value));
            if (due <= DateTime.Now) due = due.AddDays(1);
        }
        else if (int.TryParse(when, out int minutes) && minutes is > 0 and <= 60 * 24 * 7)
        {
            due = DateTime.Now.AddMinutes(minutes);
        }
        else
        {
            ReminderStatus = "時間請寫成 14:30，或寫數字代表幾分鐘後。";
            return false;
        }

        Settings.Reminders.Add(new ReminderItem { Text = text, Due = due, Daily = daily });
        ReminderStatus = "";
        return true;
    }

    // ───────── 硬體監控 ─────────

    private double _cpuLoad, _gpuLoad, _memLoad;
    private string _cpuLoadText = "—", _gpuLoadText = "—", _memLoadText = "—";
    private string _cpuTempText = "…", _gpuTempText = "…", _memTempText = "…";
    private string _cpuTempBrush = Dim, _gpuTempBrush = Dim, _memTempBrush = Dim;
    private string _cpuHint = "", _gpuHint = "", _memHint = "", _memDetail = "", _sensorError = "";

    public double CpuLoad { get => _cpuLoad; private set => Set(ref _cpuLoad, value); }
    public double GpuLoad { get => _gpuLoad; private set => Set(ref _gpuLoad, value); }
    public double MemLoad { get => _memLoad; private set => Set(ref _memLoad, value); }
    public string CpuLoadText { get => _cpuLoadText; private set => Set(ref _cpuLoadText, value); }
    public string GpuLoadText { get => _gpuLoadText; private set => Set(ref _gpuLoadText, value); }
    public string MemLoadText { get => _memLoadText; private set => Set(ref _memLoadText, value); }
    public string CpuTempText { get => _cpuTempText; private set => Set(ref _cpuTempText, value); }
    public string GpuTempText { get => _gpuTempText; private set => Set(ref _gpuTempText, value); }
    public string MemTempText { get => _memTempText; private set => Set(ref _memTempText, value); }
    public string CpuTempBrush { get => _cpuTempBrush; private set => Set(ref _cpuTempBrush, value); }
    public string GpuTempBrush { get => _gpuTempBrush; private set => Set(ref _gpuTempBrush, value); }
    public string MemTempBrush { get => _memTempBrush; private set => Set(ref _memTempBrush, value); }
    public string CpuHint { get => _cpuHint; private set => Set(ref _cpuHint, value); }
    public string GpuHint { get => _gpuHint; private set => Set(ref _gpuHint, value); }
    public string MemHint { get => _memHint; private set => Set(ref _memHint, value); }
    public string MemDetail { get => _memDetail; private set => Set(ref _memDetail, value); }
    public string SensorError { get => _sensorError; private set { if (Set(ref _sensorError, value)) Raise(nameof(HasSensorError)); } }
    public bool HasSensorError => _sensorError.Length > 0;

    private const string NoTemp = "無法取得";

    // ───────── 啟用 CPU 溫度 ─────────

    private bool _cpuTempMissing, _pawnIo = SensorService.IsPawnIoInstalled, _elevatedTask;
    private string _setupStatus = "";
    public bool CpuTempMissing { get => _cpuTempMissing; private set => Set(ref _cpuTempMissing, value); }
    public bool PawnIoDetected
    {
        get => _pawnIo;
        private set { if (Set(ref _pawnIo, value)) { Raise(nameof(PawnIoMissing)); Raise(nameof(PawnIoText)); } }
    }
    public bool PawnIoMissing => !_pawnIo && !StoreEdition.IsStore;
    public string PawnIoText => _pawnIo ? "✓ 已偵測到 PawnIO 驅動程式" : "✗ 尚未偵測到 PawnIO 驅動程式";
    public string AdminText => IsAdmin ? "✓ 目前以系統管理員身分執行" : "✗ 目前不是以系統管理員身分執行";
    public bool ElevatedTask { get => _elevatedTask; set => Set(ref _elevatedTask, value); }
    public string SetupStatus { get => _setupStatus; set => Set(ref _setupStatus, value); }
    public void RefreshPawnIo() => PawnIoDetected = SensorService.IsPawnIoInstalled;
    public Task<string> SensorReportAsync() => _sensors.RequestReportAsync();

    private void Apply(SensorSnapshot s)
    {
        CpuLoad = s.CpuLoad ?? 0;
        CpuLoadText = Percent(s.CpuLoad);
        CpuTempText = s.CpuTemp is { } ct ? $"{ct:0}°C" : NoTemp;
        CpuTempBrush = TempBrush(s.CpuTemp);
        CpuTempMissing = !s.CpuTemp.HasValue;
        CpuHint = (s.CpuName ?? "處理器") + "\n" + (s.CpuTemp.HasValue
            ? "CPU 溫度（來源：" + s.CpuTempSource + "）"
            : "讀不到 CPU 溫度。請按下面的「啟用 CPU 溫度」。");

        GpuLoad = s.GpuLoad ?? 0;
        GpuLoadText = Percent(s.GpuLoad);
        GpuTempText = s.GpuTemp is { } gt ? $"{gt:0}°C" : NoTemp;
        GpuTempBrush = TempBrush(s.GpuTemp);
        GpuHint = s.GpuName == null
            ? "找不到支援的顯示卡。"
            : s.GpuName + "\n" + (s.GpuTemp.HasValue ? "GPU 溫度" : "這張顯示卡沒有提供溫度讀數。");

        MemLoad = s.MemLoad ?? 0;
        MemLoadText = Percent(s.MemLoad);
        MemDetail = s.MemUsedGb.HasValue && s.MemTotalGb.HasValue
            ? $"{s.MemUsedGb:0.0} / {s.MemTotalGb:0.0} GB" : "";
        // 讀不到記憶體溫度時只顯示使用量（對方確認過這個做法）
        MemTempText = s.MemTemp is { } mt ? $"{mt:0}°C" : MemDetail;
        MemTempBrush = TempBrush(s.MemTemp);
        MemHint = (MemDetail.Length > 0 ? "已使用 " + MemDetail + "\n" : "") + (s.MemTemp.HasValue
            ? "記憶體模組溫度"
            : "讀不到記憶體溫度。很多記憶體模組沒有溫度感測器；有感測器的機種也需要系統管理員權限與 PawnIO 驅動程式。");

        SensorError = s.Error ?? "";

        int limit = Settings.TempAlert;
        bool over = limit > 0 && (s.CpuTemp >= limit || s.GpuTemp >= limit || s.MemTemp >= limit);
        if (over != _overheating)
        {
            _overheating = over;
            UpdateMood();
        }
        if (limit > 0 && DateTime.Now - _lastTempAlert > TimeSpan.FromMinutes(10))
        {
            var hot = new List<string>();
            if (s.CpuTemp >= limit) hot.Add($"CPU {s.CpuTemp:0}°C");
            if (s.GpuTemp >= limit) hot.Add($"GPU {s.GpuTemp:0}°C");
            if (s.MemTemp >= limit) hot.Add($"記憶體 {s.MemTemp:0}°C");
            if (hot.Count > 0)
            {
                _lastTempAlert = DateTime.Now;
                PushNotice("溫度過高", string.Join("、", hot) + $"，達到警示溫度 {limit}°C。", hot: true);
            }
        }
    }

    private static string Percent(float? v) => v.HasValue ? $"{Math.Clamp(v.Value, 0, 100):0}%" : "—";

    private static string TempBrush(float? t) => t switch
    {
        null => Dim,
        < 70 => Cool,
        < 85 => Warm,
        _ => Hot,
    };

    // ───────── 天氣 ─────────

    private string _weatherIcon = "·", _weatherTemp = "—", _weatherDesc = "讀取天氣中…", _weatherMeta = "", _weatherRange = "", _cityStatus = "";
    public string WeatherIcon { get => _weatherIcon; private set => Set(ref _weatherIcon, value); }
    public string WeatherTemp { get => _weatherTemp; private set => Set(ref _weatherTemp, value); }
    public string WeatherDesc { get => _weatherDesc; private set => Set(ref _weatherDesc, value); }
    public string WeatherMeta { get => _weatherMeta; private set => Set(ref _weatherMeta, value); }
    public string WeatherRange { get => _weatherRange; private set => Set(ref _weatherRange, value); }
    public string CityStatus { get => _cityStatus; private set => Set(ref _cityStatus, value); }

    public async Task RefreshWeatherAsync()
    {
        try
        {
            var w = await WeatherService.GetAsync(Settings.Latitude, Settings.Longitude);
            var (text, icon) = WeatherService.Describe(w.Code, w.IsDay);
            WeatherIcon = icon;
            WeatherTemp = WeatherService.Fmt(w.Temp) + "°";
            WeatherDesc = text;
            WeatherMeta = $"濕度 {w.Humidity}%" + (w.RainChance is { } rc ? $" · 降雨 {rc}%" : "");
            WeatherRange = $"最高 {WeatherService.Fmt(w.High)}° · 最低 {WeatherService.Fmt(w.Low)}° · 體感 {WeatherService.Fmt(w.Feels)}°";
            Forecast.Clear();
            foreach (var d in w.Days) Forecast.Add(d);
            _weatherTimer.Interval = TimeSpan.FromMinutes(15);
            _ = RefreshAirAndRainAsync();
        }
        catch
        {
            // 不保留舊數值，避免把過期資料當成現況
            WeatherIcon = "·";
            WeatherTemp = "—";
            WeatherDesc = "天氣無法取得";
            WeatherMeta = "請確認網路連線，稍後會自動重試。";
            WeatherRange = "";
            Forecast.Clear();
            _weatherTimer.Interval = TimeSpan.FromMinutes(2);
        }
    }

    public async Task SearchCityAsync(string name)
    {
        CityResults.Clear();
        if (string.IsNullOrWhiteSpace(name)) { CityStatus = "請輸入城市名稱。"; return; }
        CityStatus = "搜尋中…";
        try
        {
            var list = await WeatherService.FindCitiesAsync(name);
            foreach (var g in list) CityResults.Add(g);
            CityStatus = list.Count == 0 ? "找不到這個城市，可以試試英文名稱。" : "請選擇：";
        }
        catch
        {
            CityStatus = "搜尋失敗，請確認網路連線。";
        }
    }

    /// <summary>用 Windows 定位服務取得位置給天氣使用。quiet 為 true 時（啟動時自動更新）失敗不顯示訊息、保留原本的位置。</summary>
    public async Task UseMyLocationAsync(bool quiet = false)
    {
        if (!quiet) CityStatus = "正在向 Windows 取得位置…";
        var r = await LocationService.LocateAsync();
        if (!r.Ok)
        {
            if (!quiet) { CityStatus = r.Message; Settings.UseMyLocation = false; }
            return;
        }
        Settings.Latitude = r.Latitude;
        Settings.Longitude = r.Longitude;
        Settings.City = r.Name;
        Settings.UseMyLocation = true;
        CityResults.Clear();
        if (!quiet) CityStatus = $"已改用目前位置：{r.Name}。之後每次啟動會自動更新。";
        ScheduleSave();
        await RefreshWeatherAsync();
    }

    public async Task ChooseCityAsync(GeoResult g)
    {
        Settings.UseMyLocation = false;   // 手動選了城市就不再自動定位
        Settings.Latitude = g.Latitude;
        Settings.Longitude = g.Longitude;
        Settings.City = g.Name;
        CityResults.Clear();
        CityStatus = "";
        ScheduleSave();
        await RefreshWeatherAsync();
    }

    // ───────── 日曆 ─────────

    private string _calendarStatus = "";
    public string CalendarStatus { get => _calendarStatus; private set => Set(ref _calendarStatus, value); }
    public bool CalendarConnected => !string.IsNullOrEmpty(Settings.CalendarUrlProtected);
    public bool CalendarNotConnected => !CalendarConnected;
    public bool HasAgenda => Agenda.Count > 0;

    private string? GetCalendarUrl()
    {
        try
        {
            if (string.IsNullOrEmpty(Settings.CalendarUrlProtected)) return null;
            var raw = ProtectedData.Unprotect(Convert.FromBase64String(Settings.CalendarUrlProtected), null,
                DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(raw);
        }
        catch { return null; }
    }

    /// <summary>儲存日曆網址。網址用 Windows 帳號加密後才寫入設定檔。</summary>
    public async Task<bool> SetCalendarUrlAsync(string input)
    {
        var url = CalendarService.NormalizeUrl(input);
        if (url == null)
        {
            CalendarStatus = "網址格式不正確，必須是 https:// 開頭的 iCal 網址。";
            return false;
        }

        Settings.CalendarUrlProtected = Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(url), null, DataProtectionScope.CurrentUser));
        RaiseCalendarState();
        ScheduleSave();
        await RefreshCalendarAsync();
        return true;
    }

    public void DisconnectCalendar()
    {
        Settings.CalendarUrlProtected = null;
        _allAgenda = new();
        Agenda.Clear();
        CalendarStatus = "";
        RaiseCalendarState();
        ScheduleSave();
    }

    private void RaiseCalendarState()
    {
        Raise(nameof(CalendarConnected));
        Raise(nameof(CalendarNotConnected));
        Raise(nameof(HasAgenda));
    }

    public async Task RefreshCalendarAsync()
    {
        if (!CalendarConnected) return;
        var url = GetCalendarUrl();
        if (url == null)
        {
            CalendarStatus = "儲存的日曆網址無法解密，請到設定重新貼上。";
            return;
        }

        try
        {
            var from = DateTime.Now;
            var items = await Task.Run(() => CalendarService.FetchAsync(url, from, DateTime.Today.AddDays(8)));
            if (!CalendarConnected) return;
            _allAgenda = items;
            TrimAgenda();
            CalendarStatus = items.Count == 0 ? "未來 7 天沒有行程。" : "";
        }
        catch (InvalidOperationException ex)
        {
            ClearAgenda("日曆無法更新：" + ex.Message);
        }
        catch
        {
            ClearAgenda("日曆無法更新：內容不是有效的 iCal 格式。");
        }
    }

    private void ClearAgenda(string status)
    {
        _allAgenda = new();
        Agenda.Clear();
        Raise(nameof(HasAgenda));
        CalendarStatus = status;
    }

    private void TrimAgenda()
    {
        var now = DateTime.Now;
        var show = _allAgenda.Where(a => a.End > now).Take(6).ToList();
        if (show.SequenceEqual(Agenda)) return;
        Agenda.Clear();
        foreach (var a in show) Agenda.Add(a);
        Raise(nameof(HasAgenda));
    }

    // ───────── 設定面板 ─────────

    private bool _settingsOpen;
    private string _hotkeyText = "", _hotkeyStatus = "";
    public bool SettingsOpen { get => _settingsOpen; set => Set(ref _settingsOpen, value); }
    public string HotkeyText { get => _hotkeyText; set => Set(ref _hotkeyText, value); }
    public string HotkeyStatus { get => _hotkeyStatus; set => Set(ref _hotkeyStatus, value); }
}
