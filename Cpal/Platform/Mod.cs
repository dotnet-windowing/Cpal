using Wasapi = Cpal.Backends.Wasapi;
using Alsa = Cpal.Backends.Alsa;

namespace Cpal;

public enum HostId
{
    Wasapi,
    Asio,
    Jack,
    Alsa,
    CoreAudio,
    AAudio,
    WebAudio,
    AudioWorklet,
    PipeWire,
    PulseAudio,
    Custom,
    Null,
}

public static class HostIdExtensions
{
    public static string Name(this HostId hostId)
    {
        return hostId switch
        {
            HostId.Wasapi => "WASAPI",
            HostId.Asio => "ASIO",
            HostId.Jack => "JACK",
            HostId.Alsa => "ALSA",
            HostId.CoreAudio => "CoreAudio",
            HostId.AAudio => "AAudio",
            HostId.WebAudio => "WebAudio",
            HostId.AudioWorklet => "AudioWorklet",
            HostId.PipeWire => "PipeWire",
            HostId.PulseAudio => "PulseAudio",
            HostId.Custom => "Custom",
            HostId.Null => "Null",
            _ => throw new ArgumentOutOfRangeException(nameof(hostId), hostId, null),
        };
    }

    public static string ToDisplayString(this HostId hostId)
    {
        return hostId.Name().ToLowerInvariant();
    }

    public static HostId Parse(string text)
    {
        foreach (var hostId in Platform.AllHosts)
        {
            if (hostId.Name().Equals(text, StringComparison.OrdinalIgnoreCase))
            {
                return hostId;
            }
        }

        throw new CpalException(
            ErrorKind.UnsupportedOperation,
            $"Host '{text}' is not supported on this platform.");
    }
}

public static class Platform
{
    private static readonly HostId[] AllHostIds = [HostId.Wasapi, HostId.Alsa];

    public static IReadOnlyList<HostId> AllHosts => AllHostIds;

    public static IReadOnlyList<HostId> AvailableHosts()
    {
        var hosts = new List<HostId>();

        if (OperatingSystem.IsWindows() && Wasapi.Host.IsAvailable())
        {
            hosts.Add(HostId.Wasapi);
        }

        if (OperatingSystem.IsLinux() && Alsa.Host.IsAvailable())
        {
            hosts.Add(HostId.Alsa);
        }

        return hosts;
    }

    public static Host DefaultHost()
    {
        if (OperatingSystem.IsWindows())
        {
            return new Host(Wasapi.Host.New());
        }

        if (OperatingSystem.IsLinux())
        {
            return new Host(Alsa.Host.New());
        }

        throw new CpalException(ErrorKind.HostUnavailable, "No default audio host is available on this platform.");
    }

    public static Host HostFromId(HostId id)
    {
        return id switch
        {
            HostId.Wasapi when OperatingSystem.IsWindows() => new Host(Wasapi.Host.New()),
            HostId.Alsa when OperatingSystem.IsLinux() => new Host(Alsa.Host.New()),
            _ => throw new CpalException(
                ErrorKind.UnsupportedOperation,
                $"Host '{id.ToDisplayString()}' is not supported on this platform."),
        };
    }
}

public record struct Host : IHost
{
    private const byte InvalidTag = 0;
    private const byte WasapiTag = 1;
    private const byte AlsaTag = 2;

    private byte _tag;
    private Wasapi.Host? _wasapi;
    private Alsa.Host? _alsa;

    public Host(Wasapi.Host value)
    {
        this = default;
        _tag = WasapiTag;
        _wasapi = value ?? throw new ArgumentNullException(nameof(value));
    }

    public Host(Alsa.Host value)
    {
        this = default;
        _tag = AlsaTag;
        _alsa = value ?? throw new ArgumentNullException(nameof(value));
    }

    public HostId Id => _tag switch
    {
        WasapiTag => HostId.Wasapi,
        AlsaTag => HostId.Alsa,
        _ => throw InvalidHost(),
    };

    public bool TryGetValue(out Wasapi.Host? value)
    {
        value = _wasapi;
        return _tag == WasapiTag;
    }

    public bool TryGetValue(out Alsa.Host? value)
    {
        value = _alsa;
        return _tag == AlsaTag;
    }

