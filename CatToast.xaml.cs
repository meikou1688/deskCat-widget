using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;

namespace DeskWidget;

/// <summary>小工具隱藏時的三花貓通知：在畫面右下角用對話泡泡說出通知內容。</summary>
public partial class CatToast : Window
{
    private readonly MainViewModel _vm;

    public CatToast(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        SizeChanged += (_, _) => Place();
        vm.PropertyChanged += OnVmChanged;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.BubbleVisible) && !_vm.BubbleVisible && IsVisible) Hide();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // 不搶焦點，也不出現在 Alt+Tab
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
            NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE) |
            NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);
    }

    public void Popup()
    {
        if (!IsVisible) Show();
        UpdateLayout();
        Place();
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 8;
        Top = area.Bottom - ActualHeight - 8;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => _vm.DismissBubble();
    private void Snooze_Click(object sender, RoutedEventArgs e) => _vm.SnoozeBubble();
}
