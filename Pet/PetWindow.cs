using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DeskWidget.Pet;

/// <summary>把 PetRenderer 的畫圖指令轉成 WPF 的繪圖呼叫。</summary>
internal sealed class WpfCanvas : ICanvas
{
    private static readonly Dictionary<string, Brush> Brushes = new();
    private static readonly Dictionary<(string, double), Pen> Pens = new();
    private static readonly Dictionary<string, Geometry> Geometries = new();
    private static readonly Typeface Face = new(new FontFamily("Microsoft JhengHei UI, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private readonly DrawingContext _dc;
    private readonly double _dpi;

    public WpfCanvas(DrawingContext dc, double pixelsPerDip)
    {
        _dc = dc;
        _dpi = pixelsPerDip;
    }

    private static Brush? B(string? hex)
    {
        if (hex == null) return null;
        if (!Brushes.TryGetValue(hex, out var b))
        {
            b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            Brushes[hex] = b;
        }
        return b;
    }

    private static Pen? P(string? hex, double width)
    {
        if (hex == null || width <= 0) return null;
        // 會變動的線寬只有少數幾種，快取不會無限增加
        if (!Pens.TryGetValue((hex, width), out var p))
        {
            p = new Pen(B(hex), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            p.Freeze();
            if (Pens.Count < 200) Pens[(hex, width)] = p;
        }
        return p;
    }

    public void Push(double tx, double ty, double rotateDeg = 0, double sx = 1, double sy = 1)
    {
        var m = Matrix.Identity;
        m.Scale(sx, sy);
        m.Rotate(rotateDeg);
        m.Translate(tx, ty);
        _dc.PushTransform(new MatrixTransform(m));
    }

    public void Pop() => _dc.Pop();

    public void Ellipse(double cx, double cy, double rx, double ry, string? fill, string? stroke = null, double strokeWidth = 0, double opacity = 1)
    {
        if (opacity < 1) _dc.PushOpacity(Math.Max(0, opacity));
        _dc.DrawEllipse(B(fill), P(stroke, strokeWidth), new Point(cx, cy), rx, ry);
        if (opacity < 1) _dc.Pop();
    }

    public void Path(string data, string? fill, string? stroke = null, double strokeWidth = 0)
    {
        if (!Geometries.TryGetValue(data, out var g))
        {
            g = Geometry.Parse(data);
            g.Freeze();
            // 頭部等固定形狀會重複使用；隨動作變化的路徑（尾巴）不放進快取
            if (Geometries.Count < 64 && !data.Contains(" Q ")) Geometries[data] = g;
        }
        _dc.DrawGeometry(B(fill), P(stroke, strokeWidth), g);
    }

    public void Line(double x1, double y1, double x2, double y2, string stroke, double strokeWidth) =>
        _dc.DrawLine(P(stroke, strokeWidth), new Point(x1, y1), new Point(x2, y2));

    private static readonly Dictionary<string, ImageSource?> Images = new();

    /// <summary>貓圖放在程式資源的 Assets/cat/ 裡，第一次用到時載入並留在記憶體。</summary>
    internal static ImageSource? LoadImage(string file)
    {
        if (Images.TryGetValue(file, out var img)) return img;
        try
        {
            var info = Application.GetResourceStream(new Uri("Assets/cat/" + file, UriKind.Relative));
            if (info != null)
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.StreamSource = info.Stream;
                bmp.EndInit();
                bmp.Freeze();
                img = bmp;
            }
        }
        catch (Exception ex) { App.Log(ex); }
        Images[file] = img;
        return img;
    }

    public void Image(string file, double x, double y, double w, double h, double opacity = 1)
    {
        if (opacity <= 0.01 || LoadImage(file) is not { } img) return;
        if (opacity < 1) _dc.PushOpacity(opacity);
        _dc.DrawImage(img, new Rect(x, y, w, h));
        if (opacity < 1) _dc.Pop();
    }

    public void Text(double x, double y, string text, double size, string color, double opacity = 1)
    {
        if (opacity <= 0.01) return;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, B(color), _dpi);
        _dc.PushOpacity(Math.Min(1, opacity));
        _dc.DrawText(ft, new Point(x, y - ft.Baseline));
        _dc.Pop();
    }
}

/// <summary>畫出貓目前姿勢的元件。</summary>
internal sealed class PetView : FrameworkElement
{
    public const double W = 290, H = 310, OriginX = 100, OriginY = 268;

