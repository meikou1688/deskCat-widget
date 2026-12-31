using System.Runtime.InteropServices;
using Windows.Media.Control;

namespace DeskWidget;

public record MediaState(bool HasSession, string Title, string Artist, bool Playing);

/// <summary>音樂控制：用 Windows 的媒體工作階段（和音量鍵旁邊跳出來的那一塊同一個來源），不需要個別播放器的帳號。</summary>
public static class MediaService
{
    private static GlobalSystemMediaTransportControlsSessionManager? _mgr;

    private static async Task<GlobalSystemMediaTransportControlsSession?> SessionAsync()
    {
        _mgr ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        return _mgr.GetCurrentSession();
    }

    public static async Task<MediaState> GetAsync()
    {
        try
        {
            var s = await SessionAsync();
            if (s == null) return new(false, "", "", false);
            var p = await s.TryGetMediaPropertiesAsync();
            bool playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return new(true, p?.Title ?? "", p?.Artist ?? "", playing);
        }
        catch { return new(false, "", "", false); }
    }

    public static async Task ToggleAsync() { try { if (await SessionAsync() is { } s) await s.TryTogglePlayPauseAsync(); } catch { } }
    public static async Task NextAsync() { try { if (await SessionAsync() is { } s) await s.TrySkipNextAsync(); } catch { } }
    public static async Task PreviousAsync() { try { if (await SessionAsync() is { } s) await s.TrySkipPreviousAsync(); } catch { } }

    // ───────── 系統主音量（Core Audio） ─────────

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    }

    private static IAudioEndpointVolume? Endpoint()
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (en.GetDefaultAudioEndpoint(0 /* 播放 */, 1 /* 多媒體 */, out var dev) != 0 || dev == null) return null;
            var iid = typeof(IAudioEndpointVolume).GUID;
            return dev.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var o) == 0 ? o as IAudioEndpointVolume : null;
        }
        catch { return null; }
    }

    /// <summary>目前的系統音量（0–100），沒有播放裝置時回傳 null。</summary>
    public static double? GetVolume()
    {
        try { return Endpoint() is { } e && e.GetMasterVolumeLevelScalar(out float v) == 0 ? Math.Round(v * 100) : null; }
        catch { return null; }
    }

    public static void SetVolume(double percent)
    {
        try
        {
            var none = Guid.Empty;
            Endpoint()?.SetMasterVolumeLevelScalar((float)Math.Clamp(percent / 100, 0, 1), ref none);
        }
        catch { }
    }
}
