using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeskWidget;

public partial class MainWindow : Window
{
    private const int HotkeyId = 0x5157;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "DeskWidget";

    private readonly MainViewModel _vm;
    private IntPtr _hwnd;
    private bool _hotkeyRegistered;
    private readonly Pet.PetHost _pet;

    /// <summary>真的要結束程式時設為 true；否則關閉視窗只是隱藏。</summary>
    public bool AllowClose { get; set; }

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        RestoreSavedBounds();
        if (StoreEdition.IsStore) _ = RefreshStoreStartupAsync();
        else AutoStartBox.IsChecked = IsAutoStartEnabled();
        ApplyOpacity();
        BuildThemeBox();
        // 面板拉寬到一定寬度就分成兩欄（便利貼、行程、提醒、通知在左，天氣和系統監控在右）。
        // 進入和離開用不同的門檻，才不會在邊界附近來回跳動
        void ApplyColumns()
        {
            double w = ActualWidth / Math.Max(0.1, _vm.Settings.Scale);
            if (!Cards.Split && w >= 640) Cards.Split = true;
            else if (Cards.Split && w < 600) Cards.Split = false;
        }
        SizeChanged += (_, _) => ApplyColumns();
        Loaded += (_, _) => ApplyColumns();
        _vm.Settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppSettings.Scale)) ApplyColumns(); };

        // 最小寬度：標題列的時間和四個按鈕要完整放得下（日期和農曆在第二行）。介面放大時最小寬度跟著放大；
        // 以前存下的過窄尺寸，開啟時也會被放寬
        void ApplyMinSize()
        {
            double sc = Math.Max(0.1, _vm.Settings.Scale);
            MinWidth = Math.Ceiling(336 * sc);
            MinHeight = Math.Ceiling(230 * sc);
            if (Width < MinWidth) Width = MinWidth;
            if (Height < MinHeight) Height = MinHeight;
        }
        ApplyMinSize();
        _vm.Settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppSettings.Scale)) ApplyMinSize(); };

        // 測試用：啟動後自動打開設定頁或今日宜忌，讓自動試跑能擷取這些畫面
        Loaded += async (_, _) =>
        {
            string test = Environment.GetEnvironmentVariable("DESKWIDGET_UI_TEST") ?? "";
            if (test.Length == 0) return;
            await Task.Delay(2500);
            if (test.Contains("settings")) _vm.SettingsOpen = true;
            if (test.Contains("expand")) _vm.NoticesExpanded = true;
            if (test.Contains("locate"))
            {
                _vm.SettingsOpen = true;
                await _vm.UseMyLocationAsync();
                // 設定頁很長，截圖拍不到這一段，所以把結果寫成文字檔給試跑流程讀
                try { File.WriteAllText(Path.Combine(SettingsStore.Dir, "ui-test.txt"), $"UseMyLocation={_vm.Settings.UseMyLocation} City={_vm.Settings.City} Status={_vm.CityStatus}"); } catch { }
            }
            if (test.Contains("store"))
            {
                // 商店版試跑：確認套件身分、開機啟動能開能關，結果寫成文字檔
                _vm.SettingsOpen = true;
                string r = $"packaged={StoreEdition.IsPackaged} store={StoreEdition.IsStore} admin={_vm.IsAdmin} shared={StoreEdition.SharedFileDir}";
                if (StoreEdition.IsPackaged)
                {
                    r += $" startup-before={await StoreEdition.GetStartupAsync()}";
                    var (on, msg) = await StoreEdition.SetStartupAsync(true);
                    r += $" startup-enable={on} {msg}";
                    await StoreEdition.SetStartupAsync(false);
                    r += $" startup-after-disable={await StoreEdition.GetStartupAsync()}";
                }
                try { File.WriteAllText(Path.Combine(SettingsStore.Dir, "ui-test-store.txt"), r); } catch { }
            }
            if (test.Contains("almanac")) AlmanacButton.IsChecked = true;
            if (test.Contains("update"))
            {
                // 驗證查詢、下載與 SHA-256 核對（不執行安裝程式）
                _vm.SettingsOpen = true;
                await _vm.CheckUpdateAsync(true);
                string r = $"current={UpdateService.CurrentVersion} found={_vm.Update?.Version} sha={_vm.Update?.Sha256} status={_vm.UpdateStatus}";
                if (_vm.Update is { Sha256.Length: 64 } u)
                {
                    try { var f = await UpdateService.DownloadAsync(u); r += $" downloaded={new FileInfo(f).Length} verified=ok"; }
                    catch (Exception ex) { r += " download-failed=" + ex.Message; }
                }
                try { File.WriteAllText(Path.Combine(SettingsStore.Dir, "ui-test-update.txt"), r); } catch { }
            }
        };

        void ApplyLock()
        {
            bool locked = _vm.Settings.LockLayout;
            Grips.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
            ScaleSlider.IsEnabled = !locked;
        }
        ApplyLock();
        BuildInfoSettings();
        _vm.Settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppSettings.LockLayout)) ApplyLock(); };
        _vm.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.Opacity) or nameof(AppSettings.Theme)) ApplyOpacity();
            if (e.PropertyName == nameof(AppSettings.Theme)) BuildThemeBox();
        };
        _pet = new Pet.PetHost(this, vm);
        Loaded += (_, _) => _pet.Refresh();
        Loaded += (_, _) => EnsureOnScreen();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) =>
            Dispatcher.BeginInvoke(new Action(EnsureOnScreen), System.Windows.Threading.DispatcherPriority.Background);
        LayoutUpdated += (_, _) => _petObstaclesDirty = true;
        LocationChanged += (_, _) => RememberBounds();
        SizeChanged += (_, _) => RememberBounds();
    }

    /// <summary>透明度只作用在背景：面板與便利貼用繫結，卡片底色在這裡換成帶透明度的筆刷。</summary>
    private void ApplyOpacity()
    {
        var theme = Themes.Get(_vm.Settings.Theme);
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme.Card)) { Opacity = _vm.Settings.Opacity };
        brush.Freeze();
        Application.Current.Resources["CardBg"] = brush;
        Application.Current.Resources["PanelBg"] = PanelBrush(theme);
    }

    /// <summary>面板背景：由上到下的柔和漸層。</summary>
    private static Brush PanelBrush(ThemeDef theme)
    {
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.35, 1) };
        for (int i = 0; i < theme.Panel.Length; i++)
            g.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(theme.Panel[i]), theme.Panel.Length == 1 ? 0 : (double)i / (theme.Panel.Length - 1)));
        g.Freeze();
        return g;
    }

    /// <summary>設定裡的色調選擇：每組一個圓形色票，目前選的那一個有深色外框。</summary>
    private void BuildThemeBox()
    {
        ThemeBox.Children.Clear();
        foreach (var t in Themes.All)
        {
            bool on = Themes.Get(_vm.Settings.Theme).Id == t.Id;
            var swatch = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 8, 4),
                Background = PanelBrush(t), Cursor = Cursors.Hand, ToolTip = t.Name,
                BorderThickness = new Thickness(on ? 2.5 : 1),
                BorderBrush = on ? (Brush)FindResource("Text") : (Brush)FindResource("FieldBorder"),
            };
            string id = t.Id;
            swatch.MouseLeftButtonDown += (_, e) => { _vm.Settings.Theme = id; e.Handled = true; };
            ThemeBox.Children.Add(swatch);
        }
    }

    private readonly List<Rect> _petObstacles = new();
    private bool _petObstaclesDirty = true;
    private DateTime _petObstaclesAt = DateTime.MinValue;

    /// <summary>面板裡所有看得到的文字、數字、按鈕等內容的位置（相對於視窗）。貓停下來時要避開這些地方。</summary>
    private void RefreshPetObstacles()
    {
        // 版面有變動才重算，而且最多每半秒一次
        if (!_petObstaclesDirty || (DateTime.Now - _petObstaclesAt).TotalSeconds < 0.5) return;
        _petObstaclesDirty = false;
        _petObstaclesAt = DateTime.Now;
        _petObstacles.Clear();
        Collect(Root);

        void Collect(DependencyObject node)
        {
            int n = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                // Viewbox 內部多包一層不是 FrameworkElement 的容器，要繼續往裡面找（時間和日期就在裡面）
                if (child is not FrameworkElement fe) { Collect(child); continue; }
                if (!fe.IsVisible) continue;
                bool content = fe switch
                {
                    TextBlock t => !string.IsNullOrWhiteSpace(t.Text) || t.Inlines.Count > 0,
                    System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.TextBoxBase
                        or PasswordBox or System.Windows.Controls.Primitives.RangeBase or Image or System.Windows.Shapes.Path => true,
                    _ => false,
                };
                if (content && fe.ActualWidth > 0 && fe.ActualHeight > 0)
                {
                    _petObstacles.Add(fe.TransformToAncestor(this).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight)));
                    continue;   // 不用再往裡面找
                }
                Collect(child);
            }
        }
    }

    /// <summary>
    /// 飯糰可以站的地方：目前看得到的每張卡片的上緣（相對於視窗左上角），以及每段上緣中可以停下來的區段，
    /// 也就是貓站在那裡時身體不會蓋住文字、數字或按鈕的位置。
    /// 卡片上方要有 clearance 高的可見空間，貓才不會跑到面板外面。設定開著時不讓貓進來，以免妨礙操作。
    /// </summary>
    public IEnumerable<(int Id, Rect Rect, List<(double A, double B)> Free, List<(double A, double B)> Tall)> PetPlatforms(double clearance, double catHeight, double catHalfWidth, double treeHeight, double treeLeft, double treeRight)
    {
        var list = new List<(int, Rect, List<(double, double)>, List<(double, double)>)>();
        if (!IsLoaded || Scroller.ActualHeight <= 0) return list;
        RefreshPetObstacles();
        var view = Scroller.TransformToAncestor(this).TransformBounds(new Rect(0, 0, Scroller.ActualWidth, Scroller.ActualHeight));
        double panelTop = 128 * _vm.Settings.Scale;
        double headerBottom = HeaderBar.TransformToAncestor(this).TransformBounds(new Rect(0, 0, HeaderBar.ActualWidth, HeaderBar.ActualHeight)).Bottom;
        for (int i = 0; i < Cards.Children.Count; i++)
        {
            if (Cards.Children[i] is not FrameworkElement card || !card.IsVisible || card.ActualHeight < 1) continue;
            if (_vm.SettingsOpen && i == 0) continue;
            var r = card.TransformToAncestor(this).TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));
            // 上緣要在看得到的範圍內，而且上方的空間夠貓站
            if (r.Top < view.Top - 2 || r.Top > view.Bottom - 6 || r.Top - clearance < panelTop) continue;

            var free = FreeSpans(r, catHeight, catHalfWidth, catHalfWidth);
            // 緊貼在時間日期下方、又沒有任何空位的卡片不算：貓站上去一定會擋到時間或日期
            if (free.Count == 0 && r.Top - catHeight < headerBottom) continue;
            list.Add((i + 1, r, free, FreeSpans(r, treeHeight, treeLeft, treeRight)));
        }
        // 貓跳台只立在面板裡面。面板裡通常沒有一整塊跟跳台一樣高的空白，
        // 這時改立在貓本來就能停的空位：跳台會暫時蓋到上方的內容（爬完就收起來，滑鼠靠近會變透明）。
        // 優先選整座跳台都還在面板範圍內的卡片
        if (!list.Any(p => p.Item4.Count > 0))
        {
            bool Inside((int, Rect, List<(double, double)>, List<(double, double)>) p) => p.Item2.Top - treeHeight >= panelTop - 6 * _vm.Settings.Scale;
            bool anyInside = list.Any(p => Inside(p) && p.Item3.Count > 0);
            for (int i = 0; i < list.Count; i++)
                if (!anyInside || Inside(list[i]))
                    list[i] = (list[i].Item1, list[i].Item2, list[i].Item3, new List<(double, double)>(list[i].Item3));
        }
        return list;

        // 從整段上緣扣掉上方 height 高度內有內容的部分，剩下的就是可以停的區段。
        // left、right 是貓（或貓加上跳台）在落腳點左右各佔多寬
        List<(double A, double B)> FreeSpans(Rect r, double height, double left, double right)
        {
            var free = new List<(double A, double B)> { (r.Left, r.Right) };
            foreach (var o in _petObstacles)
            {
                if (o.Bottom <= r.Top - height || o.Top >= r.Top - 3) continue;
                double a = o.Left - right, b = o.Right + left;
                var next = new List<(double A, double B)>();
                foreach (var f in free)
                {
                    if (b <= f.A || a >= f.B) { next.Add(f); continue; }
                    if (a > f.A) next.Add((f.A, a));
                    if (b < f.B) next.Add((b, f.B));
                }
                free = next;
            }
            return free;
        }
    }

    private void TestMeow_Click(object sender, RoutedEventArgs e) => _pet.TestMeow();

    /// <summary>讓使用者選自己的喵叫聲檔。檔案會複製到設定資料夾，原檔之後搬走或刪掉也沒關係。</summary>
    private void PickMeow_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "選擇喵叫聲", Filter = "音訊檔|*.mp3;*.wav;*.m4a;*.wma;*.aac|所有檔案|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            Directory.CreateDirectory(SettingsStore.Dir);
            string target = Path.Combine(SettingsStore.Dir, "meow" + Path.GetExtension(dlg.FileName).ToLowerInvariant());
            _vm.Settings.MeowFile = null;   // 先放開舊檔
            File.Copy(dlg.FileName, target, true);
            _vm.Settings.MeowFile = target;
            _pet.TestMeow();
        }
        catch (Exception ex)
        {
            App.Log(ex);
            MessageBox.Show(this, "無法使用這個檔案：" + ex.Message, "喵叫聲", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ResetMeow_Click(object sender, RoutedEventArgs e)
    {
        _vm.Settings.MeowFile = null;
        _pet.TestMeow();
    }
    private void BubbleOk_Click(object sender, RoutedEventArgs e) => _vm.DismissBubble();
    private void BubbleSnooze_Click(object sender, RoutedEventArgs e) => _vm.SnoozeBubble();

    // ───────── 位置與大小 ─────────

    private void RestoreSavedBounds()
    {
        var s = _vm.Settings;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var area = SystemParameters.WorkArea;
        Width = Math.Clamp(s.Width, MinWidth, Math.Max(MinWidth, SystemParameters.VirtualScreenWidth));
        Height = Math.Clamp(s.Height, MinHeight, Math.Max(MinHeight, area.Height - 20));

        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vr = vl + SystemParameters.VirtualScreenWidth, vb = vt + SystemParameters.VirtualScreenHeight;
        bool onScreen = s.Left is { } l && s.Top is { } t &&
                        l + 80 < vr && l + Width - 80 > vl && t + 40 < vb && t > vt - 10;
        if (onScreen)
        {
            Left = s.Left!.Value;
            Top = s.Top!.Value;
        }
        else
        {
            Left = area.Right - Width - 24;
            Top = area.Top + 24;
        }
    }

    private void RememberBounds()
    {
        if (!IsLoaded || !IsVisible || WindowState != WindowState.Normal) return;
        var s = _vm.Settings;
        s.Left = Left;
        s.Top = Top;
        s.Width = Width;
        s.Height = Height;
        _vm.ScheduleSave();
    }

    /// <summary>
    /// 面板跑到看不到的地方（例如拔掉第二個螢幕、改了螢幕排列）時，搬回主螢幕右上角。
    /// 啟動、重新叫出面板、螢幕設定改變時都會檢查。
    /// </summary>
    private void EnsureOnScreen()
    {
        if (!IsLoaded || WindowState != WindowState.Normal || _dragMode >= 0) return;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (NativeMethods.HeaderOnAnyMonitor(hwnd)) return;
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(MinWidth, area.Width - 48));
        Height = Math.Min(Height, Math.Max(MinHeight, area.Height - 48));
        Left = area.Right - Width - 24;
        Top = area.Top + 24;
    }

    // 移動和調整大小都自己處理，不交給 Windows 的視窗拖曳。
    // 交給 Windows 的話，面板一碰到螢幕邊緣就會被「貼齊」功能接手（例如把下緣拉到螢幕底會自動撐滿高度），
    // 之後只要一移動，Windows 就把大小還原成貼齊前的樣子，看起來就是「一移動就縮回去」。
    // 視窗設成 NoResize 之後 Windows 不再貼齊，大小只由下面這段程式決定。
    private int _dragMode = -1;          // -1 沒有在拖；0 移動；其他是調整大小的方向代碼
    private Point _dragFrom;             // 開始拖曳時滑鼠在螢幕上的位置（與裝置無關的單位）
    private Rect _dragBounds;            // 開始拖曳時的視窗位置與大小

    private Point CursorDip()
    {
        NativeMethods.GetCursorPos(out var pt);
        var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        return m.Transform(new Point(pt.X, pt.Y));
    }

    private void BeginDrag(int mode)
    {
        _dragMode = mode;
        _dragFrom = CursorDip();
        _dragBounds = new Rect(Left, Top, Width, Height);
        Root.CaptureMouse();
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm.Settings.LockPosition || e.ButtonState != MouseButtonState.Pressed) return;
        BeginDrag(0);
    }

    private void Root_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragMode < 0) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        var now = CursorDip();
        double dx = now.X - _dragFrom.X, dy = now.Y - _dragFrom.Y;
        var b = _dragBounds;
        if (_dragMode == 0)
        {
            Left = b.X + dx;
            Top = b.Y + dy;
            return;
        }
        // 方向代碼：1 左、2 右、3 上、6 下、7 左下、8 右下
        bool left = _dragMode is 1 or 7, right = _dragMode is 2 or 8, top = _dragMode == 3, bottom = _dragMode is 6 or 7 or 8;
        double maxW = Math.Max(MinWidth, SystemParameters.VirtualScreenWidth), maxH = Math.Max(MinHeight, SystemParameters.VirtualScreenHeight);
        double w = b.Width, h = b.Height, x = b.X, y = b.Y;
        if (right) w = Math.Clamp(b.Width + dx, MinWidth, maxW);
        if (left) { w = Math.Clamp(b.Width - dx, MinWidth, maxW); x = b.Right - w; }
        if (bottom) h = Math.Clamp(b.Height + dy, MinHeight, maxH);
        if (top) { h = Math.Clamp(b.Height - dy, MinHeight, maxH); y = b.Bottom - h; }
        Left = x; Top = y; Width = w; Height = h;
    }

    private void EndDrag()
    {
        if (_dragMode < 0) return;
        _dragMode = -1;
        if (Root.IsMouseCaptured) Root.ReleaseMouseCapture();
        RememberBounds();
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => EndDrag();
    private void Root_LostMouseCapture(object sender, MouseEventArgs e) { if (_dragMode >= 0) { _dragMode = -1; RememberBounds(); } }

    private void Root_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || _vm.Settings.LockLayout) return;
        _vm.Settings.Scale = Math.Round(_vm.Settings.Scale + (e.Delta > 0 ? 0.05 : -0.05), 2);
        e.Handled = true;
    }

    // ───────── 顯示、隱藏、快捷鍵 ─────────

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.SetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE,
            NativeMethods.GetWindowLong(_hwnd, NativeMethods.GWL_EXSTYLE) | NativeMethods.WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        RegisterHotkey();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            Toggle();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Toggle()
    {
        if (IsVisible) Hide();
        else ShowWidget();
    }

    public void ShowWidget()
    {
        Show();
        (Application.Current as App)?.HideToast();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        EnsureOnScreen();
        Activate();
    }

    private void RegisterHotkey()
    {
        var s = _vm.Settings;
        if (_hotkeyRegistered) NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
        _hotkeyRegistered = NativeMethods.RegisterHotKey(_hwnd, HotkeyId,
            s.HotkeyModifiers | NativeMethods.MOD_NOREPEAT, s.HotkeyVk);
        string name = HotkeyName(s.HotkeyModifiers, s.HotkeyVk);
        _vm.HotkeyText = name;
        _vm.HotkeyStatus = _hotkeyRegistered ? "" : $"{name} 已被其他程式占用，請換一組。";
    }

    private static string HotkeyName(uint mods, uint vk)
    {
        var parts = new List<string>();
        if ((mods & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((mods & NativeMethods.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(KeyName(KeyInterop.KeyFromVirtualKey((int)vk)));
        return string.Join(" + ", parts);
    }

    private void Hotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.Tab or Key.Escape or Key.None)
            return;

        uint mods = 0;
        var m = Keyboard.Modifiers;
        if ((m & ModifierKeys.Control) != 0) mods |= NativeMethods.MOD_CONTROL;
        if ((m & ModifierKeys.Alt) != 0) mods |= NativeMethods.MOD_ALT;
        if ((m & ModifierKeys.Shift) != 0) mods |= NativeMethods.MOD_SHIFT;
        if ((m & ModifierKeys.Windows) != 0) mods |= NativeMethods.MOD_WIN;
        if (mods == 0 || mods == NativeMethods.MOD_SHIFT)
        {
            _vm.HotkeyStatus = "組合鍵需要包含 Ctrl、Alt 或 Win。";
            return;
        }

        _vm.Settings.HotkeyModifiers = mods;
        _vm.Settings.HotkeyVk = (uint)KeyInterop.VirtualKeyFromKey(key);
        RegisterHotkey();
        _vm.ScheduleSave();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        if (_hotkeyRegistered) NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
        _pet.Close();
        try { _help?.Close(); } catch { }
        base.OnClosing(e);
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => Hide();
    private void Settings_Click(object sender, RoutedEventArgs e) => _vm.SettingsOpen = !_vm.SettingsOpen;
    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        _vm.SettingsOpen = true;
        Scroller.ScrollToTop();
    }

    public void OpenSettings()
    {
        ShowWidget();
        _vm.SettingsOpen = true;
        Scroller.ScrollToTop();
    }

    private HelpWindow? _help;

    public void ShowHelp()
    {
        if (_help == null)
        {
            _help = new HelpWindow(_vm.HotkeyText);
            _help.Closed += (_, _) => _help = null;
        }
        _help.Show();
        _help.Activate();
    }

    /// <summary>把按鍵換成看得懂的名稱（例如 OemQuestion 顯示成 /）。</summary>
    private static string KeyName(Key key) => key switch
    {
        Key.OemQuestion => "/", Key.OemPeriod => ".", Key.OemComma => ",", Key.OemSemicolon => ";", Key.OemQuotes => "'",
        Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]", Key.OemPipe or Key.OemBackslash => "\\", Key.OemMinus => "-", Key.OemPlus => "=",
        Key.OemTilde => "`", Key.Space => "空白鍵", Key.Return => "Enter", Key.Back => "Backspace", Key.Next => "PageDown", Key.Prior => "PageUp",
        Key.Left => "←", Key.Right => "→", Key.Up => "↑", Key.Down => "↓",
        >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "數字鍵 " + ((int)key - (int)Key.NumPad0),
        _ => key.ToString(),
    };

    private async void UseMyLocation_Click(object sender, RoutedEventArgs e)
    {
        try { await _vm.UseMyLocationAsync(); } catch (Exception ex) { App.Log(ex); }
    }

    private void OpenLocationSettings_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:privacy-location") { UseShellExecute = true }); }
        catch (Exception ex) { App.Log(ex); }
    }

    private void MoreNotices_Click(object sender, RoutedEventArgs e) => _vm.NoticesExpanded = !_vm.NoticesExpanded;
    // ───────── 待辦清單與番茄鐘 ─────────
    private void AddTodoFromBox() { _vm.AddTodo(TodoBox.Text); TodoBox.Clear(); }
    private void TodoAdd_Click(object sender, RoutedEventArgs e) => AddTodoFromBox();
    private void TodoBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { AddTodoFromBox(); e.Handled = true; } }
    private void TodoDelete_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is TodoItem t) _vm.RemoveTodo(t); }
    private void TodoClearDone_Click(object sender, RoutedEventArgs e) => _vm.ClearDoneTodos();
    private void PomodoroFocus_Click(object sender, RoutedEventArgs e) => _vm.StartPomodoro(false);
    private void PomodoroBreak_Click(object sender, RoutedEventArgs e) => _vm.StartPomodoro(true);
    private void PomodoroStop_Click(object sender, RoutedEventArgs e) => _vm.StopPomodoro();

    // ───────── 音樂控制與更新 ─────────
    private async void Media_Click(object sender, RoutedEventArgs e) => await _vm.MediaCommandAsync((sender as FrameworkElement)?.Tag as string ?? "toggle");
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await _vm.CheckUpdateAsync(true);

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Update is not { } u) return;
        string? file = await _vm.DownloadUpdateAsync();
        try
        {
            if (file == null) Process.Start(new ProcessStartInfo(u.PageUrl) { UseShellExecute = true });   // 免安裝版：開啟下載頁
            else if (file.Length > 0)
            {
                SettingsStore.Save(_vm.Settings);
                Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });   // 安裝程式會先關掉舊版再安裝
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    // ───────── 資訊區塊 ─────────
    private void News_Click(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is NewsItem n && InfoService.IsWebUrl(n.Url))
            try { Process.Start(new ProcessStartInfo(n.Url) { UseShellExecute = true }); } catch { }
    }

    /// <summary>設定裡的城市勾選與新聞來源按鈕。</summary>
    private void BuildInfoSettings()
    {
        foreach (var c in InfoService.Cities)
        {
            var box = new CheckBox { Content = c.Name, Style = (Style)FindResource("Check"), IsChecked = _vm.Settings.WorldCities.Contains(c.Name) };
            box.Click += (_, _) => _vm.ToggleWorldCity(c.Name, box.IsChecked == true);
            WorldCityBox.Children.Add(box);
        }
        foreach (var p in InfoService.NewsPresets)
        {
            var b = new Button { Content = p.Name, Style = (Style)FindResource("GhostButton"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => _vm.Settings.NewsFeed = p.Url;
            NewsBox.Children.Add(b);
        }
    }

    private void Help_Click(object sender, RoutedEventArgs e) => ShowHelp();

    /// <summary>拖曳邊緣或把手調整大小。Tag 是 Windows 的方向代碼：1 左、2 右、3 上、6 下、7 左下、8 右下。</summary>
    private void Grip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm.Settings.LockLayout) return;
        if (!int.TryParse((sender as FrameworkElement)?.Tag as string, out int direction)) return;
        e.Handled = true;
        BeginDrag(direction);
    }
    private void Exit_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).ExitApp();
    private void TestNotice_Click(object sender, RoutedEventArgs e) => _vm.PushNotice("測試通知", "通知會像這樣出現喵");

    // ───────── 開機啟動、系統管理員、CPU 溫度 ─────────

    public static bool RunKeyExists()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) != null;
        }
        catch { return false; }
    }

    public static void SetRunKey(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(RunName, false);
    }

    /// <summary>有排程工作時，開機啟動由它負責；否則用登錄檔的 Run 機碼。</summary>
    private bool IsAutoStartEnabled()
    {
        bool task = Elevation.TaskExists(out bool matches, out bool logon);
        _vm.ElevatedTask = task && matches;
        return task && matches ? logon : RunKeyExists();
    }

    private async Task RefreshStoreStartupAsync()
    {
        bool on = await StoreEdition.GetStartupAsync();
        AutoStartBox.IsChecked = on;
    }

    private async void StoreAutoStart(bool want)
    {
        var (on, message) = await StoreEdition.SetStartupAsync(want);
        AutoStartBox.IsChecked = on;
        _vm.SetupStatus = message;
        if (message.Length > 0) _vm.PushNotice("開機啟動", message);
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        bool want = AutoStartBox.IsChecked == true;
        if (StoreEdition.IsStore) { StoreAutoStart(want); return; }
        try
        {
            if (_vm.ElevatedTask)
            {
                if (!_vm.IsAdmin || !Elevation.CreateTask(want))
                    _vm.SetupStatus = "無法更新開機啟動設定，請以系統管理員身分重新啟動後再試。";
            }
            else
            {
                SetRunKey(want);
            }
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        AutoStartBox.IsChecked = IsAutoStartEnabled();
    }

    private bool StartSelf(string arguments, bool elevate)
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Arguments = arguments };
            if (elevate) psi.Verb = "runas";
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception)
        {
            return false; // 使用者在權限確認按了取消，維持現狀
        }
    }

    private void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (StoreEdition.IsStore) return;
        if (StartSelf("--restart", elevate: true)) ((App)Application.Current).ExitApp();
    }

    private void ElevatedTask_Click(object sender, RoutedEventArgs e)
    {
        if (StoreEdition.IsStore) return;
        bool want = ElevatedTaskBox.IsChecked == true;
        _vm.SetupStatus = "";
        if (want)
        {
            if (_vm.IsAdmin)
            {
                bool atLogon = RunKeyExists();
                if (Elevation.CreateTask(atLogon))
                {
                    if (atLogon) SetRunKey(false);
                }
                else _vm.SetupStatus = "無法建立排程工作。";
            }
            else if (StartSelf("--install-task --restart", elevate: true))
            {
                ((App)Application.Current).ExitApp();
                return;
            }
        }
        else
        {
            bool hadLogon = Elevation.TaskExists(out _, out bool logon) && logon;
            if (_vm.IsAdmin)
            {
                if (Elevation.DeleteTask()) { if (hadLogon) SetRunKey(true); }
                else _vm.SetupStatus = "無法移除排程工作。";
            }
            else
            {
                StartSelf("--remove-task", elevate: true);
                _vm.SetupStatus = "已要求移除，請稍候再開啟設定確認。";
            }
        }

        AutoStartBox.IsChecked = IsAutoStartEnabled();
        ElevatedTaskBox.IsChecked = _vm.ElevatedTask;
    }

    private const string PawnIoUrl = "https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe";
    private bool _installing;

    /// <summary>
    /// 從 PawnIO 官方發行頁下載安裝程式，確認數位簽章有效後執行。
    /// 安裝程式會自己跳出 Windows 的權限確認，裝不裝由使用者決定。
    /// </summary>
    private async void InstallPawnIo_Click(object sender, RoutedEventArgs e)
    {
        if (_installing || StoreEdition.IsStore) return;
        _installing = true;
        try
        {
            _vm.SetupStatus = "正在從 PawnIO 官方發行頁下載安裝程式…";
            var dir = Path.Combine(Path.GetTempPath(), "DeskWidget");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "PawnIO_setup.exe");

            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) })
            {
                var bytes = await http.GetByteArrayAsync(PawnIoUrl);
                await File.WriteAllBytesAsync(file, bytes);
            }

            var signer = await Task.Run(() => Elevation.VerifiedSigner(file));
            if (signer == null)
            {
                try { File.Delete(file); } catch { }
                _vm.SetupStatus = "下載的檔案沒有通過數位簽章檢查，已經刪除。請改到 pawnio.eu 手動下載。";
                OpenUrl("https://pawnio.eu");
                return;
            }

            _vm.SetupStatus = $"安裝程式簽署者：{signer}。請在跳出的視窗完成安裝…";
            using var p = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            if (p != null) await p.WaitForExitAsync();

            _vm.RefreshPawnIo();
            if (!_vm.PawnIoDetected)
                _vm.SetupStatus = "還沒有偵測到 PawnIO。如果剛才取消了安裝，可以再按一次。";
            else if (_vm.IsAdmin)
            {
                if (StartSelf("--restart", elevate: false)) ((App)Application.Current).ExitApp();
            }
            else
                _vm.SetupStatus = "PawnIO 已安裝。接著請按「以系統管理員身分重新啟動」。";
        }
        catch (Win32Exception)
        {
            _vm.SetupStatus = "已取消安裝。";
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _vm.SetupStatus = "下載或安裝失敗。請改到 pawnio.eu 手動下載安裝。";
            OpenUrl("https://pawnio.eu");
        }
        finally
        {
            _installing = false;
        }
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private async void SensorReport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _vm.SetupStatus = "正在產生診斷報告…";
            var report = await _vm.SensorReportAsync();
            string reportDir = StoreEdition.SharedFileDir;
            Directory.CreateDirectory(reportDir);
            var file = Path.Combine(reportDir, "感測器診斷.txt");
            await File.WriteAllTextAsync(file, report, System.Text.Encoding.UTF8);
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"") { UseShellExecute = true });
            _vm.SetupStatus = "報告已用記事本開啟，可以把內容貼給開發者。";
        }
        catch (Exception ex)
        {
            App.Log(ex);
            _vm.SetupStatus = "無法產生診斷報告。";
        }
    }

    // ───────── 天氣城市 ─────────

    private async void CitySearch_Click(object sender, RoutedEventArgs e) => await _vm.SearchCityAsync(CityBox.Text);

    private async void CityBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await _vm.SearchCityAsync(CityBox.Text);
    }

    private async void CityResult_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GeoResult g)
        {
            await _vm.ChooseCityAsync(g);
            CityBox.Text = g.Name;
        }
    }

    // ───────── 日曆 ─────────

    private async void CalendarConnect_Click(object sender, RoutedEventArgs e)
    {
        if (await _vm.SetCalendarUrlAsync(CalendarUrlBox.Password)) CalendarUrlBox.Clear();
    }

    private async void CalendarRefresh_Click(object sender, RoutedEventArgs e) => await _vm.RefreshCalendarAsync();

    private void CalendarDisconnect_Click(object sender, RoutedEventArgs e) => _vm.DisconnectCalendar();

    // ───────── 便利貼、提醒 ─────────

    private void AddNote_Click(object sender, RoutedEventArgs e)
    {
        var notes = _vm.Settings.Notes;
        notes.Add(new NoteItem { Color = NoteItem.Palette[notes.Count % NoteItem.Palette.Length] });
    }

    private void NoteColor_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NoteItem n) return;
        int i = Array.IndexOf(NoteItem.Palette, n.Color);
        n.Color = NoteItem.Palette[(i + 1) % NoteItem.Palette.Length];
    }

    private void NoteDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is NoteItem n) _vm.Settings.Notes.Remove(n);
    }

    private void AddReminder()
    {
        if (!_vm.AddReminder(ReminderText.Text, ReminderWhen.Text, ReminderDaily.IsChecked == true)) return;
        ReminderText.Clear();
        ReminderWhen.Clear();
        ReminderDaily.IsChecked = false;
    }

    private void AddReminder_Click(object sender, RoutedEventArgs e) => AddReminder();

    private void Reminder_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) AddReminder();
    }

    private void ReminderDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ReminderItem r) _vm.Settings.Reminders.Remove(r);
    }

    private void ClearNotices_Click(object sender, RoutedEventArgs e) => _vm.Settings.Notices.Clear();
}
