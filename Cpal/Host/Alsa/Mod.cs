using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Cpal.Backends.Alsa;

public sealed class Host : IHost, IDisposable
{
    private const string DefaultDevice = "default";
    private static readonly Lock ContextLock = new();
    private static int _contextCount;
    private bool _disposed;

    private Host()
    {
    }

    public static bool IsAvailable()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        try
        {
            return AlsaNative.snd_config_update() >= 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    public static Host New()
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new CpalException(ErrorKind.HostUnavailable, "ALSA is only available on Linux.");
        }

        try
        {
            AcquireContext();
        }
        catch (DllNotFoundException ex)
        {
            throw new CpalException(ErrorKind.HostUnavailable, "libasound.so.2 is not available.", ex);
        }
        catch (EntryPointNotFoundException ex)
        {
            throw new CpalException(ErrorKind.HostUnavailable, "libasound.so.2 does not provide the required ALSA API.", ex);
        }

        return new Host();
    }

    public IEnumerable<Device> Devices()
    {
        var devices = new List<Device>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var hints = nint.Zero;

        try
        {
            if (AlsaNative.snd_device_name_hint(-1, "pcm", out hints) >= 0 && hints != 0)
            {
                for (var offset = 0; ; offset += nint.Size)
                {
                    var hint = Marshal.ReadIntPtr(hints, offset);
                    if (hint == 0)
                    {
                        break;
                    }

                    var name = ReadHintString(hint, "NAME");
                    if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
                    {
                        continue;
                    }

                    var description = ReadHintString(hint, "DESC");
                    var ioId = ReadHintString(hint, "IOID");
                    var direction = ioId switch
                    {
                        "Input" => DeviceDirection.Input,
                        "Output" => DeviceDirection.Output,
                        _ => DeviceDirection.Duplex,
                    };

                    devices.Add(new Device(name, description, direction));
                }
            }
        }
        finally
        {
            if (hints != 0)
            {
                _ = AlsaNative.snd_device_name_free_hint(hints);
            }
        }

        if (seen.Add(DefaultDevice))
        {
            devices.Insert(0, DefaultDeviceInstance());
        }

        foreach (var physicalDevice in PhysicalDevices())
        {
            foreach (var prefix in new[] { "hw", "plughw" })
            {
                var pcmId = $"{prefix}:CARD={physicalDevice.CardIndex},DEV={physicalDevice.DeviceIndex}";
                if (!seen.Add(pcmId))
                {
                    continue;
                }

                devices.Add(new Device(
                    pcmId,
                    FormatPhysicalDeviceDescription(physicalDevice, prefix),
                    physicalDevice.Direction));
            }
        }

        return devices;
    }

    IEnumerable<IDevice> IHost.Devices()
    {
        foreach (var device in Devices())
        {
            yield return device;
        }
    }

    public Device? DeviceById(DeviceId id)
    {
        if (id.Host != HostId.Alsa)
        {
            return null;
        }

        var canonical = CanonicalPcmId(id.Id);
        return Devices().FirstOrDefault(device => CanonicalPcmId(device.PcmId) == canonical);
    }

    IDevice? IHost.DeviceById(DeviceId id)
    {
        return DeviceById(id);
    }

    public Device? DefaultInputDevice()
    {
        return DefaultDeviceInstance();
    }

    IDevice? IHost.DefaultInputDevice()
    {
        return DefaultInputDevice();
    }

    public Device? DefaultOutputDevice()
    {
        return DefaultDeviceInstance();
    }

    IDevice? IHost.DefaultOutputDevice()
    {
        return DefaultOutputDevice();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseContext();
    }

    private static void AcquireContext()
    {
        lock (ContextLock)
        {
            if (_contextCount == 0)
            {
                AlsaNative.ThrowIfFailed(
                    AlsaNative.snd_config_update(),
                    ErrorKind.HostUnavailable,
                    "ALSA is not available.");
            }

            _contextCount++;
        }
    }

    private static void ReleaseContext()
    {
        lock (ContextLock)
        {
            if (_contextCount == 0)
            {
                return;
            }

            _contextCount--;
            if (_contextCount == 0)
            {
                _ = AlsaNative.snd_config_update_free_global();
            }
        }
    }

    private static Device DefaultDeviceInstance()
    {
        return new Device(DefaultDevice, "Default Audio Device", DeviceDirection.Unknown);
    }

    private static IEnumerable<PhysicalDevice> PhysicalDevices()
    {
        var cardIndex = -1;
        while (true)
        {
            if (AlsaNative.snd_card_next(ref cardIndex) < 0 || cardIndex < 0)
            {
                yield break;
            }

            using var ctl = CtlHandle.TryOpen($"hw:{cardIndex}");
            if (ctl is null)
            {
                continue;
            }

            var cardName = ctl.CardName();
            var deviceIndex = -1;
            while (AlsaNative.snd_ctl_pcm_next_device(ctl.Pointer, ref deviceIndex) >= 0 && deviceIndex >= 0)
            {
                var playbackName = ctl.PcmName((uint)deviceIndex, PcmStream.Playback);
                var captureName = ctl.PcmName((uint)deviceIndex, PcmStream.Capture);
                var direction = (playbackName is not null, captureName is not null) switch
                {
                    (true, true) => DeviceDirection.Duplex,
                    (true, false) => DeviceDirection.Output,
                    (false, true) => DeviceDirection.Input,
                    _ => DeviceDirection.Unknown,
                };

                if (direction == DeviceDirection.Unknown)
                {
                    continue;
                }

                yield return new PhysicalDevice(
                    (uint)cardIndex,
                    cardName,
                    (uint)deviceIndex,
                    playbackName ?? captureName ?? $"Device {deviceIndex}",
                    direction);
            }
        }
    }

    private static string FormatPhysicalDeviceDescription(PhysicalDevice device, string prefix)
    {
        var firstLine = device.CardName is { Length: > 0 } cardName
            ? $"{cardName}, {device.DeviceName}"
            : device.DeviceName;
        var secondLine = prefix switch
        {
            "hw" => "Direct hardware device without any conversions",
            "plughw" => "Hardware device with all software conversions",
            _ => string.Empty,
        };

        return string.IsNullOrEmpty(secondLine) ? firstLine : $"{firstLine}\n{secondLine}";
    }

    private static string? ReadHintString(nint hint, string key)
    {
        var value = AlsaNative.snd_device_name_get_hint(hint, key);
        if (value == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringAnsi(value);
        }
        finally
        {
            AlsaNative.free(value);
        }
    }

    private static string CanonicalPcmId(string pcmId)
    {
        var separator = pcmId.IndexOf(':');
        if (separator <= 0 || separator == pcmId.Length - 1)
        {
            return pcmId;
        }

        var prefix = pcmId[..separator];
        var rest = pcmId[(separator + 1)..];
        var comma = rest.IndexOf(',');
        var card = comma >= 0 ? rest[..comma].Trim() : rest.Trim();
        var device = comma >= 0 ? rest[(comma + 1)..].Trim() : "0";

        if (card.Contains('=', StringComparison.Ordinal))
        {
            return comma >= 0 ? pcmId : $"{prefix}:{rest},DEV=0";
        }

        return uint.TryParse(device, out var deviceIndex)
            ? $"{prefix}:CARD={card},DEV={deviceIndex}"
            : pcmId;
    }

    private readonly record struct PhysicalDevice(
        uint CardIndex,
        string? CardName,
        uint DeviceIndex,
        string DeviceName,
        DeviceDirection Direction);
}

public sealed class Device : IDevice
{
    internal Device(string pcmId, string? description, DeviceDirection direction)
    {
        PcmId = pcmId;
        DescriptionText = description;
        Direction = direction;
    }

    internal string PcmId { get; }

    private string? DescriptionText { get; }

    private DeviceDirection Direction { get; }

