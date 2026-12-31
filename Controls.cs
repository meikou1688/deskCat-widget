using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace DeskWidget;

/// <summary>三花貓吉祥物「飯糰」。Mood：calm（平常）、alert（提醒）、hot（過熱）、sleep（睡覺）。造型在 App.xaml。</summary>
public class CatMascot : Control
{
    public static readonly DependencyProperty MoodProperty = DependencyProperty.Register(
        nameof(Mood), typeof(string), typeof(CatMascot), new PropertyMetadata("calm"));

    public string Mood { get => (string)GetValue(MoodProperty); set => SetValue(MoodProperty, value); }

    // 平常的表情每隔幾秒眨一次眼，偶爾擺一下尾巴。圖檔（top_2 到 top_6）沒有放就不動
    private static readonly ImageSource?[] Frames = { null, null, Load("top_2.png"), Load("top_3.png"), Load("top_4.png"), Load("top_5.png"), Load("top_6.png") };
    private static readonly int[] Blink = { 2, 3, 2 };
    private static readonly int[] Tail = { 4, 5, 4, 1, 6, 1, 4, 5, 4 };
    private static readonly Random Rng = new();
    private readonly System.Windows.Threading.DispatcherTimer _timer = new();
    private Image? _img;
    private int[] _seq = Blink;
    private int _step;

    private static bool CanAnimate => Frames[2] != null && Frames[3] != null;

    public CatMascot()
    {
        _timer.Tick += (_, _) => Step();
        Loaded += (_, _) => { if (CanAnimate) Wait(); };
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _timer.Stop(); else if (IsLoaded && CanAnimate) Wait(); };
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _img = GetTemplateChild("img") as Image;
    }

    private static ImageSource? Load(string file)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("Assets/cat/" + file, UriKind.Relative));
            if (info == null) return null;
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.StreamSource = info.Stream;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private void Wait()
    {
        _step = -1;
        _img?.ClearValue(Image.SourceProperty);   // 回到樣板依表情決定的圖
        _timer.Interval = TimeSpan.FromSeconds(2.5 + Rng.NextDouble() * 4);
        _timer.Start();
    }

    private void Step()
    {
        if (_img == null || Mood != "calm") { Wait(); return; }
        if (_step < 0) _seq = Frames[4] != null && Frames[5] != null && Frames[6] != null && Rng.Next(4) == 0 ? Tail : Blink;
        _step++;
        if (_step >= _seq.Length) { Wait(); return; }
        if (Frames[_seq[_step]] is { } frame) _img.Source = frame;
        else _img.ClearValue(Image.SourceProperty);
        _timer.Interval = TimeSpan.FromMilliseconds(_seq == Blink ? (_seq[_step] == 3 ? 100 : 60) : 140);
    }
}

/// <summary>把 "#RRGGBB" 字串轉成筆刷。</summary>
public class HexBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            if (value is string s && ColorConverter.ConvertFromString(s) is Color c)
            {
                var b = new SolidColorBrush(c);
                b.Freeze();
                return b;
            }
        }
        catch { }
        return Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>
/// 卡片的排版：平常由上往下排成一欄；Split 為 true 時分成左右兩欄，
/// 標了 Right 的卡片（天氣、系統監控）留在右欄，其餘（設定、便利貼、行程、提醒、通知）排到左欄。
/// </summary>
public class ColumnsPanel : System.Windows.Controls.Panel
{
    public static readonly System.Windows.DependencyProperty SplitProperty = System.Windows.DependencyProperty.Register(
        nameof(Split), typeof(bool), typeof(ColumnsPanel),
        new System.Windows.FrameworkPropertyMetadata(false, System.Windows.FrameworkPropertyMetadataOptions.AffectsMeasure));
    public bool Split { get => (bool)GetValue(SplitProperty); set => SetValue(SplitProperty, value); }

