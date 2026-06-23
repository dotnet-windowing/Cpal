using System.Runtime.InteropServices;

namespace Cpal.Backends.Alsa;

internal enum PcmStream
{
    Playback = 0,
    Capture = 1,
}

internal enum PcmAccess
{
    RwInterleaved = 3,
}

internal enum PcmState
{
    Open = 0,
    Setup = 1,
    Prepared = 2,
    Running = 3,
    XRun = 4,
    Draining = 5,
    Paused = 6,
    Suspended = 7,
    Disconnected = 8,
}

internal enum PcmFormat
{
    S8 = 0,
    U8 = 1,
    S16Le = 2,
    S16Be = 3,
    U16Le = 4,
    U16Be = 5,
    S24Le = 6,
    S24Be = 7,
    U24Le = 8,
    U24Be = 9,
    S32Le = 10,
    S32Be = 11,
    U32Le = 12,
    U32Be = 13,
    FloatLe = 14,
    FloatBe = 15,
    Float64Le = 16,
    Float64Be = 17,
    DsdU8 = 48,
    DsdU16Le = 49,
    DsdU32Le = 50,
    DsdU16Be = 51,
    DsdU32Be = 52,
}

internal enum PcmTimestampMode
{
    None = 0,
    Enable = 1,
}

internal enum PcmTimestampType
{
    GetTimeOfDay = 0,
    Monotonic = 1,
    MonotonicRaw = 2,
}

internal enum PcmAudioTimestampType
{
    Compat = 0,
    Default = 1,
    Link = 2,
    LinkAbsolute = 3,
    LinkEstimated = 4,
    LinkSynchronized = 5,
}

[StructLayout(LayoutKind.Sequential)]
internal struct AlsaTimespec
{
    public nint Sec;
    public nint Nsec;