    public DeviceDescription Description()
    {
        var name = DescriptionText?
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault()
            ?? PcmId;

        var builder = new DeviceDescriptionBuilder(name)
            .Driver(PcmId)
            .Direction(Direction)
            .InterfaceType(PcmId.StartsWith("hw:", StringComparison.Ordinal) ? InterfaceType.BuiltIn : InterfaceType.Virtual)
            .Address(PcmId);

        if (!string.IsNullOrWhiteSpace(DescriptionText))
        {
            builder.Extended(DescriptionText
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        return builder.Build();
    }

    public DeviceId Id()
    {
        return new DeviceId(HostId.Alsa, PcmId);
    }

    public bool SupportsInput()
    {
        return Direction is DeviceDirection.Input or DeviceDirection.Duplex;
    }

    public bool SupportsOutput()
    {
        return Direction is DeviceDirection.Output or DeviceDirection.Duplex;
    }

    public IEnumerable<SupportedStreamConfigRange> SupportedInputConfigs()
    {
        if (Direction == DeviceDirection.Output)
        {
            return [];
        }

        return SupportedConfigs(PcmStream.Capture);
    }

    public IEnumerable<SupportedStreamConfigRange> SupportedOutputConfigs()
    {
        if (Direction == DeviceDirection.Input)
        {
            return [];
        }

        return SupportedConfigs(PcmStream.Playback);
    }

    public SupportedStreamConfig DefaultInputConfig()
    {
        return DefaultConfig(PcmStream.Capture);
    }

    public SupportedStreamConfig DefaultOutputConfig()
    {
        return DefaultConfig(PcmStream.Playback);
    }

    public Stream BuildInputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null)
    {
        return Stream.CreateInput(PcmId, config, sampleFormat, dataCallback, errorCallback, timeout);
    }

    public Stream BuildInputStream<TSample>(
        StreamConfig config,
        InputDataCallback<TSample> dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null)
        where TSample : unmanaged
    {
        return BuildInputStreamRaw(
            config,
            SampleFormatExtensions.FromSampleType<TSample>(),
            (data, info) => dataCallback(data.AsReadOnlySpan<TSample>(), info),
            errorCallback,
            timeout);
    }

    IStream IDevice.BuildInputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout)
    {
        return BuildInputStreamRaw(config, sampleFormat, dataCallback, errorCallback, timeout);
    }

    public Stream BuildOutputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null)
    {
        return Stream.CreateOutput(PcmId, config, sampleFormat, dataCallback, errorCallback, timeout);
    }

    public Stream BuildOutputStream<TSample>(
        StreamConfig config,
        OutputDataCallback<TSample> dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null)
        where TSample : unmanaged
    {
        return BuildOutputStreamRaw(
            config,
            SampleFormatExtensions.FromSampleType<TSample>(),
            (data, info) => dataCallback(data.AsSpan<TSample>(), info),
            errorCallback,
            timeout);
    }

    IStream IDevice.BuildOutputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout)
    {
        return BuildOutputStreamRaw(config, sampleFormat, dataCallback, errorCallback, timeout);
    }

    public bool Equals(IDevice? other)
    {
        return other is not null && Id().Equals(other.Id());
    }

    public override bool Equals(object? obj)
    {
        return obj is Device device && PcmId == device.PcmId;
    }

    public override int GetHashCode()
    {
        return PcmId.GetHashCode(StringComparison.Ordinal);
    }

    public override string ToString()
    {
        return Description().Name;
    }

    private IEnumerable<SupportedStreamConfigRange> SupportedConfigs(PcmStream stream)
    {
        using var pcm = PcmHandle.Open(PcmId, stream);
        using var hwParams = HwParams.Any(pcm);

        var minRate = hwParams.GetRateMin();
        var maxRate = hwParams.GetRateMax();
        var rates = RateRanges(hwParams, minRate, maxRate).ToArray();
        var channels = SupportedChannels(hwParams).ToArray();
        var formats = SupportedFormats(hwParams).ToArray();
        var bufferSizeCache = new Dictionary<(ushort Channels, int Width), SupportedBufferSize>();

        foreach (var (sampleFormat, pcmFormat) in formats)
        {
            foreach (var channelCount in channels)
            {
                var key = (channelCount, sampleFormat.SampleSize() * 8);
                if (!bufferSizeCache.TryGetValue(key, out var bufferSize))
                {
                    bufferSize = SupportedPeriodSizeRange(hwParams, pcm, pcmFormat, channelCount);
                    bufferSizeCache.Add(key, bufferSize);
                }

                foreach (var (min, max) in rates)
                {
                    yield return new SupportedStreamConfigRange(
                        channelCount,
                        min,
                        max,
                        bufferSize,
                        sampleFormat);
                }
            }
        }
    }

    private SupportedStreamConfig DefaultConfig(PcmStream stream)
    {
        var configs = SupportedConfigs(stream).ToArray();
        if (configs.Length == 0)
        {
            throw new CpalException(ErrorKind.UnsupportedConfig, "No supported ALSA configuration.");
        }

        Array.Sort(configs, CompareConfigForDefault);
        var config = configs[^1];
        return config.TryWithStandardSampleRate() ?? config.WithMaxSampleRate();
    }

    private static int CompareConfigForDefault(SupportedStreamConfigRange left, SupportedStreamConfigRange right)
    {
        var leftScore = ConfigScore(left);
        var rightScore = ConfigScore(right);
        return leftScore.CompareTo(rightScore);
    }

    private static int ConfigScore(SupportedStreamConfigRange config)
    {
        var formatScore = config.SampleFormat switch
        {
            SampleFormat.F32 => 500,
            SampleFormat.I16 => 450,
            SampleFormat.I32 => 430,
            SampleFormat.U8 => 350,
            SampleFormat.F64 => 300,
            _ => 100,
        };
        var channelScore = config.Channels == 2 ? 80 : Math.Min(config.Channels, (ushort)8) * 8;
        var rateScore = config.ContainsRate(CpalConstants.SampleRate48K) ? 50 :
            config.ContainsRate(CpalConstants.SampleRateCd) ? 40 : 0;
        return formatScore + channelScore + rateScore;
    }

    private static IEnumerable<(uint Min, uint Max)> RateRanges(HwParams hwParams, uint minRate, uint maxRate)
    {
        if (minRate == maxRate || hwParams.TestRate(minRate + 1))
        {
            yield return (minRate, maxRate);
            yield break;
        }

        var rates = CpalConstants.CommonSampleRates.ToArray();
        foreach (var rate in rates.Append(minRate).Append(maxRate).Distinct().Order())
        {
            if (rate >= minRate && rate <= maxRate && hwParams.TestRate(rate))
            {
                yield return (rate, rate);
            }
        }
    }

    private static IEnumerable<ushort> SupportedChannels(HwParams hwParams)
    {
        var min = hwParams.GetChannelsMin();
        var max = Math.Min(hwParams.GetChannelsMax(), 64);

        if (min == max || hwParams.TestChannels(min + 1))
        {
            for (var channels = min; channels <= max && channels <= ushort.MaxValue; channels++)
            {
                yield return (ushort)channels;
            }

            yield break;
        }

        for (var channels = min; channels <= max && channels <= ushort.MaxValue; channels++)
        {
            if (hwParams.TestChannels(channels))
            {
                yield return (ushort)channels;
            }
        }
    }

    private static IEnumerable<(SampleFormat SampleFormat, PcmFormat PcmFormat)> SupportedFormats(HwParams hwParams)
    {
        var seen = new HashSet<SampleFormat>();
        foreach (var (sampleFormat, pcmFormat) in PcmFormatTable)
        {
            if (seen.Add(sampleFormat) && hwParams.TestFormat(pcmFormat))
            {
                yield return (sampleFormat, pcmFormat);
            }
        }
    }

    private static SupportedBufferSize SupportedPeriodSizeRange(
        HwParams hwParams,
        PcmHandle pcm,
        PcmFormat pcmFormat,
        ushort channels)
    {
        using var probe = HwParams.Any(pcm);
        if (!probe.SetAccess()
            || !probe.SetChannels(channels)
            || !probe.SetFormat(pcmFormat))
        {
            return SupportedBufferSize.UnknownValue;
        }

        var (min, max) = probe.GetPeriodSizeRange();
        min = Math.Max(min, 1);
        if (max < min)
        {
            return SupportedBufferSize.UnknownValue;
        }

        var maxBuffer = probe.GetBufferSizeMax();
        if (maxBuffer > 0)
        {
            max = Math.Min(max, maxBuffer / 2);
        }

        return max >= min
            ? SupportedBufferSize.RangeValue(ClampFrameCount(min), ClampFrameCount(max))
            : SupportedBufferSize.UnknownValue;
    }

    private static uint ClampFrameCount(ulong value)
    {
        return value > uint.MaxValue ? uint.MaxValue : (uint)value;
    }

    internal static PcmFormat PcmFormatFromSampleFormat(HwParams hwParams, SampleFormat sampleFormat)
    {
        foreach (var (candidateSampleFormat, pcmFormat) in PcmFormatTable)
        {
            if (candidateSampleFormat == sampleFormat && hwParams.TestFormat(pcmFormat))
            {
                return pcmFormat;
            }
        }

        throw new CpalException(
            ErrorKind.UnsupportedConfig,
            $"Sample format {sampleFormat.ToDisplayString()} is not supported by this ALSA device.");
    }

    private static readonly (SampleFormat SampleFormat, PcmFormat PcmFormat)[] PcmFormatTable =
    [
        (SampleFormat.I8, PcmFormat.S8),
        (SampleFormat.U8, PcmFormat.U8),
        (SampleFormat.I16, BitConverter.IsLittleEndian ? PcmFormat.S16Le : PcmFormat.S16Be),
        (SampleFormat.I16, BitConverter.IsLittleEndian ? PcmFormat.S16Be : PcmFormat.S16Le),
        (SampleFormat.U16, BitConverter.IsLittleEndian ? PcmFormat.U16Le : PcmFormat.U16Be),
        (SampleFormat.U16, BitConverter.IsLittleEndian ? PcmFormat.U16Be : PcmFormat.U16Le),
        (SampleFormat.I24, BitConverter.IsLittleEndian ? PcmFormat.S24Le : PcmFormat.S24Be),
        (SampleFormat.I24, BitConverter.IsLittleEndian ? PcmFormat.S24Be : PcmFormat.S24Le),
        (SampleFormat.U24, BitConverter.IsLittleEndian ? PcmFormat.U24Le : PcmFormat.U24Be),
        (SampleFormat.U24, BitConverter.IsLittleEndian ? PcmFormat.U24Be : PcmFormat.U24Le),
        (SampleFormat.I32, BitConverter.IsLittleEndian ? PcmFormat.S32Le : PcmFormat.S32Be),
        (SampleFormat.I32, BitConverter.IsLittleEndian ? PcmFormat.S32Be : PcmFormat.S32Le),
        (SampleFormat.U32, BitConverter.IsLittleEndian ? PcmFormat.U32Le : PcmFormat.U32Be),
        (SampleFormat.U32, BitConverter.IsLittleEndian ? PcmFormat.U32Be : PcmFormat.U32Le),
        (SampleFormat.F32, BitConverter.IsLittleEndian ? PcmFormat.FloatLe : PcmFormat.FloatBe),
        (SampleFormat.F32, BitConverter.IsLittleEndian ? PcmFormat.FloatBe : PcmFormat.FloatLe),
        (SampleFormat.F64, BitConverter.IsLittleEndian ? PcmFormat.Float64Le : PcmFormat.Float64Be),
        (SampleFormat.F64, BitConverter.IsLittleEndian ? PcmFormat.Float64Be : PcmFormat.Float64Le),
        (SampleFormat.DsdU8, PcmFormat.DsdU8),
        (SampleFormat.DsdU16, BitConverter.IsLittleEndian ? PcmFormat.DsdU16Le : PcmFormat.DsdU16Be),
        (SampleFormat.DsdU16, BitConverter.IsLittleEndian ? PcmFormat.DsdU16Be : PcmFormat.DsdU16Le),
        (SampleFormat.DsdU32, BitConverter.IsLittleEndian ? PcmFormat.DsdU32Le : PcmFormat.DsdU32Be),
        (SampleFormat.DsdU32, BitConverter.IsLittleEndian ? PcmFormat.DsdU32Be : PcmFormat.DsdU32Le),
    ];
}