    public IEnumerable<Device> Devices()
    {
        return _tag switch
        {
            WasapiTag => WasapiHost().Devices().Select(device => new Device(device)),
            AlsaTag => AlsaHost().Devices().Select(device => new Device(device)),
            _ => throw InvalidHost(),
        };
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
        return _tag switch
        {
            WasapiTag => WasapiHost().DeviceById(id) is { } device ? new Device(device) : null,
            AlsaTag => AlsaHost().DeviceById(id) is { } device ? new Device(device) : null,
            _ => throw InvalidHost(),
        };
    }

    IDevice? IHost.DeviceById(DeviceId id)
    {
        return DeviceById(id);
    }

    public Device? DefaultInputDevice()
    {
        return _tag switch
        {
            WasapiTag => WasapiHost().DefaultInputDevice() is { } device ? new Device(device) : null,
            AlsaTag => AlsaHost().DefaultInputDevice() is { } device ? new Device(device) : null,
            _ => throw InvalidHost(),
        };
    }

    IDevice? IHost.DefaultInputDevice()
    {
        return DefaultInputDevice();
    }

    public Device? DefaultOutputDevice()
    {
        return _tag switch
        {
            WasapiTag => WasapiHost().DefaultOutputDevice() is { } device ? new Device(device) : null,
            AlsaTag => AlsaHost().DefaultOutputDevice() is { } device ? new Device(device) : null,
            _ => throw InvalidHost(),
        };
    }

    IDevice? IHost.DefaultOutputDevice()
    {
        return DefaultOutputDevice();
    }

    private Wasapi.Host WasapiHost()
    {
        if (_tag == WasapiTag && _wasapi is not null)
        {
            return _wasapi;
        }

        throw InvalidHost();
    }

    private Alsa.Host AlsaHost()
    {
        if (_tag == AlsaTag && _alsa is not null)
        {
            return _alsa;
        }

        throw InvalidHost();
    }

    private static CpalException InvalidHost()
    {
        return new CpalException(ErrorKind.InvalidInput, "Host is not initialized.");
    }
}

public record struct Device : IDevice
{
    private const byte InvalidTag = 0;
    private const byte WasapiTag = 1;
    private const byte AlsaTag = 2;

    private byte _tag;
    private Wasapi.Device? _wasapi;
    private Alsa.Device? _alsa;

    public Device(Wasapi.Device value)
    {
        this = default;
        _tag = WasapiTag;
        _wasapi = value ?? throw new ArgumentNullException(nameof(value));
    }

    public Device(Alsa.Device value)
    {
        this = default;
        _tag = AlsaTag;
        _alsa = value ?? throw new ArgumentNullException(nameof(value));
    }

    public bool TryGetValue(out Wasapi.Device? value)
    {
        value = _wasapi;
        return _tag == WasapiTag;
    }

    public bool TryGetValue(out Alsa.Device? value)
    {
        value = _alsa;
        return _tag == AlsaTag;
    }

