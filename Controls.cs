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