public sealed class Stream : IStream
{
    private readonly StreamRuntime _runtime;

    private Stream(StreamRuntime runtime)
    {
        _runtime = runtime;
    }

    internal static Stream CreateInput(
        string pcmId,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout)
    {
        return new Stream(StreamRuntime.CreateInput(pcmId, config, sampleFormat, dataCallback, errorCallback, timeout));
    }

    internal static Stream CreateOutput(
        string pcmId,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout)
    {
        return new Stream(StreamRuntime.CreateOutput(pcmId, config, sampleFormat, dataCallback, errorCallback, timeout));
    }

    public void Play()
    {
        _runtime.Play();
    }

    public void Pause()
    {
        _runtime.Pause();
    }

    public uint BufferSize()
    {
        return _runtime.BufferSize;
    }

    public StreamInstant Now()
    {
        return _runtime.Now();
    }

    public void Dispose()
    {
        _runtime.Dispose();
    }
}

internal enum AlsaTimestampMode
{
    CreationInstant,
    SystemClock,
    AudioLink,
}

internal readonly record struct PcmStatusSnapshot(
    PcmState State,
    AlsaTimespec Htstamp,
    AlsaTimespec TriggerHtstamp,
    AlsaTimespec AudioHtstamp);

internal sealed class StreamRuntime : IDisposable
{
    private const ulong DefaultPeriods = 2;

    private readonly PcmHandle _pcm;
    private readonly SampleFormat _sampleFormat;
    private readonly uint _sampleRate;
    private readonly ushort _channels;
    private readonly int _frameSize;
    private readonly int _periodSamples;
    private readonly byte[] _buffer;
    private readonly RawInputDataCallback? _inputCallback;
    private readonly RawOutputDataCallback? _outputCallback;
    private readonly StreamErrorCallback _errorCallback;
    private readonly ManualResetEventSlim _playSignal = new(false);
    private readonly TriggerPipe _trigger;
    private readonly PollContext _pollContext;
    private readonly PcmStatusHandle _workerStatus;
    private readonly PcmStatusHandle _nowStatus;
    private readonly AlsaTimestampMode _timestampMode;
    private readonly AlsaTimespec _creationTimestamp;
    private readonly Thread _thread;
    private readonly long _startTimestamp;
    private volatile bool _dropping;
    private bool _disposed;

