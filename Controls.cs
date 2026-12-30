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
