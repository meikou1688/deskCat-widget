using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace DeskWidget;

/// <summary>一次取樣的結果。null 代表「讀不到」，介面上要明確顯示無法取得，不可以用假數值。</summary>
public record SensorSnapshot(
    float? CpuLoad, float? CpuTemp, string? CpuName, string? CpuTempSource,
    float? GpuLoad, float? GpuTemp, string? GpuName,
    float? MemLoad, double? MemUsedGb, double? MemTotalGb, float? MemTemp,
    string? Error);

/// <summary>
/// 硬體讀數。主要來源是 LibreHardwareMonitor；CPU、GPU、記憶體分開啟動，其中一類失敗不會拖累其他類。
/// 備援：NVIDIA 顯示卡用驅動程式內附的 nvidia-smi；CPU 溫度可讀取正在執行的
/// LibreHardwareMonitor／OpenHardwareMonitor（WMI）或 Core Temp（共用記憶體）。
/// </summary>
public sealed class SensorService : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly List<string> _errors = new();
    private Computer? _cpu, _gpu, _mem;
    private ulong _lastIdle, _lastKernel, _lastUser;
    private bool _hasLastTimes;
    private int _tick;
    private (float? Load, float? Temp, string? Name) _smi;
    private DateTime _wmiRetryAt = DateTime.MinValue;
    private volatile TaskCompletionSource<string>? _reportRequest;

    public event Action<SensorSnapshot>? Updated;

    public static bool IsAdministrator
    {
        get
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    /// <summary>是否偵測得到 PawnIO 驅動程式（LibreHardwareMonitor 讀 CPU 溫度需要它）。</summary>
    public static bool IsPawnIoInstalled
    {
        get
        {
            try
            {
                using var svc = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
                if (svc != null) return true;
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var un = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
                    if (un != null) return true;
                }
            }
            catch { }
            return false;
        }
    }

    public void Start()
    {
        Task.Run(async () =>
        {
            _cpu = Open("CPU", c => c.IsCpuEnabled = true);
            _gpu = Open("GPU", c => c.IsGpuEnabled = true);
            _mem = Open("記憶體", c => c.IsMemoryEnabled = true);

            while (!_cts.IsCancellationRequested)
            {
                SensorSnapshot snap;
                try { snap = Sample(); }
                catch (Exception ex)
                {
                    snap = new SensorSnapshot(null, null, null, null, null, null, null, null, null, null, null, ex.Message);
                }

                try { Updated?.Invoke(snap); } catch { }

                var req = _reportRequest;
                if (req != null)
                {
                    _reportRequest = null;
                    try { req.TrySetResult(BuildReport(snap)); }
                    catch (Exception ex) { req.TrySetResult("診斷失敗：" + ex); }
                }

                try { await Task.Delay(2000, _cts.Token); } catch { break; }
            }

            foreach (var c in new[] { _cpu, _gpu, _mem })
                try { c?.Close(); } catch { }
        });
    }

    private Computer? Open(string label, Action<Computer> configure)
    {
        try
        {
            var c = new Computer();
            configure(c);
            c.Open();
            return c;
        }
        catch (Exception ex)
        {
            _errors.Add($"{label} 感測器無法啟動：{ex.GetType().Name} {ex.Message}");
            App.Log(ex);
            return null;
        }
    }

    private IEnumerable<IHardware> AllHardware()
    {
        foreach (var c in new[] { _cpu, _gpu, _mem })
        {
            if (c == null) continue;
            foreach (var hw in c.Hardware) yield return hw;
        }
    }

    private SensorSnapshot Sample()
    {
        _tick++;
        float? cpuLoad = null, cpuTemp = null, gpuLoad = null, gpuTemp = null, memTemp = null;
        string? cpuName = null, gpuName = null, cpuSource = null;
        int gpuRank = -1;

        foreach (var hw in AllHardware())
        {
            try { UpdateTree(hw); } catch { continue; }

            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    cpuName ??= hw.Name;
                    cpuLoad ??= Find(hw, SensorType.Load, "CPU Total");
                    cpuTemp ??= PickCpuTemp(hw);
                    break;

                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                case HardwareType.GpuIntel:
                {
                    // 獨立顯示卡優先於內建顯示；有溫度讀數的優先
                    var t = Find(hw, SensorType.Temperature, "GPU Core") ?? MaxOf(hw, SensorType.Temperature);
                    var l = Find(hw, SensorType.Load, "GPU Core") ?? Find(hw, SensorType.Load, "D3D 3D");
                    int rank = (hw.HardwareType == HardwareType.GpuIntel ? 0 : 2) + (t.HasValue ? 1 : 0);
                    if (rank > gpuRank)
                    {
                        gpuRank = rank;
                        gpuName = hw.Name;
                        gpuTemp = t;
                        gpuLoad = l;
                    }
                    break;
                }

                case HardwareType.Memory:
                {
                    var t = MaxOf(hw, SensorType.Temperature);
                    if (t.HasValue && (!memTemp.HasValue || t > memTemp)) memTemp = t;
                    break;
                }
            }
        }

        if (cpuTemp.HasValue) cpuSource = "直接讀取";

        // 備援一：NVIDIA 驅動程式內附的 nvidia-smi，不需要系統管理員權限
        if (!gpuTemp.HasValue || !gpuLoad.HasValue)
        {
            if (_tick % 2 == 1) _smi = QueryNvidiaSmi(out _);
            gpuTemp ??= _smi.Temp;
            gpuLoad ??= _smi.Load;
            gpuName ??= _smi.Name;
        }

        // 備援二：讀取其他正在執行的監控軟體，數值由它們負責
        if (!cpuTemp.HasValue)
        {
            var ext = ExternalCpuTemp();
            if (ext.Temp.HasValue)
            {
                cpuTemp = ext.Temp;
                cpuSource = ext.Source;
            }
        }

        cpuLoad ??= CpuLoadFallback();

        float? memLoad = null;
        double? usedGb = null, totalGb = null;
        var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref ms) && ms.ullTotalPhys > 0)
        {
            const double gb = 1024.0 * 1024 * 1024;
            totalGb = ms.ullTotalPhys / gb;
            usedGb = (ms.ullTotalPhys - ms.ullAvailPhys) / gb;
            memLoad = (float)(usedGb.Value / totalGb.Value * 100);
        }

        return new SensorSnapshot(cpuLoad, cpuTemp, cpuName, cpuSource, gpuLoad, gpuTemp, gpuName,
            memLoad, usedGb, totalGb, memTemp, _errors.Count > 0 ? string.Join("\n", _errors) : null);
    }

    private static void UpdateTree(IHardware hw)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware) UpdateTree(sub);
    }

    private static IEnumerable<ISensor> AllSensors(IHardware hw)
    {
        foreach (var s in hw.Sensors) yield return s;
        foreach (var sub in hw.SubHardware)
            foreach (var s in AllSensors(sub)) yield return s;
    }

    private static bool ValidTemp(float? v) => v is > 0 and < 150;

    private static float? Find(IHardware hw, SensorType type, string name)
    {
        foreach (var s in AllSensors(hw))
        {
            if (s.SensorType != type || !s.Value.HasValue) continue;
            if (!string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (type == SensorType.Temperature && !ValidTemp(s.Value)) continue;
            return s.Value;
        }
        return null;
    }

    /// <summary>
    /// 不是「目前溫度」的溫度類項目：記憶體模組會把高溫上限、臨界上限、下限、解析度也列成溫度感測器，
    /// CPU 則有「距離 TjMax」。這些都不能拿來當溫度顯示或警示。
    /// </summary>
    private static bool NotActualTemp(string name)
    {
        foreach (var word in new[] { "Limit", "Critical", "Resolution", "Threshold", "Distance", "High", "Low", "Max Temp", "TjMax", "Warning" })
            if (name.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static float? MaxOf(IHardware hw, SensorType type)
    {
        float? max = null;
        foreach (var s in AllSensors(hw))
        {
            if (s.SensorType != type || !s.Value.HasValue) continue;
            if (type == SensorType.Temperature && !ValidTemp(s.Value)) continue;
            if (type == SensorType.Temperature && NotActualTemp(s.Name)) continue;
            if (!max.HasValue || s.Value > max) max = s.Value;
        }
        return max;
    }

    private static readonly string[] CpuTempNames = { "CPU Package", "Core (Tctl/Tdie)", "Core Average", "Core Max" };

    private static float? PickCpuTemp(IHardware hw)
    {
        foreach (var name in CpuTempNames)
        {
            var v = Find(hw, SensorType.Temperature, name);
            if (v.HasValue) return v;
        }

        // 其他命名的機種：取核心溫度的最大值，排除「距離 TjMax」這類不是溫度本身的讀數
        float? max = null;
        foreach (var s in AllSensors(hw))
        {
            if (s.SensorType != SensorType.Temperature || !ValidTemp(s.Value)) continue;
            if (NotActualTemp(s.Name)) continue;
            if (!max.HasValue || s.Value > max) max = s.Value;
        }
        return max;
    }

    // ───────── 備援來源 ─────────

    private static (float? Load, float? Temp, string? Name) QueryNvidiaSmi(out string raw)
    {
        raw = "";
        try
        {
            var exe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (!File.Exists(exe)) { raw = "找不到 nvidia-smi.exe"; return default; }

            var psi = new ProcessStartInfo(exe,
                "--query-gpu=utilization.gpu,temperature.gpu,name --format=csv,noheader,nounits")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return default;
            raw = p.StandardOutput.ReadToEnd().Trim();
            if (!p.WaitForExit(3000)) { try { p.Kill(); } catch { } return default; }

            var first = raw.Split('\n')[0].Split(',');
            if (first.Length < 3) return default;
            float? load = float.TryParse(first[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var l) ? l : null;
            float? temp = float.TryParse(first[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && ValidTemp(t) ? t : null;
            return (load, temp, first[2].Trim());
        }
        catch (Exception ex)
        {
            raw = ex.Message;
            return default;
        }
    }

    private (float? Temp, string? Source) ExternalCpuTemp()
    {
        var core = CoreTempShared();
        if (core.HasValue) return (core, "Core Temp");

        if (DateTime.Now >= _wmiRetryAt)
        {
            foreach (var (ns, label) in new[]
                     {
                         (@"root\LibreHardwareMonitor", "LibreHardwareMonitor"),
                         (@"root\OpenHardwareMonitor", "OpenHardwareMonitor"),
                     })
            {
                var t = WmiCpuTemp(ns);
                if (t.HasValue) return (t, label);
            }
            // 沒有可用的來源時，不必每兩秒查一次
            _wmiRetryAt = DateTime.Now.AddSeconds(30);
        }
        return (null, null);
    }

    private static float? WmiCpuTemp(string ns)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(ns,
                "SELECT Name, Value, Identifier FROM Sensor WHERE SensorType='Temperature'");
            float? best = null, max = null;
            int bestRank = int.MaxValue;
            foreach (ManagementBaseObject o in searcher.Get())
            {
                var id = o["Identifier"] as string ?? "";
                if (!id.Contains("cpu", StringComparison.OrdinalIgnoreCase)) continue;
                var name = o["Name"] as string ?? "";
                float v = Convert.ToSingle(o["Value"], CultureInfo.InvariantCulture);
                if (!ValidTemp(v) || name.Contains("Distance", StringComparison.OrdinalIgnoreCase)) continue;
                int rank = Array.FindIndex(CpuTempNames, n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (rank >= 0 && rank < bestRank) { bestRank = rank; best = v; }
                if (!max.HasValue || v > max) max = v;
            }
            return best ?? max;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Core Temp 的共用記憶體（CoreTempMappingObject）。取各核心的最高溫。</summary>
    private static float? CoreTempShared()
    {
        try
        {
            using var mmf = MemoryMappedFile.OpenExisting("CoreTempMappingObject", MemoryMappedFileRights.Read);
            using var view = mmf.CreateViewAccessor(0, 2688, MemoryMappedFileAccess.Read);
            uint cores = view.ReadUInt32(1536), cpus = view.ReadUInt32(1540);
            int count = (int)Math.Min(cores * Math.Max(cpus, 1), 256);
            bool fahrenheit = view.ReadByte(2684) != 0, delta = view.ReadByte(2685) != 0;
            float? max = null;
            for (int i = 0; i < count; i++)
            {
                float t = view.ReadSingle(1544 + i * 4);
                if (delta) t = view.ReadUInt32(1024 + (i / Math.Max((int)cores, 1)) * 4) - t;
                if (fahrenheit) t = (t - 32) * 5 / 9;
                if (ValidTemp(t) && (!max.HasValue || t > max)) max = t;
            }
            return max;
        }
        catch
        {
            return null; // Core Temp 沒有在執行
        }
    }

    private float? CpuLoadFallback()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        ulong i = ToUlong(idle), k = ToUlong(kernel), u = ToUlong(user);
        float? result = null;
        if (_hasLastTimes)
        {
            ulong di = i - _lastIdle, dk = k - _lastKernel, du = u - _lastUser;
            ulong total = dk + du; // kernel 時間已經包含 idle
            if (total > 0) result = (float)((total - di) * 100.0 / total);
        }
        _lastIdle = i; _lastKernel = k; _lastUser = u; _hasLastTimes = true;
        return result;
    }

    // ───────── 診斷報告 ─────────

    /// <summary>請取樣執行緒在下一輪產生診斷報告（列出找到的所有硬體與感測器）。</summary>
    public Task<string> RequestReportAsync()
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _reportRequest = tcs;
        return tcs.Task;
    }

    private string BuildReport(SensorSnapshot snap)
    {
        var sb = new StringBuilder();
        sb.AppendLine("桌面小工具 感測器診斷");
        sb.AppendLine($"時間：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"版本：{typeof(SensorService).Assembly.GetName().Version}");
        sb.AppendLine($"Windows：{Environment.OSVersion.Version}");
        sb.AppendLine($"系統管理員身分：{(IsAdministrator ? "是" : "否")}");
        sb.AppendLine($"偵測到 PawnIO 驅動程式：{(IsPawnIoInstalled ? "是" : "否")}");
        sb.AppendLine();
        sb.AppendLine($"目前顯示 CPU {snap.CpuLoad:0}% / {Show(snap.CpuTemp)}（來源：{snap.CpuTempSource ?? "無"}）");
        sb.AppendLine($"目前顯示 GPU {snap.GpuLoad:0}% / {Show(snap.GpuTemp)}（{snap.GpuName ?? "無"}）");
        sb.AppendLine($"目前顯示 記憶體 {snap.MemLoad:0}% / {Show(snap.MemTemp)}");
        sb.AppendLine();

        sb.AppendLine("啟動錯誤：" + (_errors.Count == 0 ? "無" : ""));
        foreach (var e in _errors) sb.AppendLine("  " + e);
        sb.AppendLine();

        sb.AppendLine("LibreHardwareMonitor 找到的硬體與感測器：");
        int n = 0;
        foreach (var hw in AllHardware())
        {
            n++;
            Dump(sb, hw, "  ");
        }
        if (n == 0) sb.AppendLine("  （沒有找到任何硬體）");
        sb.AppendLine();

        QueryNvidiaSmi(out var smiRaw);
        sb.AppendLine("nvidia-smi：" + (smiRaw.Length > 0 ? smiRaw : "（沒有輸出）"));
        sb.AppendLine("Core Temp 共用記憶體：" + Show(CoreTempShared()));
        sb.AppendLine("WMI root\\LibreHardwareMonitor：" + Show(WmiCpuTemp(@"root\LibreHardwareMonitor")));
        sb.AppendLine("WMI root\\OpenHardwareMonitor：" + Show(WmiCpuTemp(@"root\OpenHardwareMonitor")));
        return sb.ToString();
    }

    private static string Show(float? t) => t.HasValue ? $"{t:0.#}°C" : "讀不到";

    private static void Dump(StringBuilder sb, IHardware hw, string indent)
    {
        sb.AppendLine($"{indent}[{hw.HardwareType}] {hw.Name}");
        foreach (var s in hw.Sensors)
            sb.AppendLine($"{indent}  {s.SensorType,-12} {s.Name,-28} {(s.Value.HasValue ? s.Value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "(無數值)")}");
        foreach (var sub in hw.SubHardware) Dump(sb, sub, indent + "  ");
    }

    private static ulong ToUlong(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    public void Dispose() => _cts.Cancel();

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile,
            ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
}