    public bool IsZero => Sec == 0 && Nsec == 0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PcmAudioTimestampConfig
{
    public uint Packed;

    public PcmAudioTimestampConfig(PcmAudioTimestampType type, bool reportDelay)
    {
        Packed = (uint)type | (reportDelay ? 1u << 4 : 0u);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct PollFd
{
    public int Fd;
    public short Events;
    public short Revents;
}

internal static class AlsaNative
{
    public const short PollIn = 0x0001;
    public const short PollOut = 0x0004;
    public const short PollErr = 0x0008;
    public const short PollHup = 0x0010;
    public const short PollNval = 0x0020;

    public const int EIntr = 4;
    public const int EAgain = 11;
    public const int ENoEnt = 2;
    public const int ENoDev = 19;
    public const int EBusy = 16;
    public const int EPerm = 1;
    public const int EAccess = 13;
    public const int EInVal = 22;
    public const int ENoSys = 38;
    public const int EPipe = 32;
    public const int EStrPipe = 86;
    public const int EBadFd = 77;
    public const int ENotSupp = 524;
    public const int SndPcmNonBlock = 0x00000001;

    private const string AlsaLibrary = "libasound.so.2";
    private const string LibCLibrary = "libc";

    public static string StrError(int error)
    {
        var message = snd_strerror(error);
        return message == 0 ? $"ALSA error {error}" : Marshal.PtrToStringAnsi(message) ?? $"ALSA error {error}";
    }

    public static CpalException Error(int result, ErrorKind fallback, string message)
    {
        var errno = result < 0 ? -result : result;
        var kind = MapError(errno, fallback);
        return new CpalException(kind, $"{message} {StrError(result)}");
    }

    public static void ThrowIfFailed(int result, ErrorKind fallback, string message)
    {
        if (result < 0)
        {
            throw Error(result, fallback, message);
        }
    }

    public static ErrorKind MapError(int errno, ErrorKind fallback)
    {
        return errno switch
        {
            ENoDev or ENoEnt or ENotSupp => ErrorKind.DeviceNotAvailable,
            EPerm or EAccess => ErrorKind.PermissionDenied,
            EBusy or EAgain => ErrorKind.DeviceBusy,
            EInVal => ErrorKind.UnsupportedConfig,
            ENoSys => ErrorKind.UnsupportedOperation,
            EPipe or EStrPipe => ErrorKind.Xrun,
            EBadFd => ErrorKind.StreamInvalidated,
            _ => fallback,
        };
    }

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_config_update();

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_config_update_free_global();

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_device_name_hint(
        int card,
        [MarshalAs(UnmanagedType.LPStr)] string iface,
        out nint hints);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint snd_device_name_get_hint(
        nint hint,
        [MarshalAs(UnmanagedType.LPStr)] string id);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_device_name_free_hint(nint hints);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_card_next(ref int card);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_ctl_open(
        out nint ctl,
        [MarshalAs(UnmanagedType.LPStr)] string name,
        int mode);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_ctl_close(nint ctl);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_ctl_card_info_malloc(out nint info);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_ctl_card_info_free(nint info);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_ctl_card_info(nint ctl, nint info);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint snd_ctl_card_info_get_name(nint info);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_ctl_pcm_next_device(nint ctl, ref int device);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_ctl_pcm_info(nint ctl, nint info);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_info_malloc(out nint info);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_info_free(nint info);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_info_set_device(nint info, uint device);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_info_set_subdevice(nint info, uint subdevice);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_info_set_stream(nint info, PcmStream stream);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint snd_pcm_info_get_name(nint info);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_open(
        out nint pcm,
        [MarshalAs(UnmanagedType.LPStr)] string name,
        PcmStream stream,
        int mode);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_close(nint pcm);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_prepare(nint pcm);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_start(nint pcm);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_resume(nint pcm);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_drop(nint pcm);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_pause(nint pcm, int enable);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_wait(nint pcm, int timeout);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_poll_descriptors_count(nint pcm);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern unsafe int snd_pcm_poll_descriptors(
        nint pcm,
        PollFd* pfds,
        uint space);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern unsafe int snd_pcm_poll_descriptors_revents(
        nint pcm,
        PollFd* pfds,
        uint nfds,
        ushort* revents);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern PcmState snd_pcm_state(nint pcm);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_status(nint pcm, nint status);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_status_malloc(out nint status);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_status_free(nint status);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern PcmState snd_pcm_status_get_state(nint status);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_status_get_trigger_htstamp(nint status, out AlsaTimespec timestamp);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_status_get_htstamp(nint status, out AlsaTimespec timestamp);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_status_get_audio_htstamp(nint status, out AlsaTimespec timestamp);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_status_set_audio_htstamp_config(
        nint status,
        ref PcmAudioTimestampConfig config);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint snd_pcm_readi(nint pcm, nint buffer, ulong size);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint snd_pcm_writei(nint pcm, nint buffer, ulong size);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_avail_delay(nint pcm, out nint avail, out nint delay);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_recover(nint pcm, int error, int silent);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_get_params(nint pcm, out ulong bufferSize, out ulong periodSize);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_malloc(out nint hwParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_hw_params_free(nint hwParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_any(nint pcm, nint hwParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_current(nint pcm, nint hwParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params(nint pcm, nint hwParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_set_access(nint pcm, nint hwParams, PcmAccess access);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_set_format(nint pcm, nint hwParams, PcmFormat format);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_test_format(nint pcm, nint hwParams, PcmFormat format);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_set_rate_near(nint pcm, nint hwParams, ref uint rate, ref int dir);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_test_rate(nint pcm, nint hwParams, uint rate, int dir);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_get_rate_min(nint hwParams, out uint rate, out int dir);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_get_rate_max(nint hwParams, out uint rate, out int dir);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_set_channels(nint pcm, nint hwParams, uint channels);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_test_channels(nint pcm, nint hwParams, uint channels);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_get_channels_min(nint hwParams, out uint channels);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_get_channels_max(nint hwParams, out uint channels);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_set_period_size_near(nint pcm, nint hwParams, ref ulong frames, ref int dir);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_get_period_size(nint hwParams, out ulong frames, out int dir);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_get_period_size_min(nint hwParams, out ulong frames, out int dir);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_get_period_size_max(nint hwParams, out ulong frames, out int dir);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_set_buffer_size_near(nint pcm, nint hwParams, ref ulong frames);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_get_buffer_size_max(nint hwParams, out ulong frames);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_can_pause(nint hwParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_can_resume(nint hwParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_hw_params_supports_audio_ts_type(
        nint hwParams,
        PcmAudioTimestampType type);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_sw_params_malloc(out nint swParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void snd_pcm_sw_params_free(nint swParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_sw_params_current(nint pcm, nint swParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_sw_params(nint pcm, nint swParams);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_sw_params_set_start_threshold(nint pcm, nint swParams, ulong frames);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_sw_params_set_avail_min(nint pcm, nint swParams, ulong frames);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_sw_params_set_tstamp_mode(nint pcm, nint swParams, PcmTimestampMode mode);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern int snd_pcm_sw_params_set_tstamp_type(nint pcm, nint swParams, PcmTimestampType type);

    [DllImport(AlsaLibrary, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint snd_strerror(int error);

    [DllImport(LibCLibrary, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern unsafe int pipe(int* pipefd);

    [DllImport(LibCLibrary, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern unsafe int poll(PollFd* fds, nuint nfds, int timeout);

    [DllImport(LibCLibrary, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern unsafe nint read(int fd, void* buffer, nuint count);

    [DllImport(LibCLibrary, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern unsafe nint write(int fd, void* buffer, nuint count);

    [DllImport(LibCLibrary, CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    public static extern int close(int fd);

    [DllImport(LibCLibrary, CallingConvention = CallingConvention.Cdecl)]
    public static extern void free(nint ptr);
}