    public PetPose Pose { get; set; }

    /// <summary>實際畫貓的函式。要換造型時，換成另一個接受相同參數的函式即可，行為與視窗都不用改。</summary>
    public Action<ICanvas, PetPose> Painter { get; set; } = PetRenderer.Draw;

    public PetView()
    {
        // 圖片版的貓縮小或在高解析度螢幕放大時，用高品質取樣才不會有鋸齒
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Painter = LoadSpritePainter() ?? PetRenderer.Draw;
    }

    internal static double DiscHalfWidth { get; private set; } = 22;

    /// <summary>有放貓圖和對應表就用圖片畫；沒有、或檔案不齊，就用內建的造型。</summary>
    private static Action<ICanvas, PetPose>? LoadSpritePainter()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("Assets/cat/sprites.json", UriKind.Relative));
            if (info == null) return null;
            using var reader = new StreamReader(info.Stream);
            var painter = SpritePainter.Load(reader.ReadToEnd());
            if (painter == null || painter.Files.Any(f => WpfCanvas.LoadImage(f) == null)) return null;
            if (painter.TreeSpec is { } spec) PetBrain.Tree = spec;
            DiscHalfWidth = painter.DiscHalfWidth;
            return painter.Draw;
        }
        catch (IOException) { return null; }   // 沒有放貓圖
        catch (Exception ex) { App.Log(ex); return null; }
    }
    public double Zoom { get; set; } = 1;

    protected override void OnRender(DrawingContext dc)
    {
        var c = new WpfCanvas(dc, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        c.Push(OriginX * Zoom, OriginY * Zoom, 0, Zoom, Zoom);
        Painter(c, Pose);
        c.Pop();
    }
}

/// <summary>
/// 會活動的三花貓。牠住在一個獨立的小視窗裡，滑鼠點擊會直接穿過去，所以不會擋到面板或其他程式的操作。
/// 小工具隱藏、正在顯示通知或過熱警示時，牠會暫停，把位置讓給面板上緣那隻負責報告的貓。
/// </summary>
public sealed class PetHost
{
    private readonly MainWindow _owner;
    private readonly MainViewModel _vm;
    private readonly PetBrain _brain = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private Window? _window;
    private PetView? _view;
    private double _lastTick, _lastDraw;
    private bool _wasDesktop;
    private bool _placed;
    private DateTime _lastMeow = DateTime.MinValue;
    private readonly byte[]?[] _meows = new byte[]?[2];
    private SoundPlayer? _player;
    private int _meowIndex;

    /// <summary>貓是否正在自由活動。變動時面板要顯示或隱藏原本趴著的貓。</summary>
    public bool Active { get; private set; }
    public event Action? ActiveChanged;