    private StreamRuntime(
        PcmHandle pcm,
        SampleFormat sampleFormat,
        uint sampleRate,
        ushort channels,
        uint periodSize,
        RawInputDataCallback? inputCallback,
        RawOutputDataCallback? outputCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout,
        AlsaTimestampMode timestampMode,
        AlsaTimespec creationTimestamp,
        bool isInput)
    {
        _pcm = pcm;
        _sampleFormat = sampleFormat;
        _sampleRate = sampleRate;
        _channels = channels;
        BufferSize = periodSize;
        _frameSize = checked(sampleFormat.SampleSize() * channels);
        _periodSamples = checked((int)periodSize * channels);
        _buffer = new byte[checked((int)periodSize * _frameSize)];
        _inputCallback = inputCallback;
        _outputCallback = outputCallback;
        _errorCallback = errorCallback;
        _trigger = TriggerPipe.Create();
        try
        {
            _pollContext = PollContext.Create(pcm, _trigger.ReadFd, timeout);
            _workerStatus = PcmStatusHandle.Create();
            try
            {
                _nowStatus = PcmStatusHandle.Create();
            }
            catch
            {
                _workerStatus.Dispose();
                throw;
            }
        }
        catch
        {
            _trigger.Dispose();
            throw;
        }

        _timestampMode = timestampMode;
        _creationTimestamp = creationTimestamp;
        _startTimestamp = Stopwatch.GetTimestamp();
        _thread = new Thread(isInput ? InputWorker : OutputWorker)
        {
            IsBackground = true,
            Name = isInput ? "cpal_alsa_in" : "cpal_alsa_out",
        };
        _thread.Start();
    }

    public uint BufferSize { get; }

