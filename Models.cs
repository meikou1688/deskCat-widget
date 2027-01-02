using System.Linq;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskWidget;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public class NoteItem : Observable
{
    public static readonly string[] Palette = { "#FFE9A8", "#FBD3DA", "#D9ECFF", "#D8F0DC", "#E9DDFB" };

    private string _text = "";
    private string _color = Palette[0];

    public string Text { get => _text; set => Set(ref _text, value); }
    public string Color { get => _color; set => Set(ref _color, value); }
}

public class ReminderItem : Observable
{
    private string _text = "";
    private DateTime _due;
    private bool _daily;

    public string Text { get => _text; set => Set(ref _text, value); }
    public DateTime Due { get => _due; set { if (Set(ref _due, value)) Raise(nameof(DueText)); } }
    public bool Daily { get => _daily; set { if (Set(ref _daily, value)) Raise(nameof(DueText)); } }

    [JsonIgnore]
    public string DueText
    {
        get
        {
            if (Daily) return $"每天 {Due:HH:mm}";
            if (Due.Date == DateTime.Today) return $"今天 {Due:HH:mm}";
            if (Due.Date == DateTime.Today.AddDays(1)) return $"明天 {Due:HH:mm}";
            return Due.ToString("M/d HH:mm");
        }
    }
}

public class NoticeItem
{
    public DateTime Time { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";

    [JsonIgnore]
    public string TimeText => Time.Date == DateTime.Today ? Time.ToString("HH:mm") : Time.ToString("M/d HH:mm");
}

public class AppSettings : Observable
{
    private double _opacity = 1.0;
    private double _scale = 1.0;
    private bool _topmost = true;
    private bool _lockPosition;
    private string _city = "台北市";
    private bool _showWeather = true, _showSystem = true, _showNotes = true, _showReminders = true;
    private int _tempAlert = 85;

    public double Opacity { get => _opacity; set => Set(ref _opacity, Math.Clamp(value, 0.3, 1.0)); }
    public double Scale { get => _scale; set => Set(ref _scale, Math.Clamp(value, 0.6, 2.0)); }
    public bool Topmost { get => _topmost; set => Set(ref _topmost, value); }
    public bool LockPosition { get => _lockPosition; set => Set(ref _lockPosition, value); }
    private string _theme = "cream";
    /// <summary>背景色調的代號（見 Themes）。</summary>
    public string Theme { get => _theme; set => Set(ref _theme, value ?? "cream"); }
    private bool _lockLayout;
    /// <summary>鎖定版面：不能調整大小（拖曳邊緣、Ctrl＋滾輪、設定裡的滑桿）。</summary>
    public bool LockLayout { get => _lockLayout; set => Set(ref _lockLayout, value); }

    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 368;
    public double Height { get; set; } = 900;

    public string City { get => _city; set => Set(ref _city, value); }
    private bool _useMyLocation;
    /// <summary>天氣使用 Windows 定位服務回報的位置（使用者自己按下才會開啟）。</summary>
    public bool UseMyLocation { get => _useMyLocation; set => Set(ref _useMyLocation, value); }
    public double Latitude { get; set; } = 25.05306;
    public double Longitude { get; set; } = 121.52639;

    // Win32 RegisterHotKey 的修飾鍵：Alt=1, Ctrl=2, Shift=4, Win=8
    public uint HotkeyModifiers { get; set; } = 3;
    public uint HotkeyVk { get; set; } = 0x57; // W

    public bool ShowWeather { get => _showWeather; set => Set(ref _showWeather, value); }
    public bool ShowSystem { get => _showSystem; set => Set(ref _showSystem, value); }
    public bool ShowNotes { get => _showNotes; set => Set(ref _showNotes, value); }
    public bool ShowReminders { get => _showReminders; set => Set(ref _showReminders, value); }

    // 0.7.0 新增的區塊與選項
    private bool _showNet = true, _showDisk = true, _showTodo = true, _showAir = true, _rainAlert = true;
    private int _focusMinutes = 25, _breakMinutes = 5;
    public bool ShowNet { get => _showNet; set => Set(ref _showNet, value); }
    public bool ShowDisk { get => _showDisk; set => Set(ref _showDisk, value); }
    public bool ShowTodo { get => _showTodo; set => Set(ref _showTodo, value); }
    public bool ShowAir { get => _showAir; set => Set(ref _showAir, value); }
    /// <summary>一小時內可能下雨時提醒。</summary>
    public bool RainAlert { get => _rainAlert; set => Set(ref _rainAlert, value); }
    public int FocusMinutes { get => _focusMinutes; set => Set(ref _focusMinutes, Math.Clamp(value, 1, 180)); }
    public int BreakMinutes { get => _breakMinutes; set => Set(ref _breakMinutes, Math.Clamp(value, 1, 60)); }
    // 「資訊」區塊
    // 商店版預設不開新聞區塊，由使用者自己到設定開啟並選來源
    private bool _showWorld = true, _showMarket = true, _showNews = !StoreEdition.IsStore;
    private string _fxCodes = "USD, JPY, EUR, CNY", _stockCodes = "2330, 0050", _newsFeed = "https://feeds.feedburner.com/rsscna/intworld";
    public bool ShowWorld { get => _showWorld; set => Set(ref _showWorld, value); }
    public bool ShowMarket { get => _showMarket; set => Set(ref _showMarket, value); }
    public bool ShowNews { get => _showNews; set => Set(ref _showNews, value); }
    /// <summary>世界時鐘要顯示的城市（名稱見 InfoService.Cities）。</summary>
    public List<string> WorldCities { get; set; } = new() { "東京", "紐約", "倫敦" };
    public string FxCodes { get => _fxCodes; set => Set(ref _fxCodes, value ?? ""); }
    public string StockCodes { get => _stockCodes; set => Set(ref _stockCodes, value ?? ""); }
    public string NewsFeed { get => _newsFeed; set => Set(ref _newsFeed, (value ?? "").Trim()); }
    private bool _showMusic = true, _checkUpdates = true;
    public bool ShowMusic { get => _showMusic; set => Set(ref _showMusic, value); }
    /// <summary>每天向 GitHub 發行頁查一次有沒有新版本（只查詢，不會自己安裝）。</summary>
    public bool CheckUpdates { get => _checkUpdates; set => Set(ref _checkUpdates, value); }
    /// <summary>已經用通知告知過的新版本號，避免每天重複提醒。</summary>
    public string UpdateNotified { get; set; } = "";
    public ObservableCollection<TodoItem> Todos { get; set; } = new();

