namespace Cpal;

public delegate void InputDataCallback<TSample>(ReadOnlySpan<TSample> data, InputCallbackInfo info)
    where TSample : unmanaged;

public delegate void OutputDataCallback<TSample>(Span<TSample> data, OutputCallbackInfo info)
    where TSample : unmanaged;

public delegate void RawInputDataCallback(Data data, InputCallbackInfo info);

public delegate void RawOutputDataCallback(Data data, OutputCallbackInfo info);

public delegate void StreamErrorCallback(CpalException error);

public interface IHost
{
    IEnumerable<IDevice> Devices();

    IDevice? DeviceById(DeviceId id)
    {
        foreach (var device in Devices())
        {
            try
            {
                if (device.Id().Equals(id))
                {
                    return device;
                }
            }
            catch (CpalException)
            {
            }
        }

        return null;
    }

    IDevice? DefaultInputDevice();

    IDevice? DefaultOutputDevice();

    IEnumerable<IDevice> InputDevices()
    {
        return Devices().Where(device => device.SupportsInput());
    }

    IEnumerable<IDevice> OutputDevices()
    {
        return Devices().Where(device => device.SupportsOutput());
    }
}

public interface IDevice : IEquatable<IDevice>
{
    DeviceDescription Description();

    DeviceId Id();

    bool SupportsInput()
    {
        try
        {
            return SupportedInputConfigs().Any();
        }
        catch (CpalException)
        {
            return false;
        }
    }

    bool SupportsOutput()
    {
        try
        {
            return SupportedOutputConfigs().Any();
        }
        catch (CpalException)
        {
            return false;
        }
    }

    IEnumerable<SupportedStreamConfigRange> SupportedInputConfigs();

    IEnumerable<SupportedStreamConfigRange> SupportedOutputConfigs();

    SupportedStreamConfig DefaultInputConfig();

    SupportedStreamConfig DefaultOutputConfig();

    IStream BuildInputStream<TSample>(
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

    IStream BuildOutputStream<TSample>(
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

    IStream BuildInputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null);

    IStream BuildOutputStreamRaw(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? timeout = null);
}

public interface IStream : IDisposable
{
    void Play();

    void Pause();

    uint BufferSize();

    StreamInstant Now();
}