    public static StreamRuntime CreateInput(
        string pcmId,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout)
    {
        ValidateStreamConfig(config);
        var pcm = PcmHandle.Open(pcmId, PcmStream.Capture);
        try
        {
            var periodSize = ConfigurePcm(pcm, config, sampleFormat, PcmStream.Capture);
            AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_prepare(pcm.Pointer), ErrorKind.DeviceNotAvailable, "Failed to prepare ALSA input stream.");
            var timestampConfig = DetectTimestampConfig(pcm);
            return new StreamRuntime(
                pcm,
                sampleFormat,
                config.SampleRate,
                config.Channels,
                periodSize,
                dataCallback,
                null,
                errorCallback,
                timeout,
                timestampConfig.Mode,
                timestampConfig.CreationTimestamp,
                isInput: true);
        }
        catch
        {
            pcm.Dispose();
            throw;
        }
    }

    public static StreamRuntime CreateOutput(
        string pcmId,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout)
    {
        ValidateStreamConfig(config);
        var pcm = PcmHandle.Open(pcmId, PcmStream.Playback);
        try
        {
            var periodSize = ConfigurePcm(pcm, config, sampleFormat, PcmStream.Playback);
            AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_prepare(pcm.Pointer), ErrorKind.DeviceNotAvailable, "Failed to prepare ALSA output stream.");
            var timestampConfig = DetectTimestampConfig(pcm);
            return new StreamRuntime(
                pcm,
                sampleFormat,
                config.SampleRate,
                config.Channels,
                periodSize,
                null,
                dataCallback,
                errorCallback,
                timeout,
                timestampConfig.Mode,
                timestampConfig.CreationTimestamp,
                isInput: false);
        }
        catch
        {
            pcm.Dispose();
            throw;
        }
    }

    public void Play()
    {
        _playSignal.Set();

        if (_pcm.State == PcmState.Prepared && _inputCallback is not null)
        {
            StartCaptureIfNeeded();
        }
        else if (_pcm.State == PcmState.Paused)
        {
            AlsaNative.ThrowIfFailed(
                AlsaNative.snd_pcm_pause(_pcm.Pointer, 0),
                ErrorKind.StreamInvalidated,
                "Failed to resume ALSA stream.");
        }
    }

    public void Pause()
    {
        using var hwParams = HwParams.Current(_pcm);
        if (!hwParams.CanPause())
        {
            throw new CpalException(ErrorKind.UnsupportedOperation, "ALSA device does not support pausing.");
        }

        var state = _pcm.State;
        if (state == PcmState.Paused)
        {
            _playSignal.Reset();
            return;
        }

        if (state != PcmState.Running)
        {
            _playSignal.Reset();
            return;
        }

        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_pause(_pcm.Pointer, 1),
            ErrorKind.UnsupportedOperation,
            "Failed to pause ALSA stream.");

        _playSignal.Reset();
    }

    public StreamInstant Now()
    {
        if (_timestampMode != AlsaTimestampMode.CreationInstant)
        {
            try
            {
                return CallbackInstant(ReadNowStatus());
            }
            catch (CpalException)
            {
            }
        }

        return StopwatchInstant();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _dropping = true;
        _playSignal.Set();
        _trigger.Wakeup();
        _ = AlsaNative.snd_pcm_drop(_pcm.Pointer);

        if (_thread.ManagedThreadId != Environment.CurrentManagedThreadId)
        {
            _thread.Join();
        }

        _playSignal.Dispose();
        _workerStatus.Dispose();
        _nowStatus.Dispose();
        _trigger.Dispose();
        _pcm.Dispose();
    }

    private static uint ConfigurePcm(PcmHandle pcm, StreamConfig config, SampleFormat sampleFormat, PcmStream stream)
    {
        using var hwParams = InitializeHwParams(pcm, config, sampleFormat);

        if (config.BufferSize.TryGetValue(out BufferSize.Fixed fixedSize))
        {
            ConfigureFixedBuffer(hwParams, fixedSize);
        }

        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_hw_params(pcm.Pointer, hwParams.Pointer),
            ErrorKind.UnsupportedConfig,
            "Failed to apply ALSA hardware parameters.");

        if (config.BufferSize.IsDefault)
        {
            ConstrainDefaultBuffer(pcm, config, sampleFormat);
        }

        var (_, periodSize) = pcm.GetParams();
        if (periodSize == 0)
        {
            throw new CpalException(ErrorKind.DeviceNotAvailable, "ALSA returned a zero period size.");
        }

        using var swParams = SwParams.Current(pcm);
        swParams.RequireStartThreshold(stream == PcmStream.Playback ? periodSize * DefaultPeriods : 1);
        swParams.RequireAvailMin(periodSize);
        swParams.TryEnableMonotonicTimestamp();
        swParams.Apply(pcm);

        return periodSize > uint.MaxValue ? uint.MaxValue : (uint)periodSize;
    }

    private static (AlsaTimestampMode Mode, AlsaTimespec CreationTimestamp) DetectTimestampConfig(PcmHandle pcm)
    {
        using var status = PcmStatusHandle.Create();
        var creationStatus = pcm.Status(status, PcmAudioTimestampType.Compat);
        if (creationStatus.Htstamp.IsZero)
        {
            return (AlsaTimestampMode.CreationInstant, default);
        }

        using var hwParams = HwParams.Current(pcm);
        return hwParams.SupportsAudioTimestampType(PcmAudioTimestampType.LinkSynchronized)
            ? (AlsaTimestampMode.AudioLink, creationStatus.Htstamp)
            : (AlsaTimestampMode.SystemClock, creationStatus.Htstamp);
    }

    private static HwParams InitializeHwParams(PcmHandle pcm, StreamConfig config, SampleFormat sampleFormat)
    {
        var hwParams = HwParams.Any(pcm);
        try
        {
            hwParams.RequireAccess();
            var pcmFormat = Device.PcmFormatFromSampleFormat(hwParams, sampleFormat);
            hwParams.RequireFormat(pcmFormat);
            hwParams.RequireRate(config.SampleRate);
            hwParams.RequireChannels(config.Channels);
            return hwParams;
        }
        catch
        {
            hwParams.Dispose();
            throw;
        }
    }

    private static void ConfigureFixedBuffer(HwParams hwParams, BufferSize.Fixed fixedSize)
    {
        var period = (ulong)fixedSize.FrameCount;
        var (minPeriod, maxPeriod) = hwParams.GetPeriodSizeRange();
        if (maxPeriod > 0 && maxPeriod >= minPeriod && (period < minPeriod || period > maxPeriod))
        {
            throw new CpalException(
                ErrorKind.UnsupportedConfig,
                $"Buffer size {period} is not in the supported ALSA period range {minPeriod}..={maxPeriod}.");
        }

        var buffer = checked(DefaultPeriods * period);
        var maxBuffer = hwParams.GetBufferSizeMax();
        if (maxBuffer > 0 && buffer > maxBuffer)
        {
            throw new CpalException(
                ErrorKind.UnsupportedConfig,
                $"Buffer size {period} exceeds the maximum supported ALSA period value of {maxBuffer / DefaultPeriods}.");
        }

        hwParams.RequireBufferSizeNear(ref buffer);
        hwParams.RequirePeriodSizeNear(ref period);
    }

    private static void ConstrainDefaultBuffer(PcmHandle pcm, StreamConfig config, SampleFormat sampleFormat)
    {
        using var current = HwParams.Current(pcm);
        var period = current.GetPeriodSize();
        if (period == 0)
        {
            return;
        }

        using var constrained = InitializeHwParams(pcm, config, sampleFormat);
        constrained.RequirePeriodSizeNear(ref period);
        var buffer = checked(DefaultPeriods * period);
        constrained.RequireBufferSizeNear(ref buffer);

        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_hw_params(pcm.Pointer, constrained.Pointer),
            ErrorKind.UnsupportedConfig,
            "Failed to constrain ALSA default buffer parameters.");
    }

    private static void ValidateStreamConfig(StreamConfig config)
    {
        if (config.Channels == 0)
        {
            throw new CpalException(ErrorKind.InvalidInput, "Channel count must be at least 1.");
        }

        if (config.SampleRate == 0)
        {
            throw new CpalException(ErrorKind.InvalidInput, "Sample rate must be at least 1 Hz.");
        }

        if (config.BufferSize.TryGetValue(out BufferSize.Fixed fixedSize) && fixedSize.FrameCount == 0)
        {
            throw new CpalException(ErrorKind.InvalidInput, "Buffer size must be greater than 0.");
        }
    }

    private void InputWorker()
    {
        try
        {
            _playSignal.Wait();
            while (!_dropping)
            {
                if (!WaitForPcm())
                {
                    continue;
                }

                var (avail, delay) = AvailDelay();
                if (avail < BufferSize)
                {
                    continue;
                }

                var status = ReadStatus();
                var framesRead = ReadPeriod();
                if (framesRead == 0)
                {
                    continue;
                }

                var data = new Data(_buffer, checked((int)framesRead * _channels), _sampleFormat);
                var callback = CallbackInstant(status);
                var capture = SubtractOrZero(callback, FramesToDuration(Math.Max(delay, 0)));
                _inputCallback!(data, new InputCallbackInfo(new InputStreamTimestamp(callback, capture)));
            }
        }
        catch (CpalException ex)
        {
            if (!_dropping)
            {
                _errorCallback(ex);
            }
        }
        catch (Exception ex)
        {
            if (!_dropping)
            {
                _errorCallback(new CpalException(ErrorKind.BackendError, ex.Message, ex));
            }
        }
    }

    private void OutputWorker()
    {
        try
        {
            _playSignal.Wait();
            while (!_dropping)
            {
                if (!WaitForPcm())
                {
                    continue;
                }

                var (avail, delay) = AvailDelay();
                if (avail < BufferSize)
                {
                    continue;
                }

                var status = ReadStatus();
                FillEquilibrium(_buffer, _sampleFormat);
                var data = new Data(_buffer, _periodSamples, _sampleFormat);
                var callback = CallbackInstant(status);
                var playback = callback + FramesToDuration(Math.Max(delay, 0));
                _outputCallback!(data, new OutputCallbackInfo(new OutputStreamTimestamp(callback, playback)));
                WritePeriod();
            }
        }
        catch (CpalException ex)
        {
            if (!_dropping)
            {
                _errorCallback(ex);
            }
        }
        catch (Exception ex)
        {
            if (!_dropping)
            {
                _errorCallback(new CpalException(ErrorKind.BackendError, ex.Message, ex));
            }
        }
    }

    private bool WaitForPcm()
    {
        var result = _pollContext.Poll();
        if (result == 0)
        {
            return CheckPcmStateAfterTimeout();
        }

        if (result < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            if (errno == AlsaNative.EIntr)
            {
                return false;
            }

            throw new CpalException(
                AlsaNative.MapError(errno, ErrorKind.BackendError),
                $"ALSA poll failed. {AlsaNative.StrError(-errno)}");
        }

        if (_pollContext.HasTriggerEvent)
        {
            _trigger.Clear();
            return false;
        }

        var revents = _pollContext.AlsaRevents(_pcm);
        if (revents == 0)
        {
            return false;
        }

        if ((revents & (AlsaNative.PollHup | AlsaNative.PollNval)) != 0)
        {
            throw new CpalException(ErrorKind.DeviceNotAvailable, "ALSA device disconnected.");
        }

        return true;
    }

    private bool CheckPcmStateAfterTimeout()
    {
        switch (_pcm.State)
        {
            case PcmState.Disconnected:
                throw new CpalException(ErrorKind.DeviceNotAvailable, "ALSA device disconnected.");
            case PcmState.XRun:
                Recover(-AlsaNative.EPipe);
                break;
            case PcmState.Suspended:
                Recover(-AlsaNative.EStrPipe);
                break;
        }

        return false;
    }

    private (long Avail, long Delay) AvailDelay()
    {
        var result = AlsaNative.snd_pcm_avail_delay(_pcm.Pointer, out var avail, out var delay);
        if (result < 0)
        {
            Recover(result);
            return (0, 0);
        }

        return (avail.ToInt64(), delay.ToInt64());
    }

    private unsafe ulong ReadPeriod()
    {
        var framesRead = 0UL;
        fixed (byte* buffer = _buffer)
        {
            while (framesRead < BufferSize && !_dropping)
            {
                var offset = checked((int)framesRead * _frameSize);
                var result = AlsaNative.snd_pcm_readi(
                    _pcm.Pointer,
                    (nint)(buffer + offset),
                    BufferSize - framesRead);
                var count = result.ToInt64();

                if (count < 0)
                {
                    if (-count == AlsaNative.EAgain && framesRead > 0)
                    {
                        Recover(-AlsaNative.EPipe);
                        return 0;
                    }

                    Recover((int)count);
                    return 0;
                }

                if (count == 0)
                {
                    if (framesRead > 0)
                    {
                        Recover(-AlsaNative.EPipe);
                    }

                    return 0;
                }

                framesRead += (ulong)count;
            }
        }

        return framesRead;
    }

    private unsafe void WritePeriod()
    {
        var framesWritten = 0UL;
        fixed (byte* buffer = _buffer)
        {
            while (framesWritten < BufferSize && !_dropping)
            {
                var offset = checked((int)framesWritten * _frameSize);
                var result = AlsaNative.snd_pcm_writei(
                    _pcm.Pointer,
                    (nint)(buffer + offset),
                    BufferSize - framesWritten);
                var count = result.ToInt64();

                if (count < 0)
                {
                    if (-count == AlsaNative.EAgain && framesWritten > 0)
                    {
                        Recover(-AlsaNative.EPipe);
                        return;
                    }

                    Recover((int)count);
                    return;
                }

                if (count == 0)
                {
                    if (framesWritten > 0)
                    {
                        Recover(-AlsaNative.EPipe);
                    }

                    return;
                }

                framesWritten += (ulong)count;
            }
        }
    }

    private void Recover(int error)
    {
        var errno = error < 0 ? -error : error;
        if (errno == AlsaNative.EAgain)
        {
            return;
        }

        if (errno == AlsaNative.EPipe || errno == AlsaNative.EStrPipe)
        {
            _errorCallback(new CpalException(ErrorKind.Xrun, AlsaNative.StrError(error)));

            if (errno == AlsaNative.EStrPipe && TryResume())
            {
                StartCaptureIfNeeded();
                return;
            }

            var recovered = AlsaNative.snd_pcm_recover(_pcm.Pointer, error, 1);
            if (recovered < 0)
            {
                throw AlsaNative.Error(recovered, ErrorKind.StreamInvalidated, "Failed to recover ALSA stream.");
            }

            StartCaptureIfNeeded();

            return;
        }

        throw AlsaNative.Error(error, ErrorKind.BackendError, "ALSA stream operation failed.");
    }

    private bool TryResume()
    {
        using var hwParams = HwParams.Current(_pcm);
        if (!hwParams.CanResume())
        {
            return false;
        }

        var result = AlsaNative.snd_pcm_resume(_pcm.Pointer);
        if (result >= 0)
        {
            return true;
        }

        var errno = -result;
        if (errno == AlsaNative.EAgain)
        {
            return true;
        }

        if (errno == AlsaNative.ENoSys)
        {
            return false;
        }

        throw AlsaNative.Error(result, ErrorKind.StreamInvalidated, "Failed to resume suspended ALSA stream.");
    }

    private void StartCaptureIfNeeded()
    {
        if (_inputCallback is null || _pcm.State != PcmState.Prepared)
        {
            return;
        }

        var result = AlsaNative.snd_pcm_start(_pcm.Pointer);
        if (result < 0 && -result != AlsaNative.EBusy)
        {
            throw AlsaNative.Error(result, ErrorKind.StreamInvalidated, "Failed to start ALSA input stream.");
        }
    }

    private TimeSpan FramesToDuration(long frames)
    {
        if (frames <= 0 || _sampleRate == 0)
        {
            return TimeSpan.Zero;
        }

        var ticks = (double)frames / _sampleRate * TimeSpan.TicksPerSecond;
        return TimeSpan.FromTicks((long)Math.Min(ticks, long.MaxValue));
    }

    private PcmStatusSnapshot ReadStatus()
    {
        return _pcm.Status(_workerStatus, _timestampMode == AlsaTimestampMode.AudioLink
            ? PcmAudioTimestampType.LinkSynchronized
            : PcmAudioTimestampType.Compat);
    }

    private PcmStatusSnapshot ReadNowStatus()
    {
        return _pcm.Status(_nowStatus, _timestampMode == AlsaTimestampMode.AudioLink
            ? PcmAudioTimestampType.LinkSynchronized
            : PcmAudioTimestampType.Compat);
    }

    private StreamInstant CallbackInstant(PcmStatusSnapshot status)
    {
        return _timestampMode switch
        {
            AlsaTimestampMode.SystemClock => HtstampElapsed(status.Htstamp),
            AlsaTimestampMode.AudioLink => AudioLinkInstant(status),
            _ => StopwatchInstant(),
        };
    }

    private StreamInstant AudioLinkInstant(PcmStatusSnapshot status)
    {
        if (status.State != PcmState.Running || status.AudioHtstamp.IsZero)
        {
            return HtstampElapsed(status.Htstamp);
        }

        var triggerOffset = TimespecDiffNanos(status.TriggerHtstamp, _creationTimestamp);
        if (triggerOffset < 0)
        {
            return HtstampElapsed(status.Htstamp);
        }

        var audioNanos = TimespecToNanos(status.AudioHtstamp);
        if (audioNanos < 0)
        {
            return HtstampElapsed(status.Htstamp);
        }

        return StreamInstantFromNanos(audioNanos + triggerOffset);
    }

    private StreamInstant HtstampElapsed(AlsaTimespec timestamp)
    {
        return StreamInstantFromNanos(TimespecDiffNanos(timestamp, _creationTimestamp));
    }

    private StreamInstant StopwatchInstant()
    {
        var elapsed = Stopwatch.GetTimestamp() - _startTimestamp;
        var nanos = (UInt128)(ulong)elapsed * 1_000_000_000 / (ulong)Stopwatch.Frequency;
        return StreamInstant.FromNanos(nanos > ulong.MaxValue ? ulong.MaxValue : (ulong)nanos);
    }

    private static Int128 TimespecToNanos(AlsaTimespec timestamp)
    {
        return (Int128)(long)timestamp.Sec * 1_000_000_000 + (long)timestamp.Nsec;
    }

    private static Int128 TimespecDiffNanos(AlsaTimespec later, AlsaTimespec earlier)
    {
        return TimespecToNanos(later) - TimespecToNanos(earlier);
    }

    private static StreamInstant StreamInstantFromNanos(Int128 nanos)
    {
        if (nanos <= 0)
        {
            return StreamInstant.Zero;
        }

        return nanos > ulong.MaxValue
            ? StreamInstant.FromNanos(ulong.MaxValue)
            : StreamInstant.FromNanos((ulong)nanos);
    }

    private static StreamInstant SubtractOrZero(StreamInstant instant, TimeSpan duration)
    {
        return instant.CheckedSub(duration) ?? StreamInstant.Zero;
    }

    private static void FillEquilibrium(Span<byte> buffer, SampleFormat sampleFormat)
    {
        SampleFormatExtensions.FillEquilibrium(buffer, sampleFormat);
    }
}