    public PetHost(MainWindow owner, MainViewModel vm)
    {
        _owner = owner;
        _vm = vm;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Tick();
        _brain.Meowed += PlayMeow;

        // 測試模式：依序強制播放每個動作（先爬跳台），用來逐格檢查接觸點
        if (Environment.GetEnvironmentVariable("DESKWIDGET_PET_TEST") is { Length: > 0 } test)
        {
            _brain.Looping = true;
            foreach (var name in test.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (Enum.TryParse<PetAction>(name, true, out var a)) _brain.Script.Enqueue(a);
        }

        owner.IsVisibleChanged += (_, _) => Refresh();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.BubbleVisible) or nameof(MainViewModel.CatMood)) Refresh();
        };
        vm.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.PetEnabled) or nameof(AppSettings.PetDesktop) or nameof(AppSettings.Topmost)) Refresh();
        };
    }

    /// <summary>依目前狀態決定貓要不要出來活動。</summary>
    public void Refresh()
    {
        // 通知和過熱警示由時間上方那隻固定的飯糰負責，活動的這隻照常活動、不重複告知
        bool want = _vm.Settings.PetEnabled && _owner.IsVisible;
        try
        {
            if (want) Start();
            else Stop();
        }
        catch (Exception ex)
        {
            // 貓只是裝飾，出錯時退回原本趴著的貓，不影響小工具其他功能
            App.Log(ex);
            Stop();
        }
        bool active = want && _window?.IsVisible == true;
        if (Active != active)
        {
            Active = active;
            ActiveChanged?.Invoke();
        }
    }

    public void Close()
    {
        _timer.Stop();
        try { _window?.Close(); } catch { }
        _window = null;
        _player?.Dispose();
    }

    private void Start()
    {
        if (_window == null)
        {
            _view = new PetView();
            _window = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                ShowActivated = false,
                Focusable = false,
                IsHitTestVisible = false,
                ResizeMode = ResizeMode.NoResize,
                Title = "飯糰",
                Content = _view,
                Owner = _owner,
            };
            _window.SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(_window).Handle;
                int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, style
                    | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED
                    | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
            };
            _placed = false;
        }

        _window.Topmost = _vm.Settings.PetDesktop || _vm.Settings.Topmost;
        UpdateStage();
        MoveWindow();
        if (!_window.IsVisible && _placed) _window.Show();
        if (!_timer.IsEnabled)
        {
            _clock.Restart();
            _lastTick = _lastDraw = 0;
            _timer.Start();
        }
    }

    private void Stop()
    {
        _timer.Stop();
        _clock.Stop();
        _window?.Hide();
    }

    /// <summary>在面板裡貓畫得小一點，才不會蓋住太多內容。</summary>
    private double Zoom => Math.Clamp(_vm.Settings.Scale, 0.6, 2) * (_vm.Settings.PetDesktop ? 1 : 0.72);

    /// <summary>算出貓可以站的地方：面板裡每張卡片的上緣，或整個桌面的底部。</summary>
    private void UpdateStage()
    {
        double z = Zoom;
        bool desktop = _vm.Settings.PetDesktop;
        var stage = new PetStage();
        if (desktop)
        {
            var wa = SystemParameters.WorkArea;
            stage.Platforms.Add(new PetPlatform(0, wa.Bottom, wa.Left + 40 * z, wa.Right - 40 * z));
        }
        else
        {
            // 兩端往內縮，貓的身體和尾巴才不會超出卡片的圓角
            var need = PetBrain.TreeClearance(PetView.DiscHalfWidth);
            foreach (var (id, r, free, tall) in _owner.PetPlatforms(100 * z, 64 * z, 30 * z, need.Up * z, need.Left * z, need.Right * z))
            {
                double x0 = _owner.Left + r.Left + 44 * z, x1 = _owner.Left + r.Right - 50 * z;
                if (x1 - x0 <= 20) continue;
                stage.Platforms.Add(new PetPlatform(id, _owner.Top + r.Top, x0, x1, Clip(free), Clip(tall)));

                List<(double A, double B)> Clip(List<(double A, double B)> spans)
                {
                    var list = new List<(double A, double B)>();
                    foreach (var (a, b) in spans)
                    {
                        double ra = Math.Max(x0, _owner.Left + a), rb = Math.Min(x1, _owner.Left + b);
                        if (rb - ra >= 4) list.Add((ra, rb));
                    }
                    return list;
                }
            }
        }
        if (stage.Platforms.Count == 0)
        {
            // 面板裡暫時沒有可以站的卡片（例如設定頁開著、把其他卡片擠出畫面）：
            // 先把貓收起來，不能讓牠留在舊的位置，否則面板一移動或縮小，牠就會懸在面板外面
            _placed = false;
            if (_window is { IsVisible: true }) _window.Hide();
            return;
        }
        bool reset = !_placed || desktop != _wasDesktop;
        _placed = true;
        _wasDesktop = desktop;
        _brain.SetStage(stage, reset);
        if (_window is { IsVisible: false } && _timer.IsEnabled) { MoveWindow(); _window.Show(); }
    }

    private void Tick()
    {
        if (_window == null || _view == null) return;
        try
        {
            double now = _clock.Elapsed.TotalSeconds;
            double dt = now - _lastTick;
            _lastTick = now;

            UpdateStage();
            _brain.Update(dt, DateTime.Now);
            FadeNearMouse();

            // 靜止的動作降低重畫頻率
            if (now - _lastDraw >= 1.0 / _brain.SuggestedFps - 0.004)
            {
                _lastDraw = now;
                MoveWindow();
                _view.Pose = _brain.Pose;
                _view.InvalidateVisual();
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _vm.Settings.PetEnabled = false;
        }
    }

    /// <summary>滑鼠移到貓身上時讓牠變得幾乎透明，底下的數字和按鈕就看得到、按得到。</summary>
    private void FadeNearMouse()
    {
        if (_window == null || !NativeMethods.GetCursorPos(out var pt)) return;
        var p = _window.PointFromScreen(new Point(pt.X, pt.Y));
        double z = Zoom, dx = p.X - PetView.OriginX * z, dy = p.Y - PetView.OriginY * z;
        bool near = Math.Abs(dx) < 62 * z && dy > -86 * z && dy < 16 * z;
        double target = near ? 0.15 : 1, now = _window.Opacity;
        if (Math.Abs(now - target) > 0.01) _window.Opacity = now + (target - now) * 0.35;
    }

    private void MoveWindow()
    {
        if (_window == null || _view == null) return;
        double z = Zoom;
        if (Math.Abs(_view.Zoom - z) > 0.001 || double.IsNaN(_window.Width))
        {
            _view.Zoom = z;
            _window.Width = PetView.W * z;
            _window.Height = PetView.H * z;
        }
        double x = Math.Round(_brain.X - PetView.OriginX * z), y = Math.Round(_brain.Y - PetView.OriginY * z);
        if (_window.Left != x) _window.Left = x;
        if (_window.Top != y) _window.Top = y;
    }

    // ───────── 喵叫聲 ─────────

    private System.Windows.Media.MediaPlayer? _media;

    private void PlayMeow()
    {
        var s = _vm.Settings;
        if (!s.PetSound || s.PetVolume <= 0.01) return;
        // 至少間隔一段時間，避免太吵
        if ((DateTime.Now - _lastMeow).TotalSeconds < 40) return;
        _lastMeow = DateTime.Now;
        try
        {
            // 自己選的叫聲優先。它是一般的音訊檔（mp3、wav 等），交給系統的播放元件
            if (s.MeowFile is { Length: > 0 } custom && File.Exists(custom))
            {
                _media ??= new System.Windows.Media.MediaPlayer();
                _media.Open(new Uri(custom));
                _media.Volume = s.PetVolume * s.PetVolume;
                _media.Position = TimeSpan.Zero;
                _media.Play();
                return;
            }

            _meowIndex = (_meowIndex + 1) % _meows.Length;
            var wav = _meows[_meowIndex] ??= LoadWav($"Assets/meow{_meowIndex + 1}.wav");
            if (wav == null) return;
            var scaled = Scale(wav, s.PetVolume);
            _player?.Dispose();
            _player = new SoundPlayer(new MemoryStream(scaled));
            _player.Play();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>播放一次喵叫聲，讓使用者在設定裡試聽音量。</summary>
    public void TestMeow()
    {
        _lastMeow = DateTime.MinValue;
        PlayMeow();
    }

    private static byte[]? LoadWav(string path)
    {
        var info = Application.GetResourceStream(new Uri(path, UriKind.Relative));
        if (info == null) return null;
        using var ms = new MemoryStream();
        info.Stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>依音量縮小 16 位元 PCM 的振幅。先找到 WAV 檔裡的 data 區塊，只改聲音資料、不動檔頭。</summary>
    private static byte[] Scale(byte[] wav, double volume)
    {
        var copy = (byte[])wav.Clone();
        int start = 44;
        for (int i = 12; i + 8 <= copy.Length;)
        {
            int size = BitConverter.ToInt32(copy, i + 4);
            if (copy[i] == 'd' && copy[i + 1] == 'a' && copy[i + 2] == 't' && copy[i + 3] == 'a') { start = i + 8; break; }
            if (size < 0) break;
            i += 8 + size + (size & 1);
        }
        double gain = volume * volume;   // 聽覺上比較接近線性
        for (int i = start; i + 1 < copy.Length; i += 2)
        {
            short v = (short)(copy[i] | (copy[i + 1] << 8));
            v = (short)(v * gain);
            copy[i] = (byte)(v & 0xFF);
            copy[i + 1] = (byte)((v >> 8) & 0xFF);
        }
        return copy;
    }
}
