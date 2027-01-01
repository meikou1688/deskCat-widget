using System.Windows;

namespace DeskWidget;

/// <summary>說明頁：使用方式、改版歷程、標誌與版權宣告。文字內容在 AppInfo.cs。</summary>
public partial class HelpWindow : Window
{
    public HelpWindow(string hotkey)
    {
        InitializeComponent();
        Title = $"{AppInfo.Name} 說明";
        TitleText.Text = AppInfo.Title;
        CopyrightText.Text = AppInfo.Copyright;
        CopyrightText2.Text = AppInfo.Copyright;
        HotkeyHelp.Text = $"按 {hotkey} 可以一鍵隱藏或叫出小工具，也可以點系統匣（畫面右下角）的貓圖示，或按面板右上角的隱藏按鈕。" +
                          "快捷鍵可以在設定裡更改。在系統匣圖示按右鍵可以結束小工具。";
        ChangeList.ItemsSource = AppInfo.Changes;
        ThirdPartyList.ItemsSource = StoreEdition.IsStore
            ? AppInfo.ThirdParties.Where(t => t.Name != "PawnIO").ToArray()
            : AppInfo.ThirdParties;
    }

    private void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
        e.Handled = true;
    }
}