internal sealed class TriggerPipe : IDisposable
{
    private bool _disposed;

    private TriggerPipe(int readFd, int writeFd)
    {
        ReadFd = readFd;
        WriteFd = writeFd;
    }

    public int ReadFd { get; }

    private int WriteFd { get; }

    public static unsafe TriggerPipe Create()
    {
        var fds = stackalloc int[2];
        if (AlsaNative.pipe(fds) != 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            throw new CpalException(
                AlsaNative.MapError(errno, ErrorKind.ResourceExhausted),
                $"Failed to create ALSA stream wakeup pipe. {AlsaNative.StrError(-errno)}");
        }

        return new TriggerPipe(fds[0], fds[1]);
    }

    public unsafe void Wakeup()
    {
        if (_disposed)
        {
            return;
        }

        var value = 1UL;
        var written = 0;
        var buffer = (byte*)&value;
        while (written < sizeof(ulong))
        {
            var result = AlsaNative.write(WriteFd, buffer + written, (nuint)(sizeof(ulong) - written));
            if (result > 0)
            {
                written += checked((int)result);
                continue;
            }

            var errno = Marshal.GetLastPInvokeError();
            if (errno == AlsaNative.EIntr)
            {
                continue;
            }

            throw new CpalException(
                AlsaNative.MapError(errno, ErrorKind.BackendError),
                $"Failed to wake ALSA stream worker. {AlsaNative.StrError(-errno)}");
        }
    }

