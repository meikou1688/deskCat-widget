using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace DeskWidget;

public partial class App : Application
{
    private const string MutexName = @"Local\DeskWidget.SingleInstance";
    private const string SignalName = @"Local\DeskWidget.Show";

    private Mutex? _mutex;
    private bool _ownsMutex;
    private EventWaitHandle? _showSignal;
    private WinForms.NotifyIcon? _tray;
    private MainWindow? _window;
    private MainViewModel? _vm;
    private CatToast? _toast;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            args.Handled = true;
        };

        bool restart = e.Args.Contains("--restart");
        bool admin = SensorService.IsAdministrator;

        // 由設定頁以系統管理員身分叫起來，只為了移除排程工作
        if (e.Args.Contains("--remove-task"))
        {
            if (admin && !StoreEdition.IsStore) Elevation.DeleteTask();
            Shutdown();
            return;
        }

        // 已經有一個在執行：叫它顯示出來，自己結束
        if (!restart && SignalExisting())
        {
            Shutdown();
            return;
        }

        // 使用者同意過「自動用系統管理員身分啟動」：把啟動交給排程工作
        if (StoreEdition.IsStore) { }
        else if (e.Args.Contains("--install-task") && admin)
        {
            bool atLogon = DeskWidget.MainWindow.RunKeyExists();
            if (Elevation.CreateTask(atLogon) && atLogon) DeskWidget.MainWindow.SetRunKey(false);
        }
        else if (!admin && !restart && !e.Args.Contains("--from-task") &&
                 Elevation.TaskExists(out bool matches, out _) && matches && Elevation.RunTask())
        {
            Shutdown();
            return;
        }

        try
        {
            _mutex = new Mutex(false, MutexName);
            try { _ownsMutex = _mutex.WaitOne(restart ? 8000 : 0); }
            catch (AbandonedMutexException) { _ownsMutex = true; }
        }
        catch
        {
            _ownsMutex = false;
        }

        if (!_ownsMutex)
        {
            SignalExisting();
            Shutdown();
            return;
        }

        try
        {
            // 讓一般權限的第二次啟動也能通知以系統管理員身分執行的這一個
            var security = new EventWaitHandleSecurity();
            security.AddAccessRule(new EventWaitHandleAccessRule(
                new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                EventWaitHandleRights.Synchronize | EventWaitHandleRights.Modify, AccessControlType.Allow));
            _showSignal = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, SignalName, out _, security);
            var signal = _showSignal;
            new Thread(() =>
            {
                try
                {
                    while (signal.WaitOne())
                    {
                        if (_exiting) break;
                        Dispatcher.BeginInvoke(() => _window?.ShowWidget());
                    }
                }
                catch { }
            }) { IsBackground = true }.Start();
        }
        catch (Exception ex)
        {
            Log(ex);
        }

        _vm = new MainViewModel(SettingsStore.Load());
        _window = new MainWindow(_vm);
        _vm.Notify += ShowToast;
        CreateTray();
        _window.Show();
        _vm.Start();
    }

    private static bool SignalExisting()
    {
        try
        {
            using var ev = EventWaitHandleAcl.OpenExisting(SignalName,
                EventWaitHandleRights.Synchronize | EventWaitHandleRights.Modify);
            return ev.Set();
        }
        catch
        {
            return false;
        }
    }

    private void CreateTray()
    {
        try
        {
            System.Drawing.Icon icon;
            var res = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            using (var stream = res.Stream) icon = new System.Drawing.Icon(stream, 32, 32);

            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("顯示／隱藏", null, (_, _) => _window?.Toggle());
            menu.Items.Add("設定", null, (_, _) => _window?.OpenSettings());
            menu.Items.Add("說明", null, (_, _) => _window?.ShowHelp());
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("結束", null, (_, _) => ExitApp());

            _tray = new WinForms.NotifyIcon
            {
                Icon = icon,
                Text = AppInfo.Name,
                Visible = true,
                ContextMenuStrip = menu,
            };
            _tray.MouseClick += (_, args) =>
            {
                if (args.Button == WinForms.MouseButtons.Left) _window?.Toggle();
            };
        }
        catch (Exception ex)
        {
            Log(ex);
        }
    }

    private void ShowToast(string title, string message)
    {
        try
        {
            // 小工具顯示中時，由面板上的貓和泡泡告知；隱藏時改在畫面右下角冒出來
            if (_window?.IsVisible != true && _vm != null)
            {
                _toast ??= new CatToast(_vm);
                _toast.Popup();
            }
            if (_vm?.Settings.Sound == true) System.Media.SystemSounds.Asterisk.Play();
        }
        catch (Exception ex)
        {
            Log(ex);
        }
    }

    /// <summary>小工具重新顯示時，右下角的通知就不需要了（泡泡會留在面板上）。</summary>
    public void HideToast()
    {
        try { _toast?.Hide(); } catch { }
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try { _vm?.Shutdown(); } catch { }
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        try { _toast?.Close(); } catch { }
        if (_window != null)
        {
            _window.AllowClose = true;
            _window.Close();
        }
        try { if (_ownsMutex) _mutex?.ReleaseMutex(); } catch { }
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        try { _vm?.Shutdown(); } catch { }
        base.OnSessionEnding(e);
    }

    internal static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Dir);
            File.AppendAllText(Path.Combine(SettingsStore.Dir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }
}
