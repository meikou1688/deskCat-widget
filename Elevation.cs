using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;

namespace DeskWidget;

/// <summary>
/// 「以後自動用系統管理員身分啟動」：使用者同意一次權限確認後，建立一個以最高權限執行的排程工作，
/// 之後一般啟動時改由這個工作把小工具叫起來，不必每次再按確認。取消勾選就會刪除這個工作。
/// </summary>
public static class Elevation
{
    public const string TaskName = "DeskWidget";

    private static (int Code, string Output) Run(string exe, string args, int timeoutMs = 15000)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return (-1, "");
            var stdout = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return (-1, ""); }
            return (p.ExitCode, stdout.Result);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return (-1, "");
        }
    }

    /// <summary>查詢排程工作。pathMatches 表示它指向的是目前這個執行檔。</summary>
    public static bool TaskExists(out bool pathMatches, out bool hasLogonTrigger)
    {
        pathMatches = hasLogonTrigger = false;
        var (code, xml) = Run("schtasks.exe", $"/Query /TN \"{TaskName}\" /XML");
        if (code != 0) return false;
        var exe = SecurityElement.Escape(Environment.ProcessPath ?? "") ?? "";
        pathMatches = exe.Length > 0 && xml.Contains(exe, StringComparison.OrdinalIgnoreCase);
        hasLogonTrigger = xml.Contains("<LogonTrigger>", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    /// <summary>建立或更新排程工作。需要系統管理員權限。</summary>
    public static bool CreateTask(bool startAtLogon)
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            string sid = id.User?.Value ?? "";
            string user = SecurityElement.Escape(id.Name) ?? "";
            string exe = SecurityElement.Escape(Environment.ProcessPath ?? "") ?? "";
            if (sid.Length == 0 || exe.Length == 0) return false;

            string trigger = startAtLogon
                ? $"<LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger>"
                : "";
            string xml = $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <RegistrationInfo>
                    <Description>桌面小工具：以系統管理員身分啟動，用來讀取 CPU 溫度。在小工具的設定取消勾選即可移除。</Description>
                  </RegistrationInfo>
                  <Triggers>{trigger}</Triggers>
                  <Principals>
                    <Principal id="Author">
                      <UserId>{sid}</UserId>
                      <LogonType>InteractiveToken</LogonType>
                      <RunLevel>HighestAvailable</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <AllowHardTerminate>true</AllowHardTerminate>
                    <StartWhenAvailable>false</StartWhenAvailable>
                    <AllowStartOnDemand>true</AllowStartOnDemand>
                    <Enabled>true</Enabled>
                    <Hidden>false</Hidden>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <Priority>5</Priority>
                  </Settings>
                  <Actions Context="Author">
                    <Exec>
                      <Command>{exe}</Command>
                      <Arguments>--from-task</Arguments>
                    </Exec>
                  </Actions>
                </Task>
                """;

            Directory.CreateDirectory(SettingsStore.Dir);
            var file = Path.Combine(SettingsStore.Dir, "task.xml");
            File.WriteAllText(file, xml, Encoding.Unicode);
            var (code, _) = Run("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{file}\" /F");
            try { File.Delete(file); } catch { }
            return code == 0;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return false;
        }
    }

    public static bool DeleteTask() => Run("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F").Code == 0;

    public static bool RunTask() => Run("schtasks.exe", $"/Run /TN \"{TaskName}\"").Code == 0;

    // ───────── 驗證下載的安裝程式簽章 ─────────

    /// <summary>檔案有有效的數位簽章時回傳簽署者名稱，否則回傳 null。</summary>
    public static string? VerifiedSigner(string path)
    {
        IntPtr pFile = IntPtr.Zero;
        try
        {
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = path,
            };
            pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, pFile, false);

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,      // WTD_UI_NONE
                fdwRevocationChecks = 0,
                dwUnionChoice = 1,   // WTD_CHOICE_FILE
                pFile = pFile,
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            if (WinVerifyTrust(IntPtr.Zero, ref action, ref data) != 0) return null;

#pragma warning disable SYSLIB0057
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            var name = cert.GetNameInfo(X509NameType.SimpleName, false);
            return string.IsNullOrWhiteSpace(name) ? cert.Subject : name;
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return null;
        }
        finally
        {
            if (pFile != IntPtr.Zero)
            {
                Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
                Marshal.FreeHGlobal(pFile);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContextFlags;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);
}