    public DeviceDescription Description()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().Description(),
            AlsaTag => AlsaDevice().Description(),
            _ => throw InvalidDevice(),
        };
    }

    public DeviceId Id()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().Id(),
            AlsaTag => AlsaDevice().Id(),
            _ => throw InvalidDevice(),
        };
    }

    public bool SupportsInput()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().SupportsInput(),
            AlsaTag => AlsaDevice().SupportsInput(),
            _ => throw InvalidDevice(),
        };
    }

    public bool SupportsOutput()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().SupportsOutput(),
            AlsaTag => AlsaDevice().SupportsOutput(),
            _ => throw InvalidDevice(),
        };
    }

    public IEnumerable<SupportedStreamConfigRange> SupportedInputConfigs()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().SupportedInputConfigs(),
            AlsaTag => AlsaDevice().SupportedInputConfigs(),
            _ => throw InvalidDevice(),
        };
    }

    public IEnumerable<SupportedStreamConfigRange> SupportedOutputConfigs()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().SupportedOutputConfigs(),
            AlsaTag => AlsaDevice().SupportedOutputConfigs(),
            _ => throw InvalidDevice(),
        };
    }

    public SupportedStreamConfig DefaultInputConfig()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().DefaultInputConfig(),
            AlsaTag => AlsaDevice().DefaultInputConfig(),
            _ => throw InvalidDevice(),
        };
    }

    public SupportedStreamConfig DefaultOutputConfig()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().DefaultOutputConfig(),
            AlsaTag => AlsaDevice().DefaultOutputConfig(),
            _ => throw InvalidDevice(),
        };
    }

    public Stream BuildInputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null)
    {
        return _tag switch
        {
            WasapiTag => new Stream(WasapiDevice().BuildInputStreamRaw(
                config,
                sampleFormat,
                dataCallback,
                errorCallback,
                timeout)),
            AlsaTag => new Stream(AlsaDevice().BuildInputStreamRaw(
                config,
                sampleFormat,
                dataCallback,
                errorCallback,
                timeout)),
            _ => throw InvalidDevice(),
        };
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

    public Stream BuildOutputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null)
    {
        return _tag switch
        {
            WasapiTag => new Stream(WasapiDevice().BuildOutputStreamRaw(
                config,
                sampleFormat,
                dataCallback,
                errorCallback,
                timeout)),
            AlsaTag => new Stream(AlsaDevice().BuildOutputStreamRaw(
                config,
                sampleFormat,
                dataCallback,
                errorCallback,
                timeout)),
            _ => throw InvalidDevice(),
        };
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

    public bool Equals(IDevice? other)
    {
        return other is not null && Id().Equals(other.Id());
    }

    public override string ToString()
    {
        return _tag switch
        {
            WasapiTag => WasapiDevice().ToString(),
            AlsaTag => AlsaDevice().ToString(),
            _ => "<invalid device>",
        };
    }

    private Wasapi.Device WasapiDevice()
    {
        if (_tag == WasapiTag && _wasapi is not null)
        {
            return _wasapi;
        }

        throw InvalidDevice();
    }

    private Alsa.Device AlsaDevice()
    {
        if (_tag == AlsaTag && _alsa is not null)
        {
            return _alsa;
        }

        throw InvalidDevice();
    }

    private static CpalException InvalidDevice()
    {
        return new CpalException(ErrorKind.InvalidInput, "Device is not initialized.");
    }
}

public record struct Stream : IStream
{
    private const byte InvalidTag = 0;
    private const byte WasapiTag = 1;
    private const byte AlsaTag = 2;

    private byte _tag;
    private Wasapi.Stream? _wasapi;
    private Alsa.Stream? _alsa;

    public Stream(Wasapi.Stream value)
    {
        this = default;
        _tag = WasapiTag;
        _wasapi = value ?? throw new ArgumentNullException(nameof(value));
    }

    public Stream(Alsa.Stream value)
    {
        this = default;
        _tag = AlsaTag;
        _alsa = value ?? throw new ArgumentNullException(nameof(value));
    }

    public bool TryGetValue(out Wasapi.Stream? value)
    {
        value = _wasapi;
        return _tag == WasapiTag;
    }

    public bool TryGetValue(out Alsa.Stream? value)
    {
        value = _alsa;
        return _tag == AlsaTag;
    }

    public void Play()
    {
        switch (_tag)
        {
            case WasapiTag:
                WasapiStream().Play();
                break;
            case AlsaTag:
                AlsaStream().Play();
                break;
            default:
                throw InvalidStream();
        }
    }

    public void Pause()
    {
        switch (_tag)
        {
            case WasapiTag:
                WasapiStream().Pause();
                break;
            case AlsaTag:
                AlsaStream().Pause();
                break;
            default:
                throw InvalidStream();
        }
    }

    public uint BufferSize()
    {
        return _tag switch
        {
            WasapiTag => WasapiStream().BufferSize(),
            AlsaTag => AlsaStream().BufferSize(),
            _ => throw InvalidStream(),
        };
    }

    public StreamInstant Now()
    {
        return _tag switch
        {
            WasapiTag => WasapiStream().Now(),
            AlsaTag => AlsaStream().Now(),
            _ => throw InvalidStream(),
        };
    }

    public void Dispose()
    {
        switch (_tag)
        {
            case WasapiTag:
                WasapiStream().Dispose();
                break;
            case AlsaTag:
                AlsaStream().Dispose();
                break;
        }
    }

    private Wasapi.Stream WasapiStream()
    {
        if (_tag == WasapiTag && _wasapi is not null)
        {
            return _wasapi;
        }

        throw InvalidStream();
    }

    private Alsa.Stream AlsaStream()
    {
        if (_tag == AlsaTag && _alsa is not null)
        {
            return _alsa;
        }

        throw InvalidStream();
    }

    private static CpalException InvalidStream()
    {
        return new CpalException(ErrorKind.InvalidInput, "Stream is not initialized.");
    }
}