    public unsafe void Clear()
    {
        var value = 0UL;
        while (true)
        {
            var result = AlsaNative.read(ReadFd, &value, sizeof(ulong));
            if (result >= 0)
            {
                return;
            }

            var errno = Marshal.GetLastPInvokeError();
            if (errno == AlsaNative.EIntr)
            {
                continue;
            }

            throw new CpalException(
                AlsaNative.MapError(errno, ErrorKind.BackendError),
                $"Failed to clear ALSA stream wakeup pipe. {AlsaNative.StrError(-errno)}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ = AlsaNative.close(ReadFd);
        _ = AlsaNative.close(WriteFd);
    }
}

internal sealed class PollContext
{
    private readonly PollFd[] _descriptors;
    private readonly int _timeoutMilliseconds;

    private PollContext(PollFd[] descriptors, int timeoutMilliseconds)
    {
        _descriptors = descriptors;
        _timeoutMilliseconds = timeoutMilliseconds;
    }

    public bool HasTriggerEvent => _descriptors[0].Revents != 0;

    public static PollContext Create(PcmHandle pcm, int triggerReadFd, TimeSpan? timeout)
    {
        var descriptorCount = pcm.PollDescriptorCount();
        if (descriptorCount <= 0)
        {
            throw new CpalException(ErrorKind.DeviceNotAvailable, "ALSA stream does not expose poll descriptors.");
        }

        var descriptors = new PollFd[descriptorCount + 1];
        descriptors[0] = new PollFd
        {
            Fd = triggerReadFd,
            Events = AlsaNative.PollIn,
        };

        pcm.FillPollDescriptors(descriptors.AsSpan(1));
        return new PollContext(descriptors, TimeoutMilliseconds(timeout));
    }

    public unsafe int Poll()
    {
        for (var index = 0; index < _descriptors.Length; index++)
        {
            _descriptors[index].Revents = 0;
        }

        fixed (PollFd* descriptors = _descriptors)
        {
            return AlsaNative.poll(descriptors, (nuint)_descriptors.Length, _timeoutMilliseconds);
        }
    }

    public ushort AlsaRevents(PcmHandle pcm)
    {
        return pcm.PollRevents(_descriptors.AsSpan(1));
    }

    private static int TimeoutMilliseconds(TimeSpan? timeout)
    {
        if (timeout is null)
        {
            return -1;
        }

        if (timeout.Value < TimeSpan.Zero)
        {
            throw new CpalException(ErrorKind.InvalidInput, "ALSA stream timeout cannot be negative.");
        }

        if (timeout.Value == TimeSpan.Zero)
        {
            return 0;
        }

        return checked((int)Math.Min(Math.Ceiling(timeout.Value.TotalMilliseconds), int.MaxValue));
    }
}

internal sealed class PcmStatusHandle : IDisposable
{
    private bool _disposed;

    private PcmStatusHandle(nint pointer)
    {
        Pointer = pointer;
    }

    public nint Pointer { get; }

    public static PcmStatusHandle Create()
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_status_malloc(out var status),
            ErrorKind.ResourceExhausted,
            "Failed to allocate ALSA status.");
        return new PcmStatusHandle(status);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AlsaNative.snd_pcm_status_free(Pointer);
    }
}

internal sealed class PcmHandle : IDisposable
{
    private static readonly Lock OpenLock = new();
    private bool _disposed;

    private PcmHandle(nint pointer, PcmStream stream)
    {
        Pointer = pointer;
        Stream = stream;
    }

    public nint Pointer { get; }

    public PcmStream Stream { get; }

    public PcmState State => AlsaNative.snd_pcm_state(Pointer);

    public int PollDescriptorCount()
    {
        var count = AlsaNative.snd_pcm_poll_descriptors_count(Pointer);
        AlsaNative.ThrowIfFailed(count, ErrorKind.BackendError, "Failed to get ALSA poll descriptor count.");
        return count;
    }

    public unsafe void FillPollDescriptors(Span<PollFd> descriptors)
    {
        fixed (PollFd* pointer = descriptors)
        {
            var result = AlsaNative.snd_pcm_poll_descriptors(Pointer, pointer, (uint)descriptors.Length);
            AlsaNative.ThrowIfFailed(result, ErrorKind.BackendError, "Failed to get ALSA poll descriptors.");
            if (result != descriptors.Length)
            {
                throw new CpalException(ErrorKind.BackendError, "ALSA returned an unexpected poll descriptor count.");
            }
        }
    }

    public unsafe ushort PollRevents(Span<PollFd> descriptors)
    {
        fixed (PollFd* pointer = descriptors)
        {
            ushort revents;
            AlsaNative.ThrowIfFailed(
                AlsaNative.snd_pcm_poll_descriptors_revents(Pointer, pointer, (uint)descriptors.Length, &revents),
                ErrorKind.BackendError,
                "Failed to get ALSA poll events.");
            return revents;
        }
    }

    public PcmStatusSnapshot Status(PcmStatusHandle status, PcmAudioTimestampType audioTimestampType)
    {
        var config = new PcmAudioTimestampConfig(audioTimestampType, reportDelay: false);
        AlsaNative.snd_pcm_status_set_audio_htstamp_config(status.Pointer, ref config);
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_status(Pointer, status.Pointer),
            ErrorKind.BackendError,
            "Failed to get ALSA stream status.");

        AlsaNative.snd_pcm_status_get_htstamp(status.Pointer, out var htstamp);
        AlsaNative.snd_pcm_status_get_trigger_htstamp(status.Pointer, out var triggerHtstamp);
        AlsaNative.snd_pcm_status_get_audio_htstamp(status.Pointer, out var audioHtstamp);
        return new PcmStatusSnapshot(
            AlsaNative.snd_pcm_status_get_state(status.Pointer),
            htstamp,
            triggerHtstamp,
            audioHtstamp);
    }

    public (ulong BufferSize, ulong PeriodSize) GetParams()
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_get_params(Pointer, out var bufferSize, out var periodSize),
            ErrorKind.UnsupportedConfig,
            "Failed to get ALSA stream parameters.");
        return (bufferSize, periodSize);
    }

    public static PcmHandle Open(string pcmId, PcmStream stream)
    {
        lock (OpenLock)
        {
            var result = AlsaNative.snd_pcm_open(out var pcm, pcmId, stream, AlsaNative.SndPcmNonBlock);
            if (result < 0)
            {
                var direction = stream == PcmStream.Capture ? "input" : "output";
                throw AlsaNative.Error(result, ErrorKind.UnsupportedOperation, $"Failed to open ALSA {direction} device '{pcmId}'.");
            }

            return new PcmHandle(pcm, stream);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ = AlsaNative.snd_pcm_close(Pointer);
    }
}

internal sealed class CtlHandle : IDisposable
{
    private bool _disposed;

    private CtlHandle(nint pointer)
    {
        Pointer = pointer;
    }

    public nint Pointer { get; }

    public static CtlHandle? TryOpen(string name)
    {
        var result = AlsaNative.snd_ctl_open(out var ctl, name, 0);
        return result < 0 ? null : new CtlHandle(ctl);
    }

    public string? CardName()
    {
        using var info = CardInfo.Create();
        if (AlsaNative.snd_ctl_card_info(Pointer, info.Pointer) < 0)
        {
            return null;
        }

        var name = AlsaNative.snd_ctl_card_info_get_name(info.Pointer);
        return name == 0 ? null : Marshal.PtrToStringAnsi(name);
    }

    public string? PcmName(uint device, PcmStream stream)
    {
        using var info = PcmInfo.Create();
        AlsaNative.snd_pcm_info_set_device(info.Pointer, device);
        AlsaNative.snd_pcm_info_set_subdevice(info.Pointer, 0);
        AlsaNative.snd_pcm_info_set_stream(info.Pointer, stream);

        if (AlsaNative.snd_ctl_pcm_info(Pointer, info.Pointer) < 0)
        {
            return null;
        }

        var name = AlsaNative.snd_pcm_info_get_name(info.Pointer);
        return name == 0 ? null : Marshal.PtrToStringAnsi(name);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ = AlsaNative.snd_ctl_close(Pointer);
    }
}

internal sealed class CardInfo : IDisposable
{
    private bool _disposed;

    private CardInfo(nint pointer)
    {
        Pointer = pointer;
    }

    public nint Pointer { get; }

    public static CardInfo Create()
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_ctl_card_info_malloc(out var ptr), ErrorKind.ResourceExhausted, "Failed to allocate ALSA card info.");
        return new CardInfo(ptr);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AlsaNative.snd_ctl_card_info_free(Pointer);
    }
}

internal sealed class PcmInfo : IDisposable
{
    private bool _disposed;

    private PcmInfo(nint pointer)
    {
        Pointer = pointer;
    }

    public nint Pointer { get; }

    public static PcmInfo Create()
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_info_malloc(out var ptr), ErrorKind.ResourceExhausted, "Failed to allocate ALSA PCM info.");
        return new PcmInfo(ptr);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AlsaNative.snd_pcm_info_free(Pointer);
    }
}

internal sealed class HwParams : IDisposable
{
    private readonly nint _pcm;
    private bool _disposed;

    private HwParams(nint pointer, nint pcm)
    {
        Pointer = pointer;
        _pcm = pcm;
    }