    public static readonly System.Windows.DependencyProperty RightProperty = System.Windows.DependencyProperty.RegisterAttached(
        "Right", typeof(bool), typeof(ColumnsPanel),
        new System.Windows.FrameworkPropertyMetadata(false, System.Windows.FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static bool GetRight(System.Windows.UIElement e) => (bool)e.GetValue(RightProperty);
    public static void SetRight(System.Windows.UIElement e, bool v) => e.SetValue(RightProperty, v);

    /// <summary>兩欄之間的間距。</summary>
    public double Gap { get; set; } = 14;

    private bool TwoColumns(double width) => Split && !double.IsInfinity(width) && width > Gap * 4;

    /// <summary>每個區塊目前在哪一欄（true 是右欄）。記下來是為了內容小幅變動時不要讓區塊左右跳來跳去。</summary>
    private readonly Dictionary<System.Windows.UIElement, bool> _side = new();
    /// <summary>重新分配要比現在的配置至少少這麼多高度差才換，避免在邊界來回切換。</summary>
    private const double Hysteresis = 70;

    /// <summary>
    /// 依各區塊的高度分配到左右兩欄，讓兩欄的總高度接近：
    /// 標了 Right 的（天氣、系統監控）固定在右欄當起點，其餘照原本的順序，逐一放進目前比較矮的那一欄。
    /// </summary>
    private void Assign()
    {
        var visible = new List<System.Windows.UIElement>();
        foreach (System.Windows.UIElement c in InternalChildren)
            if (c.Visibility != System.Windows.Visibility.Collapsed && c.DesiredSize.Height > 0) visible.Add(c);

        double fixedRight = 0;
        foreach (var c in visible) if (GetRight(c)) fixedRight += c.DesiredSize.Height;

        var fresh = new Dictionary<System.Windows.UIElement, bool>();
        double l = 0, r = fixedRight;
        foreach (var c in visible)
        {
            if (GetRight(c)) { fresh[c] = true; continue; }
            bool right = r < l;
            fresh[c] = right;
            if (right) r += c.DesiredSize.Height; else l += c.DesiredSize.Height;
        }
        double freshGap = System.Math.Abs(l - r);

        // 現在的配置還算平均就維持原樣
        bool keep = visible.Count > 0 && visible.TrueForAll(c => _side.ContainsKey(c));
        if (keep)
        {
            double ol = 0, or = 0;
            foreach (var c in visible) { if (_side[c] || GetRight(c)) or += c.DesiredSize.Height; else ol += c.DesiredSize.Height; }
            keep = System.Math.Abs(ol - or) - freshGap < Hysteresis;
        }
        if (keep)
        {
            foreach (var c in visible) if (GetRight(c)) _side[c] = true;
            return;
        }
        _side.Clear();
        foreach (var kv in fresh) _side[kv.Key] = kv.Value;
    }

    private bool OnRight(System.Windows.UIElement c) => _side.TryGetValue(c, out bool right) ? right : GetRight(c);

    protected override System.Windows.Size MeasureOverride(System.Windows.Size available)
    {
        bool two = TwoColumns(available.Width);
        double colW = two ? (available.Width - Gap) / 2 : available.Width;
        double widest = 0, total = 0;
        foreach (System.Windows.UIElement child in InternalChildren)
        {
            child.Measure(new System.Windows.Size(colW, double.PositiveInfinity));
            widest = System.Math.Max(widest, child.DesiredSize.Width);
            total += child.DesiredSize.Height;
        }
        double height = total;
        if (two)
        {
            Assign();
            double left = 0, right = 0;
            foreach (System.Windows.UIElement child in InternalChildren)
                if (OnRight(child)) right += child.DesiredSize.Height; else left += child.DesiredSize.Height;
            height = System.Math.Max(left, right);
        }
        else _side.Clear();
        double w = double.IsInfinity(available.Width) ? widest : available.Width;
        return new System.Windows.Size(w, height);
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size final)
    {
        bool two = TwoColumns(final.Width);
        double colW = two ? (final.Width - Gap) / 2 : final.Width;
        double left = 0, right = 0;
        foreach (System.Windows.UIElement child in InternalChildren)
        {
            double h = child.DesiredSize.Height;
            if (two && OnRight(child)) { child.Arrange(new System.Windows.Rect(colW + Gap, right, colW, h)); right += h; }
            else { child.Arrange(new System.Windows.Rect(0, left, colW, h)); left += h; }
        }
        return final;
    }
}
