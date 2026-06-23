namespace Cpal.Backends.Wasapi;

public sealed class Host : IHost
{
    private Host()
    {
    }

    public static bool IsAvailable()
    {
        return OperatingSystem.IsWindows();
    }

    public static Host New()
    {
        if (!IsAvailable())
        {
            throw new CpalException(ErrorKind.HostUnavailable, "WASAPI is only available on Windows.");
        }

        return new Host();
    }

    public IEnumerable<Device> Devices()
    {
        foreach (var endpoint in Com.EnumerateEndpoints(DataFlow.Render))
        {
            yield return new Device(endpoint);
        }

        foreach (var endpoint in Com.EnumerateEndpoints(DataFlow.Capture))
        {
            yield return new Device(endpoint);
        }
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
        if (id.Host != HostId.Wasapi)
        {
            return null;
        }

        return Devices().FirstOrDefault(device => device.Id().Equals(id));
    }

    IDevice? IHost.DeviceById(DeviceId id)
    {
        return DeviceById(id);
    }

    public Device? DefaultInputDevice()
    {
        var endpoint = Com.DefaultEndpoint(DataFlow.Capture);
        return endpoint is null ? null : Device.DefaultInput();
    }

    IDevice? IHost.DefaultInputDevice()
    {
        return DefaultInputDevice();
    }

    public Device? DefaultOutputDevice()
    {
        var endpoint = Com.DefaultEndpoint(DataFlow.Render);
        return endpoint is null ? null : Device.DefaultOutput();
    }

    IDevice? IHost.DefaultOutputDevice()
    {
        return DefaultOutputDevice();
    }
}

public sealed class Device : IDevice
{
    private enum DeviceHandleKind
    {
        Specific,
        DefaultInput,
        DefaultOutput,
    }

    private readonly DeviceHandleKind _handleKind;
    private readonly EndpointInfo _endpoint;

    internal Device(EndpointInfo endpoint)
    {
        _handleKind = DeviceHandleKind.Specific;
        _endpoint = endpoint;
    }

    private Device(DeviceHandleKind handleKind)
    {
        _handleKind = handleKind;
        _endpoint = default;
    }

    internal static Device DefaultInput()
    {
        return new Device(DeviceHandleKind.DefaultInput);
    }

    internal static Device DefaultOutput()
    {
        return new Device(DeviceHandleKind.DefaultOutput);
    }

    public DeviceDescription Description()
    {
        var endpoint = ResolveEndpoint();
        var builder = new DeviceDescriptionBuilder(endpoint.Name)
            .Direction(Direction)
            .DeviceType(endpoint.DeviceType)
            .InterfaceType(endpoint.InterfaceType)
            .Address(endpoint.Id);

        if (!string.IsNullOrWhiteSpace(endpoint.Manufacturer))
        {
            builder.Manufacturer(endpoint.Manufacturer);
        }

        if (!string.IsNullOrWhiteSpace(endpoint.Driver))
        {
            builder.Driver(endpoint.Driver);
        }

        return builder.Build();
    }

    public DeviceId Id()
    {
        return new DeviceId(HostId.Wasapi, ResolveEndpoint().Id);
    }

    public bool SupportsInput()
    {
        return Flow == DataFlow.Capture;
    }

    public bool SupportsOutput()
    {
        return Flow == DataFlow.Render;
    }

    public IEnumerable<SupportedStreamConfigRange> SupportedInputConfigs()
    {
        if (!SupportsInput())
        {
            return [];
        }

        return Com.SupportedStreamConfigs(ResolveEndpoint().Id, Flow);
    }

    public IEnumerable<SupportedStreamConfigRange> SupportedOutputConfigs()
    {
        if (!SupportsOutput())
        {
            return [];
        }

        return Com.SupportedStreamConfigs(ResolveEndpoint().Id, Flow);
    }