    /// <summary>溫度警示門檻（°C），0 表示關閉。</summary>
    public int TempAlert { get => _tempAlert; set => Set(ref _tempAlert, Math.Clamp(value, 0, 120)); }

    private int _eventLead = 10;
    private bool _showCalendar = true, _sound = true;

    /// <summary>行程開始前幾分鐘提醒，0 表示關閉。</summary>
    public int EventLeadMinutes { get => _eventLead; set => Set(ref _eventLead, Math.Clamp(value, 0, 240)); }
    public bool ShowCalendar { get => _showCalendar; set => Set(ref _showCalendar, value); }
    public bool Sound { get => _sound; set => Set(ref _sound, value); }

    private bool _petEnabled = true, _petDesktop, _petSound = true;
    private double _petVolume = 0.4;
    private bool _topCat = true;
    private string? _meowFile;

    /// <summary>自己選的喵叫聲檔（已複製到設定資料夾）。沒有選就用內建的叫聲。</summary>
    public string? MeowFile { get => _meowFile; set => Set(ref _meowFile, value); }

    /// <summary>時間上方那隻固定的飯糰是否顯示。牠負責用對話泡泡告知通知。</summary>
    public bool TopCat { get => _topCat; set => Set(ref _topCat, value); }

    /// <summary>三花貓是否自由活動。關閉時牠只會趴在面板上緣。</summary>
    public bool PetEnabled { get => _petEnabled; set => Set(ref _petEnabled, value); }
    /// <summary>true 表示在整個桌面活動，false 表示在面板裡的卡片之間。</summary>
    public bool PetDesktop { get => _petDesktop; set => Set(ref _petDesktop, value); }
    public bool PetSound { get => _petSound; set => Set(ref _petSound, value); }
    public double PetVolume { get => _petVolume; set => Set(ref _petVolume, Math.Clamp(value, 0, 1)); }

    /// <summary>日曆 iCal 網址，經 Windows DPAPI（目前使用者）加密後的 Base64。</summary>
    public string? CalendarUrlProtected { get; set; }

    public ObservableCollection<NoteItem> Notes { get; set; } = new();
    public ObservableCollection<ReminderItem> Reminders { get; set; } = new();
    public ObservableCollection<NoticeItem> Notices { get; set; } = new();
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskWidget");

    public static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
                if (s != null)
                {
                    s.Notes ??= new();
                    s.Reminders ??= new();
                    s.Todos ??= new();
                    s.WorldCities ??= new();
                    s.Notices ??= new();
                    return s;
                }
            }
        }
        catch
        {
            // 設定檔壞掉時保留一份備份，再用預設值啟動
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
        }

        var fresh = new AppSettings();
        fresh.Notes.Add(new NoteItem { Text = "在這裡寫下便利貼。" });
        fresh.Notes.Add(new NoteItem { Text = "右上角可以換顏色或刪除。", Color = NoteItem.Palette[1] });
        return fresh;
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
            File.Move(tmp, FilePath, true);
        }
        catch
        {
            // 存檔失敗不應該讓小工具當掉
        }
    }
}

/// <summary>一組背景色調：面板是由上到下的漸層，卡片是蓋在上面的淺色。全部都是淺色系，深色文字在各種透明度下都看得清楚。</summary>
public record ThemeDef(string Id, string Name, string[] Panel, string Card);

public static class Themes
{
    public static ThemeDef[] All { get; } =
    {
        new("cream", "奶油蜜橘", new[] { "#FFF7E8", "#FFE2BF" }, "#FFFBF3"),
        new("cloud", "雲朵白", new[] { "#FFFFFF", "#FFFFFF" }, "#EEF1F6"),
        new("mint", "薄荷青", new[] { "#ECF9F4", "#C9ECE2" }, "#F8FDFB"),
        new("sakura", "櫻花粉", new[] { "#FFF1F4", "#F8D3DE" }, "#FFF9FB"),
        new("sky", "晴空藍", new[] { "#ECF4FF", "#CBDDF8" }, "#F8FBFF"),
        new("sunset", "晚霞", new[] { "#FFEBCB", "#FFD2CF", "#D8D3F8" }, "#FFFBF8"),
    };

    public static ThemeDef Get(string? id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];
}

/// <summary>待辦事項。</summary>
public class TodoItem : Observable
{
    private string _text = "";
    private bool _done;
    public string Text { get => _text; set => Set(ref _text, value); }
    public bool Done { get => _done; set => Set(ref _done, value); }
}