    public nint Pointer { get; }

    public static HwParams Any(PcmHandle pcm)
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_malloc(out var ptr), ErrorKind.ResourceExhausted, "Failed to allocate ALSA hardware parameters.");
        var hwParams = new HwParams(ptr, pcm.Pointer);
        try
        {
            AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_any(pcm.Pointer, ptr), ErrorKind.UnsupportedConfig, "Failed to initialize ALSA hardware parameters.");
            return hwParams;
        }
        catch
        {
            hwParams.Dispose();
            throw;
        }
    }

    public static HwParams Current(PcmHandle pcm)
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_malloc(out var ptr), ErrorKind.ResourceExhausted, "Failed to allocate ALSA hardware parameters.");
        var hwParams = new HwParams(ptr, pcm.Pointer);
        try
        {
            AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_current(pcm.Pointer, ptr), ErrorKind.UnsupportedConfig, "Failed to read current ALSA hardware parameters.");
            return hwParams;
        }
        catch
        {
            hwParams.Dispose();
            throw;
        }
    }

    public bool SetAccess()
    {
        return AlsaNative.snd_pcm_hw_params_set_access(_pcm, Pointer, PcmAccess.RwInterleaved) >= 0;
    }

    public void RequireAccess()
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_hw_params_set_access(_pcm, Pointer, PcmAccess.RwInterleaved),
            ErrorKind.UnsupportedConfig,
            "Failed to set ALSA interleaved access.");
    }

    public bool SetFormat(PcmFormat format)
    {
        return AlsaNative.snd_pcm_hw_params_set_format(_pcm, Pointer, format) >= 0;
    }

    public void RequireFormat(PcmFormat format)
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_hw_params_set_format(_pcm, Pointer, format),
            ErrorKind.UnsupportedConfig,
            "Failed to set ALSA sample format.");
    }

    public bool TestFormat(PcmFormat format)
    {
        return AlsaNative.snd_pcm_hw_params_test_format(_pcm, Pointer, format) >= 0;
    }

    public void RequireRate(uint rate)
    {
        var dir = 0;
        var localRate = rate;
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_hw_params_set_rate_near(_pcm, Pointer, ref localRate, ref dir),
            ErrorKind.UnsupportedConfig,
            "Failed to set ALSA sample rate.");
    }

    public bool TestRate(uint rate)
    {
        return AlsaNative.snd_pcm_hw_params_test_rate(_pcm, Pointer, rate, 0) >= 0;
    }

    public uint GetRateMin()
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_get_rate_min(Pointer, out var rate, out _), ErrorKind.UnsupportedConfig, "Failed to get ALSA minimum sample rate.");
        return rate;
    }

    public uint GetRateMax()
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_get_rate_max(Pointer, out var rate, out _), ErrorKind.UnsupportedConfig, "Failed to get ALSA maximum sample rate.");
        return rate;
    }

    public bool SetChannels(uint channels)
    {
        return AlsaNative.snd_pcm_hw_params_set_channels(_pcm, Pointer, channels) >= 0;
    }

    public void RequireChannels(uint channels)
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_hw_params_set_channels(_pcm, Pointer, channels),
            ErrorKind.UnsupportedConfig,
            "Failed to set ALSA channel count.");
    }

    public bool TestChannels(uint channels)
    {
        return AlsaNative.snd_pcm_hw_params_test_channels(_pcm, Pointer, channels) >= 0;
    }

    public uint GetChannelsMin()
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_get_channels_min(Pointer, out var channels), ErrorKind.UnsupportedConfig, "Failed to get ALSA minimum channel count.");
        return channels;
    }

    public uint GetChannelsMax()
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_get_channels_max(Pointer, out var channels), ErrorKind.UnsupportedConfig, "Failed to get ALSA maximum channel count.");
        return channels;
    }

    public void RequirePeriodSizeNear(ref ulong frames)
    {
        var dir = 0;
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_hw_params_set_period_size_near(_pcm, Pointer, ref frames, ref dir),
            ErrorKind.UnsupportedConfig,
            "Failed to set ALSA period size.");
    }

    public ulong GetPeriodSize()
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_get_period_size(Pointer, out var frames, out _), ErrorKind.UnsupportedConfig, "Failed to get ALSA period size.");
        return frames;
    }

    public (ulong Min, ulong Max) GetPeriodSizeRange()
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_get_period_size_min(Pointer, out var min, out _), ErrorKind.UnsupportedConfig, "Failed to get ALSA minimum period size.");
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_hw_params_get_period_size_max(Pointer, out var max, out _), ErrorKind.UnsupportedConfig, "Failed to get ALSA maximum period size.");
        return (min, max);
    }

    public void RequireBufferSizeNear(ref ulong frames)
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_hw_params_set_buffer_size_near(_pcm, Pointer, ref frames),
            ErrorKind.UnsupportedConfig,
            "Failed to set ALSA buffer size.");
    }

    public ulong GetBufferSizeMax()
    {
        return AlsaNative.snd_pcm_hw_params_get_buffer_size_max(Pointer, out var frames) >= 0 ? frames : 0;
    }

    public bool CanPause()
    {
        return AlsaNative.snd_pcm_hw_params_can_pause(Pointer) > 0;
    }

    public bool CanResume()
    {
        return AlsaNative.snd_pcm_hw_params_can_resume(Pointer) > 0;
    }

    public bool SupportsAudioTimestampType(PcmAudioTimestampType type)
    {
        return AlsaNative.snd_pcm_hw_params_supports_audio_ts_type(Pointer, type) > 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AlsaNative.snd_pcm_hw_params_free(Pointer);
    }
}

internal sealed class SwParams : IDisposable
{
    private readonly nint _pcm;
    private bool _disposed;

    private SwParams(nint pointer, nint pcm)
    {
        Pointer = pointer;
        _pcm = pcm;
    }

    private nint Pointer { get; }

    public static SwParams Current(PcmHandle pcm)
    {
        AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_sw_params_malloc(out var ptr), ErrorKind.ResourceExhausted, "Failed to allocate ALSA software parameters.");
        var swParams = new SwParams(ptr, pcm.Pointer);
        try
        {
            AlsaNative.ThrowIfFailed(AlsaNative.snd_pcm_sw_params_current(pcm.Pointer, ptr), ErrorKind.UnsupportedConfig, "Failed to initialize ALSA software parameters.");
            return swParams;
        }
        catch
        {
            swParams.Dispose();
            throw;
        }
    }

    public void RequireStartThreshold(ulong frames)
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_sw_params_set_start_threshold(_pcm, Pointer, frames),
            ErrorKind.UnsupportedConfig,
            "Failed to set ALSA start threshold.");
    }

    public void RequireAvailMin(ulong frames)
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_sw_params_set_avail_min(_pcm, Pointer, frames),
            ErrorKind.UnsupportedConfig,
            "Failed to set ALSA avail_min.");
    }

    public void TryEnableMonotonicTimestamp()
    {
        if (AlsaNative.snd_pcm_sw_params_set_tstamp_mode(_pcm, Pointer, PcmTimestampMode.Enable) < 0)
        {
            return;
        }

        if (AlsaNative.snd_pcm_sw_params_set_tstamp_type(_pcm, Pointer, PcmTimestampType.MonotonicRaw) < 0)
        {
            _ = AlsaNative.snd_pcm_sw_params_set_tstamp_type(_pcm, Pointer, PcmTimestampType.Monotonic);
        }
    }

    public void Apply(PcmHandle pcm)
    {
        AlsaNative.ThrowIfFailed(
            AlsaNative.snd_pcm_sw_params(pcm.Pointer, Pointer),
            ErrorKind.UnsupportedConfig,
            "Failed to apply ALSA software parameters.");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AlsaNative.snd_pcm_sw_params_free(Pointer);
    }
}