    public SupportedStreamConfig DefaultInputConfig()
    {
        if (!SupportsInput())
        {
            throw new CpalException(ErrorKind.UnsupportedOperation, "WASAPI endpoint does not support input streams.");
        }

        return Com.DefaultStreamConfig(ResolveEndpoint().Id);
    }

    public SupportedStreamConfig DefaultOutputConfig()
    {
        if (!SupportsOutput())
        {
            throw new CpalException(ErrorKind.UnsupportedOperation, "WASAPI endpoint does not support output streams.");
        }

        return Com.DefaultStreamConfig(ResolveEndpoint().Id);
    }

    public Stream BuildInputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null)
    {
        var flow = Flow;
        if (flow is not (DataFlow.Capture or DataFlow.Render))
        {
            throw new CpalException(ErrorKind.UnsupportedOperation, "WASAPI endpoint does not support input streams.");
        }

        var runtime = IsDefault
            ? Com.BuildDefaultInputStream(flow, config, sampleFormat, dataCallback, errorCallback, timeout)
            : Com.BuildInputStream(ResolveEndpoint().Id, flow, config, sampleFormat, dataCallback, errorCallback);

        return new Stream(runtime);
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
        if (!SupportsOutput())
        {
            throw new CpalException(ErrorKind.UnsupportedOperation, "WASAPI endpoint does not support output streams.");
        }

        var runtime = IsDefault
            ? Com.BuildDefaultOutputStream(config, sampleFormat, dataCallback, errorCallback, timeout)
            : Com.BuildOutputStream(ResolveEndpoint().Id, config, sampleFormat, dataCallback, errorCallback);

        return new Stream(runtime);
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
        if (other is null)
        {
            return false;
        }

        if (other is Device device)
        {
            return EqualsDevice(device);
        }

        try
        {
            return Id().Equals(other.Id());
        }
        catch (CpalException)
        {
            return false;
        }
    }

    public override bool Equals(object? obj)
    {
        return obj is Device device && EqualsDevice(device);
    }

    public override int GetHashCode()
    {
        return _handleKind == DeviceHandleKind.Specific
            ? HashCode.Combine(_handleKind, _endpoint.Id, _endpoint.Flow)
            : _handleKind.GetHashCode();
    }

    public override string ToString()
    {
        try
        {
            return ResolveEndpoint().Name;
        }
        catch (CpalException)
        {
            return _handleKind switch
            {
                DeviceHandleKind.DefaultInput => "Default WASAPI input",
                DeviceHandleKind.DefaultOutput => "Default WASAPI output",
                _ => "WASAPI device",
            };
        }
    }

    private bool IsDefault => _handleKind is DeviceHandleKind.DefaultInput or DeviceHandleKind.DefaultOutput;

    private DataFlow Flow => _handleKind switch
    {
        DeviceHandleKind.DefaultInput => DataFlow.Capture,
        DeviceHandleKind.DefaultOutput => DataFlow.Render,
        _ => _endpoint.Flow,
    };

    private DeviceDirection Direction => Flow switch
    {
        DataFlow.Capture => DeviceDirection.Input,
        DataFlow.Render => DeviceDirection.Output,
        _ => DeviceDirection.Unknown,
    };

    private EndpointInfo ResolveEndpoint()
    {
        if (_handleKind == DeviceHandleKind.Specific)
        {
            return _endpoint;
        }

        return Com.DefaultEndpoint(Flow)
            ?? throw new CpalException(ErrorKind.DeviceNotAvailable, "Default WASAPI endpoint is not available.");
    }

    private bool EqualsDevice(Device other)
    {
        if (_handleKind != other._handleKind)
        {
            return false;
        }

        return _handleKind != DeviceHandleKind.Specific
            || (_endpoint.Id == other._endpoint.Id && _endpoint.Flow == other._endpoint.Flow);
    }
}

public sealed class Stream : IStream
{
    private readonly Com.StreamRuntime _runtime;

    internal Stream(Com.StreamRuntime runtime)
    {
        _runtime = runtime;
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
