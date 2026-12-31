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
}
