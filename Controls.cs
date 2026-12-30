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

    // 眨眼：平常的表情每隔幾秒快速換成半閉、閉眼、半閉的圖。圖檔（top_2、top_3）沒有放就不眨
    private static readonly ImageSource?[] BlinkFrames = { Load("top_2.png"), Load("top_3.png") };
    private static readonly Random Rng = new();
    private readonly System.Windows.Threading.DispatcherTimer _timer = new();
    private Image? _img;
    private int _step;

    public CatMascot()
    {
        _timer.Tick += (_, _) => Step();
        Loaded += (_, _) => { if (BlinkFrames[0] != null && BlinkFrames[1] != null) Wait(); };
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, _) => { if (!IsVisible) _timer.Stop(); else if (IsLoaded && BlinkFrames[1] != null) Wait(); };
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
        _step = 0;
        _img?.ClearValue(Image.SourceProperty);   // 回到樣板依表情決定的圖
        _timer.Interval = TimeSpan.FromSeconds(2.5 + Rng.NextDouble() * 4);
        _timer.Start();
    }

    private void Step()
    {
        if (_img == null || Mood != "calm") { Wait(); return; }
        _step++;
        if (_step > 3) { Wait(); return; }
        _img.Source = _step == 2 ? BlinkFrames[1] : BlinkFrames[0];
        _timer.Interval = TimeSpan.FromMilliseconds(_step == 2 ? 90 : 60);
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
