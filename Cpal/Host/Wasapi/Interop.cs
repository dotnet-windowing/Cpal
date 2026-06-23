using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Collections.Concurrent;

namespace Cpal.Backends.Wasapi;

internal enum DataFlow
{
    Render = 0,
    Capture = 1,
    All = 2,
}

internal enum Role
{
    Console = 0,
    Multimedia = 1,
    Communications = 2,
}

[Flags]
internal enum DeviceState : uint
{
    Active = 0x00000001,
    Disabled = 0x00000002,
    NotPresent = 0x00000004,
    Unplugged = 0x00000008,
    All = 0x0000000F,
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;

    public PropertyKey(Guid formatId, uint propertyId)
    {
        FormatId = formatId;
        PropertyId = propertyId;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public ushort VarType;
    private readonly ushort _reserved1;
    private readonly ushort _reserved2;
    private readonly ushort _reserved3;
    private readonly nint _pointerValue;
    private readonly nint _pointerValue2;

    public string? AsString()
    {
        const ushort vtLpWStr = 31;
        return VarType == vtLpWStr && _pointerValue != 0
            ? Marshal.PtrToStringUni(_pointerValue)
            : null;
    }

    public uint? AsUInt32()
    {
        const ushort vtUi4 = 19;
        return VarType == vtUi4
            ? unchecked((uint)_pointerValue.ToInt64())
            : null;
    }
}

internal readonly record struct EndpointInfo(
    string Id,
    string Name,
    DataFlow Flow,
    string? Manufacturer,
    string? Driver,
    DeviceType DeviceType,
    InterfaceType InterfaceType);

internal static unsafe class Com
{
    private const ushort WaveFormatPcm = 0x0001;
    private const ushort WaveFormatIeeeFloat = 0x0003;
    private const ushort WaveFormatExtensible = 0xFFFE;
    private const int AudClntShareModeShared = 0;
    private const uint AudClntStreamFlagsLoopback = 0x00020000;
    private const uint AudClntStreamFlagsEventCallback = 0x00040000;
    private const uint AudClntStreamFlagsSrcDefaultQuality = 0x08000000;
    private const uint AudClntStreamFlagsAutoConvertPcm = 0x80000000;
    private const uint AudClntBufferFlagsSilent = 0x00000002;
    private const uint OutputMinSampleRate = 8_000;
    private const uint OutputMaxSampleRate = 384_000;
    private const uint Infinite = 0xFFFFFFFF;
    private const uint WaitObject0 = 0x00000000;
    private const uint WaitTimeout = 0x00000102;
    private const uint WaitFailed = 0xFFFFFFFF;
    private const int SFalse = 1;
    private const int EFail = unchecked((int)0x80004005);
    private const int ENotFound = unchecked((int)0x80070490);
    private const int RpcEChangedMode = unchecked((int)0x80010106);
    private const int ENoInterface = unchecked((int)0x80004002);
    private const int AudClntENotInitialized = unchecked((int)0x88890001);
    private const int AudClntEAlreadyInitialized = unchecked((int)0x88890002);
    private const int AudClntEWrongEndpointType = unchecked((int)0x88890003);
    private const int AudClntEDeviceInvalidated = unchecked((int)0x88890004);
    private const int AudClntENotStopped = unchecked((int)0x88890005);
    private const int AudClntEUnsupportedFormat = unchecked((int)0x88890008);
    private const int AudClntEDeviceInUse = unchecked((int)0x8889000A);
    private const int AudClntEExclusiveModeNotAllowed = unchecked((int)0x8889000E);
    private const int AudClntEEndpointCreateFailed = unchecked((int)0x8889000F);
    private const int AudClntEServiceNotRunning = unchecked((int)0x88890010);
    private const int AudClntEExclusiveModeOnly = unchecked((int)0x88890012);
    private const int AudClntEBufferSizeError = unchecked((int)0x88890016);
    private const int AudClntEBufferSizeNotAligned = unchecked((int)0x88890019);
    private const int AudClntEInvalidDevicePeriod = unchecked((int)0x88890020);
    private const int AudClntEResourcesInvalidated = unchecked((int)0x88890026);
    private const uint ClsCtxInprocServer = 0x1;
    private const uint ClsCtxAll = 0x17;
    private const uint CoInitMultithreaded = 0x0;
    private const uint StgmRead = 0x00000000;
    private const uint KsAudioSpeakerDirectOut = 0;

    private static readonly Guid IUnknownIid = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IAgileObjectIid = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
    private static readonly Guid MmDeviceEnumeratorClsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid ImmDeviceEnumeratorIid = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid ImmNotificationClientIid = new("7991EEC9-7E89-4D85-8390-6C703CEC60C0");
    private static readonly Guid IAudioClientIid = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IAudioClient2Iid = new("726778CD-F60A-4EDA-82DE-E47610CD78AA");
    private static readonly Guid IAudioRenderClientIid = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
    private static readonly Guid IAudioCaptureClientIid = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    private static readonly Guid IAudioClockIid = new("CD63314F-3FBA-4A1B-812C-EF96358728E7");
    private static readonly Guid IActivateAudioInterfaceCompletionHandlerIid = new("41D949AB-9862-444A-80F6-C261334DA5EB");
    private static readonly Guid DevinterfaceAudioRender = new("E6327CAD-DCEC-4949-AE8A-991E976A79D2");
    private static readonly Guid DevinterfaceAudioCapture = new("2EEF81BE-33FA-4800-9670-1CD474972C3F");
    private static readonly Guid KsDataFormatSubtypePcm = new("00000001-0000-0010-8000-00AA00389B71");
    private static readonly Guid KsDataFormatSubtypeIeeeFloat = new("00000003-0000-0010-8000-00AA00389B71");
    private static readonly PropertyKey PKeyDeviceDeviceDesc = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 2);
    private static readonly PropertyKey PKeyDeviceManufacturer = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 13);
    private static readonly PropertyKey PKeyDeviceFriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    private static readonly PropertyKey PKeyDeviceEnumeratorName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 24);
    private static readonly PropertyKey PKeyDeviceInterfaceFriendlyName = new(new Guid("026E516E-B814-414B-83CD-856D6FEF4822"), 2);
    private static readonly PropertyKey PKeyAudioEndpointFormFactor = new(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0);
    private static readonly PropertyKey PKeyAudioEndpointJackSubType = new(new Guid("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 8);
    private static readonly SampleFormat[] WaveFormatExtensibleSampleFormats =
    [
        SampleFormat.U8,
        SampleFormat.I16,
        SampleFormat.I24,
        SampleFormat.I32,
        SampleFormat.I64,
        SampleFormat.F32,
        SampleFormat.F64,
    ];

    public static bool IsNotFound(int hresult)
    {
        return hresult == ENotFound;
    }

    public static IReadOnlyList<EndpointInfo> EnumerateEndpoints(DataFlow flow)
    {
        using var apartment = ComApartment.Enter();
        using var enumerator = CreateDeviceEnumerator();
        MmDeviceCollection collection = default;

        try
        {
            ThrowIfFailed(
                enumerator.EnumAudioEndpoints(flow, DeviceState.Active, out collection),
                ErrorKind.BackendError,
                "Failed to enumerate WASAPI audio endpoints.");

            ThrowIfFailed(
                collection.GetCount(out var count),
                ErrorKind.BackendError,
                "Failed to count WASAPI audio endpoints.");

            var endpoints = new List<EndpointInfo>((int)count);
            for (uint index = 0; index < count; index++)
            {
                MmDevice device = default;
                try
                {
                    ThrowIfFailed(
                        collection.Item(index, out device),
                        ErrorKind.BackendError,
                        "Failed to read WASAPI audio endpoint.");

                    endpoints.Add(ReadEndpointInfo(device, flow));
                }
                finally
                {
                    device.Dispose();
                }
            }

            return endpoints;
        }
        finally
        {
            collection.Dispose();
        }
    }

    public static EndpointInfo? DefaultEndpoint(DataFlow flow)
    {
        using var apartment = ComApartment.Enter();
        using var enumerator = CreateDeviceEnumerator();
        MmDevice device = default;

        try
        {
            var hresult = enumerator.GetDefaultAudioEndpoint(flow, Role.Console, out device);
            if (IsNotFound(hresult))
            {
                return null;
            }

            ThrowIfFailed(
                hresult,
                ErrorKind.DeviceNotAvailable,
                "Failed to get default WASAPI audio endpoint.");

            return ReadEndpointInfo(device, flow);
        }
        finally
        {
            device.Dispose();
        }
    }

    public static SupportedStreamConfig DefaultStreamConfig(string deviceId)
    {
        using var apartment = ComApartment.Enter();
        using var audioClient = ActivateAudioClient(deviceId);
        using var mixFormat = audioClient.GetMixFormat();

        var config = FormatFromWaveFormat(mixFormat.Pointer, audioClient)
            ?? throw new CpalException(
                ErrorKind.UnsupportedConfig,
                "Device audio format could not be mapped to a supported format.");

        if (config.BufferSize.TryGetValue(out SupportedBufferSize.Unknown _)
            && audioClient.GetDevicePeriod(out var defaultPeriodHns, out _) >= 0
            && defaultPeriodHns > 0)
        {
            var frames = BufferDurationToFrames(defaultPeriodHns, config.SampleRate);
            config = config with
            {
                BufferSize = SupportedBufferSize.RangeValue(frames, frames),
            };
        }

        return config;
    }

    public static IReadOnlyList<SupportedStreamConfigRange> SupportedStreamConfigs(string deviceId, DataFlow flow)
    {
        using var apartment = ComApartment.Enter();
        using var audioClient = ActivateAudioClient(deviceId);
        using var mixFormat = audioClient.GetMixFormat();

        if (!audioClient.IsFormatSupported((WaveFormatEx*)mixFormat.Pointer))
        {
            throw new CpalException(
                ErrorKind.UnsupportedConfig,
                "Could not determine support for default audio format.");
        }

        var defaultConfig = FormatFromWaveFormat(mixFormat.Pointer, audioClient)
            ?? throw new CpalException(
                ErrorKind.UnsupportedConfig,
                "Default audio format could not be mapped to a supported configuration.");

        var isOutput = flow == DataFlow.Render;
        var sampleRates = new List<uint>();
        foreach (var sampleRate in CpalConstants.CommonSampleRates)
        {
            if (!isOutput || sampleRate is >= OutputMinSampleRate and <= OutputMaxSampleRate)
            {
                sampleRates.Add(sampleRate);
            }
        }

        if (!sampleRates.Contains(defaultConfig.SampleRate))
        {
            sampleRates.Add(defaultConfig.SampleRate);
        }

        var defaultPeriodHns = 0L;
        if (audioClient.GetDevicePeriod(out var period, out _) >= 0 && period > 0)
        {
            defaultPeriodHns = period;
        }

        var supportedConfigs = new List<SupportedStreamConfigRange>();
        foreach (var sampleRate in sampleRates)
        {
            var bufferSize = defaultConfig.BufferSize;
            if (bufferSize.TryGetValue(out SupportedBufferSize.Unknown _) && defaultPeriodHns > 0)
            {
                var frames = BufferDurationToFrames(defaultPeriodHns, sampleRate);
                bufferSize = SupportedBufferSize.RangeValue(frames, frames);
            }

            foreach (var sampleFormat in WaveFormatExtensibleSampleFormats)
            {
                if (!TryConfigToWaveFormatExtensible(
                        new StreamConfig(defaultConfig.Channels, sampleRate, BufferSize.DefaultValue),
                        sampleFormat,
                        out var waveFormat))
                {
                    continue;
                }

                var usable = isOutput || audioClient.IsFormatSupported(&waveFormat.Format);
                if (!usable)
                {
                    continue;
                }

                supportedConfigs.Add(new SupportedStreamConfigRange(
                    defaultConfig.Channels,
                    sampleRate,
                    sampleRate,
                    bufferSize,
                    sampleFormat));
            }
        }

        return supportedConfigs;
    }

    public static StreamRuntime BuildOutputStream(
        string deviceId,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback)
    {
        return BuildOutputStreamCore(
            deviceId,
            useDefaultDevice: false,
            activationTimeout: null,
            config,
            sampleFormat,
            dataCallback,
            errorCallback);
    }

    public static StreamRuntime BuildDefaultOutputStream(
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? activationTimeout)
    {
        return BuildOutputStreamCore(
            deviceId: null,
            useDefaultDevice: true,
            activationTimeout,
            config,
            sampleFormat,
            dataCallback,
            errorCallback);
    }

    private static StreamRuntime BuildOutputStreamCore(
        string? deviceId,
        bool useDefaultDevice,
        TimeSpan? activationTimeout,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawOutputDataCallback dataCallback,
        StreamErrorCallback errorCallback)
    {
        ValidateStreamConfig(config);

        if (!TryConfigToWaveFormatExtensible(config, sampleFormat, out var waveFormat))
        {
            throw new CpalException(
                ErrorKind.UnsupportedConfig,
                "Stream configuration could not be converted to a compatible WASAPI format.");
        }

        var apartment = ComApartment.Enter();
        AudioClient audioClient = default;
        AudioRenderClient renderClient = default;
        AudioClock audioClock = default;
        var audioEvent = nint.Zero;
        DefaultDeviceMonitor? defaultDeviceMonitor = null;

        try
        {
            audioClient = useDefaultDevice
                ? ActivateDefaultAudioClient(DataFlow.Render, activationTimeout)
                : ActivateAudioClient(deviceId!);
            if (!audioClient.IsFormatSupported(&waveFormat.Format))
            {
                throw new CpalException(ErrorKind.UnsupportedConfig, "Stream configuration is not supported in shared mode.");
            }

            var flags = AudClntStreamFlagsEventCallback
                | AudClntStreamFlagsSrcDefaultQuality
                | AudClntStreamFlagsAutoConvertPcm;

            audioClient.Initialize(
                AudClntShareModeShared,
                flags,
                BufferSizeToDuration(config.BufferSize, config.SampleRate),
                0,
                &waveFormat.Format);

            audioEvent = CreateAutoResetEvent();
            audioClient.SetEventHandle(audioEvent);
            var maxFramesInBuffer = audioClient.GetBufferSize();
            var periodFrames = SharedModePeriodFrames(audioClient, config.SampleRate, maxFramesInBuffer);
            renderClient = audioClient.GetRenderClient();
            audioClock = audioClient.GetAudioClock();
            var streamLatency = audioClient.GetStreamLatency();
            defaultDeviceMonitor = useDefaultDevice ? DefaultDeviceMonitor.Create(DataFlow.Render) : null;

            var runtime = StreamRuntime.CreateOutput(
                audioClient,
                renderClient,
                audioClock,
                audioEvent,
                maxFramesInBuffer,
                periodFrames,
                waveFormat.Format.BlockAlign,
                config,
                sampleFormat,
                streamLatency,
                dataCallback,
                errorCallback,
                defaultDeviceMonitor);

            audioClient = default;
            renderClient = default;
            audioClock = default;
            audioEvent = 0;
            defaultDeviceMonitor = null;
            return runtime;
        }
        finally
        {
            if (audioEvent != 0)
            {
                CloseHandle(audioEvent);
            }

            audioClock.Dispose();
            renderClient.Dispose();
            audioClient.Dispose();
            defaultDeviceMonitor?.Dispose();
            apartment.Dispose();
        }
    }

    public static StreamRuntime BuildInputStream(
        string deviceId,
        DataFlow flow,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback)
    {
        return BuildInputStreamCore(
            deviceId,
            useDefaultDevice: false,
            activationTimeout: null,
            flow,
            config,
            sampleFormat,
            dataCallback,
            errorCallback);
    }

    public static StreamRuntime BuildDefaultInputStream(
        DataFlow flow,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback,
        TimeSpan? activationTimeout)
    {
        return BuildInputStreamCore(
            deviceId: null,
            useDefaultDevice: true,
            activationTimeout,
            flow,
            config,
            sampleFormat,
            dataCallback,
            errorCallback);
    }

    private static StreamRuntime BuildInputStreamCore(
        string? deviceId,
        bool useDefaultDevice,
        TimeSpan? activationTimeout,
        DataFlow flow,
        StreamConfig config,
        SampleFormat sampleFormat,
        RawInputDataCallback dataCallback,
        StreamErrorCallback errorCallback)
    {
        ValidateStreamConfig(config);

        if (!TryConfigToWaveFormatExtensible(config, sampleFormat, out var waveFormat))
        {
            throw new CpalException(
                ErrorKind.UnsupportedConfig,
                "Stream configuration could not be converted to a compatible WASAPI format.");
        }

        var apartment = ComApartment.Enter();
        AudioClient audioClient = default;
        AudioCaptureClient captureClient = default;
        AudioClock audioClock = default;
        var audioEvent = nint.Zero;
        DefaultDeviceMonitor? defaultDeviceMonitor = null;

        try
        {
            audioClient = useDefaultDevice
                ? ActivateDefaultAudioClient(flow, activationTimeout)
                : ActivateAudioClient(deviceId!);
            if (!audioClient.IsFormatSupported(&waveFormat.Format))
            {
                throw new CpalException(ErrorKind.UnsupportedConfig, "Stream configuration is not supported in shared mode.");
            }

            var flags = AudClntStreamFlagsEventCallback;
            if (flow == DataFlow.Render)
            {
                flags |= AudClntStreamFlagsLoopback;
            }

            audioClient.Initialize(
                AudClntShareModeShared,
                flags,
                BufferSizeToDuration(config.BufferSize, config.SampleRate),
                0,
                &waveFormat.Format);

            audioEvent = CreateAutoResetEvent();
            audioClient.SetEventHandle(audioEvent);
            var maxFramesInBuffer = audioClient.GetBufferSize();
            var periodFrames = SharedModePeriodFrames(audioClient, config.SampleRate, maxFramesInBuffer);
            captureClient = audioClient.GetCaptureClient();
            audioClock = audioClient.GetAudioClock();
            var streamLatency = audioClient.GetStreamLatency();
            defaultDeviceMonitor = useDefaultDevice ? DefaultDeviceMonitor.Create(flow) : null;

            var runtime = StreamRuntime.CreateInput(
                audioClient,
                captureClient,
                audioClock,
                audioEvent,
                maxFramesInBuffer,
                periodFrames,
                waveFormat.Format.BlockAlign,
                config,
                sampleFormat,
                streamLatency,
                dataCallback,
                errorCallback,
                defaultDeviceMonitor);

            audioClient = default;
            captureClient = default;
            audioClock = default;
            audioEvent = 0;
            defaultDeviceMonitor = null;
            return runtime;
        }
        finally
        {
            if (audioEvent != 0)
            {
                CloseHandle(audioEvent);
            }

            audioClock.Dispose();
            captureClient.Dispose();
            audioClient.Dispose();
            defaultDeviceMonitor?.Dispose();
            apartment.Dispose();
        }
    }

    public static void ThrowIfFailed(int hresult, ErrorKind kind, string message)
    {
        if (hresult >= 0)
        {
            return;
        }

        var mappedKind = MapWasapiErrorKind(hresult, kind);
        var inner = Marshal.GetExceptionForHR(hresult);
        throw inner is null
            ? new CpalException(mappedKind, $"{message} HRESULT=0x{hresult:X8}.")
            : new CpalException(mappedKind, $"{message} {inner.Message}", inner);
    }

    private static ErrorKind MapWasapiErrorKind(int hresult, ErrorKind fallback)
    {
        return hresult switch
        {
            AudClntEServiceNotRunning => ErrorKind.HostUnavailable,
            AudClntEDeviceInvalidated or AudClntEEndpointCreateFailed => ErrorKind.DeviceNotAvailable,
            AudClntEDeviceInUse => ErrorKind.DeviceBusy,
            AudClntEResourcesInvalidated => ErrorKind.StreamInvalidated,
            AudClntEUnsupportedFormat
                or AudClntEBufferSizeNotAligned
                or AudClntEBufferSizeError
                or AudClntEInvalidDevicePeriod
                or AudClntEExclusiveModeOnly
                or AudClntEExclusiveModeNotAllowed => ErrorKind.UnsupportedConfig,
            AudClntEWrongEndpointType
                or AudClntEAlreadyInitialized
                or AudClntENotInitialized
                or AudClntENotStopped => ErrorKind.UnsupportedOperation,
            _ => fallback,
        };
    }

    private static MmDeviceEnumerator CreateDeviceEnumerator()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new CpalException(ErrorKind.HostUnavailable, "WASAPI is only available on Windows.");
        }

        var clsid = MmDeviceEnumeratorClsid;
        var iid = ImmDeviceEnumeratorIid;

        ThrowIfFailed(
            CoCreateInstance(ref clsid, 0, ClsCtxInprocServer, ref iid, out var raw),
            ErrorKind.HostUnavailable,
            "Failed to create WASAPI device enumerator.");

        return new MmDeviceEnumerator(raw);
    }

    private static AudioClient ActivateAudioClient(string deviceId)
    {
        using var enumerator = CreateDeviceEnumerator();
        MmDevice device = default;

        try
        {
            ThrowIfFailed(
                enumerator.GetDevice(deviceId, out device),
                ErrorKind.DeviceNotAvailable,
                "Failed to get WASAPI audio endpoint.");

            return device.ActivateAudioClient();
        }
        finally
        {
            device.Dispose();
        }
    }

    private static AudioClient ActivateDefaultAudioClient(DataFlow flow, TimeSpan? activationTimeout)
    {
        _ = activationTimeout;
        using var handler = ActivationCompletionHandler.Create();
        var iid = IAudioClientIid;
        var operation = nint.Zero;

        try
        {
            ThrowIfFailed(
                ActivateAudioInterfaceAsync(DefaultAudioInterfacePath(flow), ref iid, 0, handler.Pointer, out operation),
                ErrorKind.DeviceNotAvailable,
                "Failed to start default WASAPI audio client activation.");

            var waitResult = WaitForSingleObject(handler.Event, Infinite);
            if (waitResult == WaitFailed)
            {
                throw new CpalException(ErrorKind.DeviceNotAvailable, "Failed to wait for default WASAPI audio client activation.");
            }

            ThrowIfFailed(
                handler.HResult,
                ErrorKind.DeviceNotAvailable,
                "Default WASAPI audio client activation failed.");

            var audioClient = handler.TakeAudioClient();
            if (audioClient == 0)
            {
                throw new CpalException(ErrorKind.DeviceNotAvailable, "Default WASAPI audio client activation returned no interface.");
            }

            return new AudioClient(audioClient);
        }
        finally
        {
            Release(operation);
        }
    }

    private static string DefaultAudioInterfacePath(DataFlow flow)
    {
        return flow switch
        {
            DataFlow.Capture => DevinterfaceAudioCapture.ToString("B"),
            DataFlow.Render => DevinterfaceAudioRender.ToString("B"),
            _ => throw new CpalException(ErrorKind.UnsupportedOperation, "Default WASAPI interface must be render or capture."),
        };
    }

    private static EndpointInfo ReadEndpointInfo(MmDevice device, DataFlow flow)
    {
        ThrowIfFailed(
            device.GetId(out var id),
            ErrorKind.DeviceNotAvailable,
            "Failed to read WASAPI endpoint ID.");

        if (id is null)
        {
            throw new CpalException(ErrorKind.DeviceNotAvailable, "WASAPI endpoint returned a null ID.");
        }

        return ReadEndpointDescription(device, id, flow);
    }

    private static EndpointInfo ReadEndpointDescription(MmDevice device, string id, DataFlow flow)
    {
        PropertyStore properties = default;

        try
        {
            ThrowIfFailed(
                device.OpenPropertyStore(StgmRead, out properties),
                ErrorKind.BackendError,
                "Failed to open WASAPI endpoint property store.");

            var friendlyName = ReadPropertyString(properties, PKeyDeviceFriendlyName);
            var deviceDescription = ReadPropertyString(properties, PKeyDeviceDeviceDesc);
            var interfaceName = ReadPropertyString(properties, PKeyDeviceInterfaceFriendlyName);
            var manufacturer = ReadPropertyString(properties, PKeyDeviceManufacturer);
            var enumeratorName = ReadPropertyString(properties, PKeyDeviceEnumeratorName);
            var formFactor = ReadPropertyUInt32(properties, PKeyAudioEndpointFormFactor);
            var jackSubType = ReadPropertyString(properties, PKeyAudioEndpointJackSubType);

            var name = friendlyName ?? deviceDescription ?? id;
            var (deviceType, interfaceType) = formFactor is { } factor
                ? FormFactorToTypes(factor)
                : (DeviceType.Unknown, (InterfaceType?)null);

            if (enumeratorName is not null && EnumeratorToInterfaceType(enumeratorName) is { } enumeratorInterface)
            {
                interfaceType = enumeratorInterface;
            }

            if (jackSubType is not null && JackSubTypeToInterfaceType(jackSubType) is { } jackInterface)
            {
                interfaceType = jackInterface;
            }

            return new EndpointInfo(
                id,
                name,
                flow,
                manufacturer,
                interfaceName,
                deviceType,
                interfaceType ?? InterfaceType.Unknown);
        }
        finally
        {
            properties.Dispose();
        }
    }

    private static string? ReadPropertyString(PropertyStore properties, PropertyKey key)
    {
        var hresult = properties.GetValue(key, out var value);
        if (hresult < 0)
        {
            return null;
        }

        try
        {
            var text = value.AsString();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    private static uint? ReadPropertyUInt32(PropertyStore properties, PropertyKey key)
    {
        var hresult = properties.GetValue(key, out var value);
        if (hresult < 0)
        {
            return null;
        }

        try
        {
            return value.AsUInt32();
        }
        finally
        {
            PropVariantClear(ref value);
        }
    }

    private static (DeviceType DeviceType, InterfaceType? InterfaceType) FormFactorToTypes(uint formFactor)
    {
        return formFactor switch
        {
            0 => (DeviceType.Unknown, InterfaceType.Network),
            1 => (DeviceType.Speaker, null),
            2 => (DeviceType.Unknown, InterfaceType.Line),
            3 => (DeviceType.Headphones, null),
            4 => (DeviceType.Microphone, null),
            5 => (DeviceType.Headset, null),
            6 => (DeviceType.Handset, null),
            8 => (DeviceType.Unknown, InterfaceType.Spdif),
            9 => (DeviceType.Unknown, InterfaceType.Hdmi),
            _ => (DeviceType.Unknown, null),
        };
    }

    private static InterfaceType? EnumeratorToInterfaceType(string enumerator)
    {
        return enumerator.Trim().ToUpperInvariant() switch
        {
            "HDAUDIO" => InterfaceType.BuiltIn,
            "USB" => InterfaceType.Usb,
            "BTHENUM" => InterfaceType.Bluetooth,
            "MMDEVAPI" or "SW" => InterfaceType.Virtual,
            _ => null,
        };
    }

    private static InterfaceType? JackSubTypeToInterfaceType(string jackSubType)
    {
        var guid = Guid.TryParse(jackSubType.Trim(), out var parsed)
            ? parsed.ToString("B")
            : jackSubType.Trim();

        return guid.ToUpperInvariant() switch
        {
            "{D9E55EA0-0C89-4692-84FF-EB3C4B0D172F}" => InterfaceType.Hdmi,
            "{E47E4031-3EA6-418D-8F9B-B73843CCB2AD}" => InterfaceType.DisplayPort,
            "{DFF21CE1-F70F-11D0-B917-00A0C9223196}" => InterfaceType.Spdif,
            _ => null,
        };
    }

    private static SupportedStreamConfig? FormatFromWaveFormat(nint waveFormatPtr, AudioClient audioClient)
    {
        if (waveFormatPtr == 0)
        {
            return null;
        }

        var waveFormat = (WaveFormatEx*)waveFormatPtr;
        var sampleFormat = (waveFormat->BitsPerSample, waveFormat->FormatTag) switch
        {
            (8, WaveFormatPcm) => SampleFormat.U8,
            (16, WaveFormatPcm) => SampleFormat.I16,
            (32, WaveFormatIeeeFloat) => SampleFormat.F32,
            (64, WaveFormatIeeeFloat) => SampleFormat.F64,
            (_, WaveFormatExtensible) => SampleFormatFromWaveFormatExtensible((WaveFormatExtensibleStruct*)waveFormatPtr),
            _ => null,
        };

        if (sampleFormat is null)
        {
            return null;
        }

        var bufferSize = SupportedBufferSize.UnknownValue;
        if (audioClient.TryGetBufferSizeLimits(
                waveFormatPtr,
                out var minBufferDurationHns,
                out var maxBufferDurationHns))
        {
            bufferSize = SupportedBufferSize.RangeValue(
                BufferDurationToFrames(minBufferDurationHns, waveFormat->SamplesPerSec),
                BufferDurationToFrames(maxBufferDurationHns, waveFormat->SamplesPerSec));
        }

        return new SupportedStreamConfig(
            waveFormat->Channels,
            waveFormat->SamplesPerSec,
            bufferSize,
            sampleFormat.Value);
    }

    private static SampleFormat? SampleFormatFromWaveFormatExtensible(WaveFormatExtensibleStruct* waveFormat)
    {
        if (waveFormat->SubFormat == KsDataFormatSubtypePcm)
        {
            return waveFormat->Format.BitsPerSample switch
            {
                8 => SampleFormat.U8,
                16 => SampleFormat.I16,
                24 => SampleFormat.I24,
                32 when waveFormat->ValidBitsPerSample == 24 => SampleFormat.I24,
                32 => SampleFormat.I32,
                64 => SampleFormat.I64,
                _ => null,
            };
        }

        if (waveFormat->SubFormat == KsDataFormatSubtypeIeeeFloat)
        {
            return waveFormat->Format.BitsPerSample switch
            {
                32 => SampleFormat.F32,
                64 => SampleFormat.F64,
                _ => null,
            };
        }

        return null;
    }

    private static bool TryConfigToWaveFormatExtensible(
        StreamConfig config,
        SampleFormat sampleFormat,
        out WaveFormatExtensibleStruct waveFormat)
    {
        var formatTag = sampleFormat switch
        {
            SampleFormat.U8 or SampleFormat.I16 => WaveFormatPcm,
            SampleFormat.I24 or SampleFormat.I32 or SampleFormat.I64 or SampleFormat.F32 or SampleFormat.F64 => WaveFormatExtensible,
            _ => (ushort)0,
        };

        if (formatTag == 0)
        {
            waveFormat = default;
            return false;
        }

        var sampleBytes = (ushort)sampleFormat.SampleSize();
        var containerBits = (ushort)(8 * sampleBytes);
        var validBits = (ushort)sampleFormat.BitsPerSample();
        var cbSize = formatTag == WaveFormatPcm
            ? (ushort)0
            : (ushort)(sizeof(WaveFormatExtensibleStruct) - sizeof(WaveFormatEx));

        waveFormat = new WaveFormatExtensibleStruct
        {
            Format = new WaveFormatEx
            {
                FormatTag = formatTag,
                Channels = config.Channels,
                SamplesPerSec = config.SampleRate,
                AvgBytesPerSec = (uint)(config.Channels * config.SampleRate * sampleBytes),
                BlockAlign = (ushort)(config.Channels * sampleBytes),
                BitsPerSample = containerBits,
                CbSize = cbSize,
            },
            ValidBitsPerSample = validBits,
            ChannelMask = KsAudioSpeakerDirectOut,
            SubFormat = sampleFormat is SampleFormat.F32 or SampleFormat.F64
                ? KsDataFormatSubtypeIeeeFloat
                : KsDataFormatSubtypePcm,
        };

        return true;
    }

    private static uint BufferDurationToFrames(long bufferDurationHns, uint sampleRate)
    {
        return (uint)((bufferDurationHns * sampleRate * 100 + 500_000_000) / 1_000_000_000);
    }

    private static long BufferSizeToDuration(BufferSize bufferSize, uint sampleRate)
    {
        return bufferSize.TryGetValue(out BufferSize.Fixed fixedSize)
            ? (long)((fixedSize.FrameCount * 10_000_000UL + sampleRate / 2UL) / sampleRate)
            : 0;
    }

    private static uint SharedModePeriodFrames(AudioClient audioClient, uint sampleRate, uint maxFramesInBuffer)
    {
        return audioClient.GetDevicePeriod(out var defaultPeriodHns, out _) >= 0 && defaultPeriodHns > 0
            ? BufferDurationToFrames(defaultPeriodHns, sampleRate)
            : maxFramesInBuffer;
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

    private static nint CreateAutoResetEvent()
    {
        var handle = CreateEventW(0, false, false, 0);
        if (handle == 0)
        {
            throw new CpalException(ErrorKind.ResourceExhausted, "Failed to create WASAPI event handle.");
        }

        return handle;
    }

    private static nint GetVTableMethod(nint instance, int slot)
    {
        if (instance == 0)
        {
            throw new CpalException(ErrorKind.BackendError, "COM interface pointer is null.");
        }

        var vtable = *(nint**)instance;
        return vtable[slot];
    }

    private static void Release(nint instance)
    {
        if (instance == 0)
        {
            return;
        }

        var release = (delegate* unmanaged[Stdcall]<nint, uint>)GetVTableMethod(instance, 2);
        _ = release(instance);
    }

    private sealed unsafe class ActivationCompletionHandler : IDisposable
    {
        private nint _instance;

        private ActivationCompletionHandler(nint instance, nint activationEvent)
        {
            _instance = instance;
            Event = activationEvent;
        }

        public nint Pointer => _instance;

        public nint Event { get; private set; }

        public int HResult => _instance == 0 ? EFail : ((ActivationCompletionHandlerInstance*)_instance)->HResult;

        public static ActivationCompletionHandler Create()
        {
            var activationEvent = CreateAutoResetEvent();
            var instance = (ActivationCompletionHandlerInstance*)NativeMemory.AllocZeroed((nuint)sizeof(ActivationCompletionHandlerInstance));
            instance->VTable = ActivationCompletionHandlerInstance.VTablePointer;
            instance->RefCount = 1;
            instance->Event = activationEvent;
            instance->HResult = EFail;
            return new ActivationCompletionHandler((nint)instance, activationEvent);
        }

        public nint TakeAudioClient()
        {
            if (_instance == 0)
            {
                return 0;
            }

            var instance = (ActivationCompletionHandlerInstance*)_instance;
            var audioClient = instance->AudioClient;
            instance->AudioClient = 0;
            return audioClient;
        }

        public void Dispose()
        {
            if (_instance != 0)
            {
                var instance = (ActivationCompletionHandlerInstance*)_instance;
                Release(instance->AudioClient);
                NativeMemory.Free(instance);
                _instance = 0;
            }

            if (Event != 0)
            {
                CloseHandle(Event);
                Event = 0;
            }
        }
    }

    private unsafe struct ActivationCompletionHandlerInstance
    {
        public nint VTable;
        public int RefCount;
        public nint Event;
        public int HResult;
        public nint AudioClient;

        public static readonly nint VTablePointer = CreateVTable();

        private static nint CreateVTable()
        {
            var vtable = (nint*)NativeMemory.AllocZeroed(4, (nuint)nint.Size);
            vtable[0] = (nint)(delegate* unmanaged[Stdcall]<ActivationCompletionHandlerInstance*, Guid*, nint*, int>)&QueryInterface;
            vtable[1] = (nint)(delegate* unmanaged[Stdcall]<ActivationCompletionHandlerInstance*, uint>)&AddRef;
            vtable[2] = (nint)(delegate* unmanaged[Stdcall]<ActivationCompletionHandlerInstance*, uint>)&ReleaseRef;
            vtable[3] = (nint)(delegate* unmanaged[Stdcall]<ActivationCompletionHandlerInstance*, nint, int>)&ActivateCompleted;
            return (nint)vtable;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int QueryInterface(ActivationCompletionHandlerInstance* self, Guid* iid, nint* result)
        {
            if (result == null)
            {
                return EFail;
            }

            if (*iid == IUnknownIid || *iid == IActivateAudioInterfaceCompletionHandlerIid || *iid == IAgileObjectIid)
            {
                *result = (nint)self;
                AddRefCore(self);
                return 0;
            }

            *result = 0;
            return ENoInterface;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint AddRef(ActivationCompletionHandlerInstance* self)
        {
            return AddRefCore(self);
        }

        private static uint AddRefCore(ActivationCompletionHandlerInstance* self)
        {
            return unchecked((uint)Interlocked.Increment(ref self->RefCount));
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint ReleaseRef(ActivationCompletionHandlerInstance* self)
        {
            return unchecked((uint)Interlocked.Decrement(ref self->RefCount));
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int ActivateCompleted(ActivationCompletionHandlerInstance* self, nint operation)
        {
            try
            {
                var activateResult = EFail;
                var activatedInterface = nint.Zero;
                var getActivateResult =
                    (delegate* unmanaged[Stdcall]<nint, int*, nint*, int>)GetVTableMethod(operation, 3);
                var hresult = getActivateResult(operation, &activateResult, &activatedInterface);
                if (hresult < 0)
                {
                    self->HResult = hresult;
                    return 0;
                }

                if (activateResult < 0)
                {
                    self->HResult = activateResult;
                    return 0;
                }

                if (activatedInterface == 0)
                {
                    self->HResult = EFail;
                    return 0;
                }

                var iid = IAudioClientIid;
                var audioClient = nint.Zero;
                var queryInterface =
                    (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)GetVTableMethod(activatedInterface, 0);
                hresult = queryInterface(activatedInterface, &iid, &audioClient);
                Release(activatedInterface);

                self->AudioClient = hresult >= 0 ? audioClient : 0;
                self->HResult = hresult >= 0 ? 0 : hresult;
            }
            catch
            {
                self->HResult = EFail;
            }
            finally
            {
                SetEvent(self->Event);
            }

            return 0;
        }
    }

    private struct ComApartment : IDisposable
    {
        private bool _needsUninitialize;

        private ComApartment(bool needsUninitialize)
        {
            _needsUninitialize = needsUninitialize;
        }

        public static ComApartment Enter()
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new CpalException(ErrorKind.HostUnavailable, "WASAPI is only available on Windows.");
            }

            var hresult = CoInitializeEx(0, CoInitMultithreaded);
            if (hresult == RpcEChangedMode)
            {
                return new ComApartment(false);
            }

            ThrowIfFailed(hresult, ErrorKind.HostUnavailable, "Failed to initialize COM for WASAPI.");
            return new ComApartment(hresult == 0 || hresult == SFalse);
        }

        public void Dispose()
        {
            if (_needsUninitialize)
            {
                CoUninitialize();
            }
        }
    }

    private readonly struct MmDeviceEnumerator : IDisposable
    {
        private readonly nint _ptr;

        public MmDeviceEnumerator(nint ptr)
        {
            _ptr = ptr;
        }

        public int EnumAudioEndpoints(DataFlow dataFlow, DeviceState stateMask, out MmDeviceCollection devices)
        {
            nint rawDevices = 0;
            var enumAudioEndpoints =
                (delegate* unmanaged[Stdcall]<nint, int, uint, nint*, int>)GetVTableMethod(_ptr, 3);
            var hresult = enumAudioEndpoints(_ptr, (int)dataFlow, (uint)stateMask, &rawDevices);
            devices = new MmDeviceCollection(rawDevices);
            return hresult;
        }

        public int GetDefaultAudioEndpoint(DataFlow dataFlow, Role role, out MmDevice endpoint)
        {
            nint rawEndpoint = 0;
            var getDefaultAudioEndpoint =
                (delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)GetVTableMethod(_ptr, 4);
            var hresult = getDefaultAudioEndpoint(_ptr, (int)dataFlow, (int)role, &rawEndpoint);
            endpoint = new MmDevice(rawEndpoint);
            return hresult;
        }

        public int GetDevice(string id, out MmDevice device)
        {
            nint rawDevice = 0;
            var getDevice =
                (delegate* unmanaged[Stdcall]<nint, char*, nint*, int>)GetVTableMethod(_ptr, 5);

            fixed (char* idPtr = id)
            {
                var hresult = getDevice(_ptr, idPtr, &rawDevice);
                device = new MmDevice(rawDevice);
                return hresult;
            }
        }

        public int RegisterEndpointNotificationCallback(nint client)
        {
            var register =
                (delegate* unmanaged[Stdcall]<nint, nint, int>)GetVTableMethod(_ptr, 6);
            return register(_ptr, client);
        }

        public int UnregisterEndpointNotificationCallback(nint client)
        {
            var unregister =
                (delegate* unmanaged[Stdcall]<nint, nint, int>)GetVTableMethod(_ptr, 7);
            return unregister(_ptr, client);
        }

        public void Dispose()
        {
            Release(_ptr);
        }
    }

    private readonly struct MmDeviceCollection : IDisposable
    {
        private readonly nint _ptr;

        public MmDeviceCollection(nint ptr)
        {
            _ptr = ptr;
        }

        public int GetCount(out uint count)
        {
            var localCount = 0u;
            var getCount = (delegate* unmanaged[Stdcall]<nint, uint*, int>)GetVTableMethod(_ptr, 3);
            var hresult = getCount(_ptr, &localCount);
            count = localCount;
            return hresult;
        }

        public int Item(uint index, out MmDevice device)
        {
            nint rawDevice = 0;
            var item = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)GetVTableMethod(_ptr, 4);
            var hresult = item(_ptr, index, &rawDevice);
            device = new MmDevice(rawDevice);
            return hresult;
        }

        public void Dispose()
        {
            Release(_ptr);
        }
    }

    private readonly struct MmDevice : IDisposable
    {
        private readonly nint _ptr;

        public MmDevice(nint ptr)
        {
            _ptr = ptr;
        }

        public int OpenPropertyStore(uint access, out PropertyStore properties)
        {
            nint rawProperties = 0;
            var openPropertyStore =
                (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)GetVTableMethod(_ptr, 4);
            var hresult = openPropertyStore(_ptr, access, &rawProperties);
            properties = new PropertyStore(rawProperties);
            return hresult;
        }

        public AudioClient ActivateAudioClient()
        {
            nint rawAudioClient = 0;
            var iid = IAudioClientIid;
            var activate =
                (delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)GetVTableMethod(_ptr, 3);

            ThrowIfFailed(
                activate(_ptr, &iid, ClsCtxAll, 0, &rawAudioClient),
                ErrorKind.BackendError,
                "Failed to activate WASAPI audio client.");

            return new AudioClient(rawAudioClient);
        }

        public int GetState(out DeviceState state)
        {
            var localState = 0u;
            var getState =
                (delegate* unmanaged[Stdcall]<nint, uint*, int>)GetVTableMethod(_ptr, 6);
            var hresult = getState(_ptr, &localState);
            state = (DeviceState)localState;
            return hresult;
        }

        public int GetId(out string? id)
        {
            nint rawId = 0;
            var getId = (delegate* unmanaged[Stdcall]<nint, nint*, int>)GetVTableMethod(_ptr, 5);
            var hresult = getId(_ptr, &rawId);

            try
            {
                id = hresult >= 0 && rawId != 0 ? Marshal.PtrToStringUni(rawId) : null;
                return hresult;
            }
            finally
            {
                if (rawId != 0)
                {
                    CoTaskMemFree(rawId);
                }
            }
        }

        public void Dispose()
        {
            Release(_ptr);
        }
    }

    private readonly struct PropertyStore : IDisposable
    {
        private readonly nint _ptr;

        public PropertyStore(nint ptr)
        {
            _ptr = ptr;
        }

        public int GetValue(PropertyKey key, out PropVariant value)
        {
            var localKey = key;
            var localValue = default(PropVariant);
            var getValue =
                (delegate* unmanaged[Stdcall]<nint, PropertyKey*, PropVariant*, int>)GetVTableMethod(_ptr, 5);
            var hresult = getValue(_ptr, &localKey, &localValue);
            value = localValue;
            return hresult;
        }

        public void Dispose()
        {
            Release(_ptr);
        }
    }

    internal readonly struct AudioClient : IDisposable
    {
        private readonly nint _ptr;

        public AudioClient(nint ptr)
        {
            _ptr = ptr;
        }

        public WaveFormatMemory GetMixFormat()
        {
            nint rawFormat = 0;
            var getMixFormat = (delegate* unmanaged[Stdcall]<nint, nint*, int>)GetVTableMethod(_ptr, 8);

            ThrowIfFailed(
                getMixFormat(_ptr, &rawFormat),
                ErrorKind.BackendError,
                "Failed to get WASAPI mix format.");

            return new WaveFormatMemory(rawFormat);
        }

        public void Initialize(
            int shareMode,
            uint streamFlags,
            long bufferDuration,
            long periodicity,
            WaveFormatEx* waveFormat)
        {
            var initialize =
                (delegate* unmanaged[Stdcall]<nint, int, uint, long, long, WaveFormatEx*, nint, int>)GetVTableMethod(_ptr, 3);

            ThrowIfFailed(
                initialize(_ptr, shareMode, streamFlags, bufferDuration, periodicity, waveFormat, 0),
                ErrorKind.UnsupportedConfig,
                "Failed to initialize WASAPI audio client.");
        }

        public uint GetBufferSize()
        {
            var frames = 0u;
            var getBufferSize = (delegate* unmanaged[Stdcall]<nint, uint*, int>)GetVTableMethod(_ptr, 4);
            ThrowIfFailed(getBufferSize(_ptr, &frames), ErrorKind.BackendError, "Failed to get WASAPI buffer size.");
            return frames;
        }

        public TimeSpan GetStreamLatency()
        {
            var latencyHns = 0L;
            var getStreamLatency = (delegate* unmanaged[Stdcall]<nint, long*, int>)GetVTableMethod(_ptr, 5);
            ThrowIfFailed(getStreamLatency(_ptr, &latencyHns), ErrorKind.BackendError, "Failed to get WASAPI stream latency.");
            return TimeSpan.FromTicks(Math.Max(0, latencyHns));
        }

        public uint GetCurrentPadding()
        {
            var padding = 0u;
            var getCurrentPadding = (delegate* unmanaged[Stdcall]<nint, uint*, int>)GetVTableMethod(_ptr, 6);
            ThrowIfFailed(getCurrentPadding(_ptr, &padding), ErrorKind.BackendError, "Failed to get WASAPI current padding.");
            return padding;
        }

        public bool IsFormatSupported(WaveFormatEx* waveFormat)
        {
            nint closestMatch = 0;
            var isFormatSupported =
                (delegate* unmanaged[Stdcall]<nint, int, WaveFormatEx*, nint*, int>)GetVTableMethod(_ptr, 7);
            var hresult = isFormatSupported(_ptr, AudClntShareModeShared, waveFormat, &closestMatch);

            if (closestMatch != 0)
            {
                CoTaskMemFree(closestMatch);
            }

            if (hresult == 0)
            {
                return true;
            }

            if (hresult == SFalse)
            {
                return false;
            }

            ThrowIfFailed(hresult, ErrorKind.UnsupportedConfig, "Failed to query WASAPI format support.");
            return false;
        }

        public int GetDevicePeriod(out long defaultDevicePeriodHns, out long minimumDevicePeriodHns)
        {
            var defaultPeriod = 0L;
            var minimumPeriod = 0L;
            var getDevicePeriod =
                (delegate* unmanaged[Stdcall]<nint, long*, long*, int>)GetVTableMethod(_ptr, 9);
            var hresult = getDevicePeriod(_ptr, &defaultPeriod, &minimumPeriod);
            defaultDevicePeriodHns = defaultPeriod;
            minimumDevicePeriodHns = minimumPeriod;
            return hresult;
        }

        public void Start()
        {
            var start = (delegate* unmanaged[Stdcall]<nint, int>)GetVTableMethod(_ptr, 10);
            ThrowIfFailed(start(_ptr), ErrorKind.StreamInvalidated, "Failed to start WASAPI audio client.");
        }

        public void Stop()
        {
            var stop = (delegate* unmanaged[Stdcall]<nint, int>)GetVTableMethod(_ptr, 11);
            ThrowIfFailed(stop(_ptr), ErrorKind.StreamInvalidated, "Failed to stop WASAPI audio client.");
        }

        public void SetEventHandle(nint handle)
        {
            var setEventHandle = (delegate* unmanaged[Stdcall]<nint, nint, int>)GetVTableMethod(_ptr, 13);
            ThrowIfFailed(setEventHandle(_ptr, handle), ErrorKind.BackendError, "Failed to set WASAPI event handle.");
        }

        public AudioRenderClient GetRenderClient()
        {
            return new AudioRenderClient(GetService(IAudioRenderClientIid, "Failed to get WASAPI render client."));
        }

        public AudioCaptureClient GetCaptureClient()
        {
            return new AudioCaptureClient(GetService(IAudioCaptureClientIid, "Failed to get WASAPI capture client."));
        }

        public AudioClock GetAudioClock()
        {
            return new AudioClock(GetService(IAudioClockIid, "Failed to get WASAPI audio clock."));
        }

        public bool TryGetBufferSizeLimits(nint waveFormatPtr, out long minBufferDurationHns, out long maxBufferDurationHns)
        {
            minBufferDurationHns = 0;
            maxBufferDurationHns = 0;

            if (QueryInterface(IAudioClient2Iid, out var audioClient2) < 0)
            {
                return false;
            }

            try
            {
                var minDuration = 0L;
                var maxDuration = 0L;
                var getBufferSizeLimits =
                    (delegate* unmanaged[Stdcall]<nint, nint, int, long*, long*, int>)GetVTableMethod(audioClient2, 17);
                var hresult = getBufferSizeLimits(audioClient2, waveFormatPtr, 1, &minDuration, &maxDuration);

                if (hresult < 0)
                {
                    return false;
                }

                minBufferDurationHns = minDuration;
                maxBufferDurationHns = maxDuration;
                return true;
            }
            finally
            {
                Release(audioClient2);
            }
        }

        public void Dispose()
        {
            Release(_ptr);
        }

        private int QueryInterface(Guid iid, out nint result)
        {
            var localResult = nint.Zero;
            var localIid = iid;
            var queryInterface = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)GetVTableMethod(_ptr, 0);
            var hresult = queryInterface(_ptr, &localIid, &localResult);
            result = localResult;

            if (hresult == ENoInterface)
            {
                return hresult;
            }

            return hresult;
        }

        private nint GetService(Guid iid, string errorMessage)
        {
            var localIid = iid;
            var service = nint.Zero;
            var getService = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)GetVTableMethod(_ptr, 14);
            ThrowIfFailed(getService(_ptr, &localIid, &service), ErrorKind.BackendError, errorMessage);
            return service;
        }
    }

    internal readonly struct AudioRenderClient : IDisposable
    {
        private readonly nint _ptr;

        public AudioRenderClient(nint ptr)
        {
            _ptr = ptr;
        }

        public nint GetBuffer(uint frames)
        {
            var buffer = nint.Zero;
            var getBuffer = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)GetVTableMethod(_ptr, 3);
            ThrowIfFailed(getBuffer(_ptr, frames, &buffer), ErrorKind.BackendError, "Failed to get WASAPI render buffer.");
            return buffer;
        }

        public void ReleaseBuffer(uint frames, uint flags)
        {
            var releaseBuffer = (delegate* unmanaged[Stdcall]<nint, uint, uint, int>)GetVTableMethod(_ptr, 4);
            ThrowIfFailed(releaseBuffer(_ptr, frames, flags), ErrorKind.BackendError, "Failed to release WASAPI render buffer.");
        }

        public void Dispose()
        {
            Release(_ptr);
        }
    }

    internal readonly struct AudioCaptureClient : IDisposable
    {
        private readonly nint _ptr;

        public AudioCaptureClient(nint ptr)
        {
            _ptr = ptr;
        }

        public uint GetNextPacketSize()
        {
            var packetSize = 0u;
            var getNextPacketSize = (delegate* unmanaged[Stdcall]<nint, uint*, int>)GetVTableMethod(_ptr, 5);
            ThrowIfFailed(getNextPacketSize(_ptr, &packetSize), ErrorKind.BackendError, "Failed to get WASAPI capture packet size.");
            return packetSize;
        }

        public CaptureBuffer GetBuffer()
        {
            var data = nint.Zero;
            var frames = 0u;
            var flags = 0u;
            var devicePosition = 0UL;
            var qpcPosition = 0UL;
            var getBuffer =
                (delegate* unmanaged[Stdcall]<nint, nint*, uint*, uint*, ulong*, ulong*, int>)GetVTableMethod(_ptr, 3);

            ThrowIfFailed(
                getBuffer(_ptr, &data, &frames, &flags, &devicePosition, &qpcPosition),
                ErrorKind.BackendError,
                "Failed to get WASAPI capture buffer.");

            return new CaptureBuffer(data, frames, flags, qpcPosition);
        }

        public void ReleaseBuffer(uint frames)
        {
            var releaseBuffer = (delegate* unmanaged[Stdcall]<nint, uint, int>)GetVTableMethod(_ptr, 4);
            ThrowIfFailed(releaseBuffer(_ptr, frames), ErrorKind.BackendError, "Failed to release WASAPI capture buffer.");
        }

        public void Dispose()
        {
            Release(_ptr);
        }
    }

    internal readonly record struct CaptureBuffer(nint Data, uint Frames, uint Flags, ulong QpcPosition)
    {
        public bool IsSilent => (Flags & AudClntBufferFlagsSilent) != 0;
    }

    internal readonly struct AudioClock : IDisposable
    {
        private readonly nint _ptr;

        public AudioClock(nint ptr)
        {
            _ptr = ptr;
        }

        public ulong GetFrequency()
        {
            var frequency = 0UL;
            var getFrequency = (delegate* unmanaged[Stdcall]<nint, ulong*, int>)GetVTableMethod(_ptr, 3);
            ThrowIfFailed(getFrequency(_ptr, &frequency), ErrorKind.BackendError, "Failed to get WASAPI audio clock frequency.");
            return frequency == 0
                ? throw new CpalException(ErrorKind.BackendError, "IAudioClock.GetFrequency returned zero.")
                : frequency;
        }

        public (ulong Position, ulong QpcPosition) GetPosition()
        {
            var position = 0UL;
            var qpcPosition = 0UL;
            var getPosition = (delegate* unmanaged[Stdcall]<nint, ulong*, ulong*, int>)GetVTableMethod(_ptr, 4);
            ThrowIfFailed(getPosition(_ptr, &position, &qpcPosition), ErrorKind.BackendError, "Failed to get WASAPI audio clock position.");
            return (position, qpcPosition);
        }

        public void Dispose()
        {
            Release(_ptr);
        }
    }

    internal readonly struct WaveFormatMemory : IDisposable
    {
        public WaveFormatMemory(nint pointer)
        {
            Pointer = pointer;
        }

        public nint Pointer { get; }

        public void Dispose()
        {
            if (Pointer != 0)
            {
                CoTaskMemFree(Pointer);
            }
        }
    }

    internal sealed unsafe class DefaultDeviceMonitor : IDisposable
    {
        private MmDeviceEnumerator _enumerator;
        private nint _client;
        private nint _event;
        private bool _disposed;

        private DefaultDeviceMonitor(MmDeviceEnumerator enumerator, nint client, nint eventHandle)
        {
            _enumerator = enumerator;
            _client = client;
            _event = eventHandle;
        }

        public nint Event => _event;

        public static DefaultDeviceMonitor Create(DataFlow flow)
        {
            var apartment = ComApartment.Enter();
            MmDeviceEnumerator enumerator = default;
            var client = nint.Zero;
            var eventHandle = nint.Zero;

            try
            {
                enumerator = CreateDeviceEnumerator();
                eventHandle = CreateAutoResetEvent();
                client = NotificationClientInstance.Create(flow, eventHandle);

                ThrowIfFailed(
                    enumerator.RegisterEndpointNotificationCallback(client),
                    ErrorKind.BackendError,
                    "Failed to register WASAPI default-device notification callback.");

                var monitor = new DefaultDeviceMonitor(enumerator, client, eventHandle);
                enumerator = default;
                client = 0;
                eventHandle = 0;
                return monitor;
            }
            finally
            {
                if (client != 0)
                {
                    NotificationClientInstance.Destroy(client);
                }

                if (eventHandle != 0)
                {
                    CloseHandle(eventHandle);
                }

                enumerator.Dispose();
                apartment.Dispose();
            }
        }

        public bool ConsumeDeviceChanged()
        {
            return _client != 0 && NotificationClientInstance.ConsumeDeviceChanged(_client);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var canReleaseCallback = true;

            if (_client != 0)
            {
                using var apartment = ComApartment.Enter();
                canReleaseCallback = _enumerator.UnregisterEndpointNotificationCallback(_client) >= 0;
            }

            _enumerator.Dispose();

            if (canReleaseCallback)
            {
                if (_client != 0)
                {
                    NotificationClientInstance.Destroy(_client);
                    _client = 0;
                }

                if (_event != 0)
                {
                    CloseHandle(_event);
                    _event = 0;
                }
            }
        }
    }

    private unsafe struct NotificationClientInstance
    {
        public nint VTable;
        public int RefCount;
        public int Flow;
        public nint Event;
        public int PendingDeviceChanged;

        public static readonly nint VTablePointer = CreateVTable();

        public static nint Create(DataFlow flow, nint eventHandle)
        {
            var instance = (NotificationClientInstance*)NativeMemory.AllocZeroed((nuint)sizeof(NotificationClientInstance));
            instance->VTable = VTablePointer;
            instance->RefCount = 1;
            instance->Flow = (int)flow;
            instance->Event = eventHandle;
            return (nint)instance;
        }

        public static void Destroy(nint instance)
        {
            NativeMemory.Free((void*)instance);
        }

        public static bool ConsumeDeviceChanged(nint instance)
        {
            return Interlocked.Exchange(ref ((NotificationClientInstance*)instance)->PendingDeviceChanged, 0) != 0;
        }

        private static nint CreateVTable()
        {
            var vtable = (nint*)NativeMemory.AllocZeroed(8, (nuint)nint.Size);
            vtable[0] = (nint)(delegate* unmanaged[Stdcall]<NotificationClientInstance*, Guid*, nint*, int>)&QueryInterface;
            vtable[1] = (nint)(delegate* unmanaged[Stdcall]<NotificationClientInstance*, uint>)&AddRef;
            vtable[2] = (nint)(delegate* unmanaged[Stdcall]<NotificationClientInstance*, uint>)&ReleaseRef;
            vtable[3] = (nint)(delegate* unmanaged[Stdcall]<NotificationClientInstance*, char*, uint, int>)&OnDeviceStateChanged;
            vtable[4] = (nint)(delegate* unmanaged[Stdcall]<NotificationClientInstance*, char*, int>)&OnDeviceAdded;
            vtable[5] = (nint)(delegate* unmanaged[Stdcall]<NotificationClientInstance*, char*, int>)&OnDeviceRemoved;
            vtable[6] = (nint)(delegate* unmanaged[Stdcall]<NotificationClientInstance*, int, int, char*, int>)&OnDefaultDeviceChanged;
            vtable[7] = (nint)(delegate* unmanaged[Stdcall]<NotificationClientInstance*, char*, PropertyKey*, int>)&OnPropertyValueChanged;
            return (nint)vtable;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int QueryInterface(NotificationClientInstance* self, Guid* iid, nint* result)
        {
            if (result == null)
            {
                return EFail;
            }

            if (*iid == IUnknownIid || *iid == ImmNotificationClientIid)
            {
                *result = (nint)self;
                AddRefCore(self);
                return 0;
            }

            *result = 0;
            return ENoInterface;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint AddRef(NotificationClientInstance* self)
        {
            return AddRefCore(self);
        }

        private static uint AddRefCore(NotificationClientInstance* self)
        {
            return unchecked((uint)Interlocked.Increment(ref self->RefCount));
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint ReleaseRef(NotificationClientInstance* self)
        {
            return unchecked((uint)Interlocked.Decrement(ref self->RefCount));
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OnDeviceStateChanged(NotificationClientInstance* self, char* deviceId, uint newState)
        {
            _ = deviceId;
            var unavailableStates = (uint)(DeviceState.Disabled | DeviceState.NotPresent | DeviceState.Unplugged);
            if ((newState & unavailableStates) != 0 && !DefaultEndpointExists((DataFlow)self->Flow))
            {
                SignalDeviceChanged(self);
            }

            return 0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OnDeviceAdded(NotificationClientInstance* self, char* deviceId)
        {
            _ = self;
            _ = deviceId;
            return 0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OnDeviceRemoved(NotificationClientInstance* self, char* deviceId)
        {
            _ = deviceId;
            if (!DefaultEndpointExists((DataFlow)self->Flow))
            {
                SignalDeviceChanged(self);
            }

            return 0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OnDefaultDeviceChanged(NotificationClientInstance* self, int flow, int role, char* defaultDeviceId)
        {
            _ = defaultDeviceId;
            if (flow == self->Flow && role == (int)Role.Console)
            {
                SignalDeviceChanged(self);
            }

            return 0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OnPropertyValueChanged(NotificationClientInstance* self, char* deviceId, PropertyKey* key)
        {
            _ = self;
            _ = deviceId;
            _ = key;
            return 0;
        }

        private static void SignalDeviceChanged(NotificationClientInstance* self)
        {
            Interlocked.Exchange(ref self->PendingDeviceChanged, 1);
            _ = SetEvent(self->Event);
        }

        private static bool DefaultEndpointExists(DataFlow flow)
        {
            try
            {
                return DefaultEndpoint(flow) is not null;
            }
            catch
            {
                return false;
            }
        }
    }

    internal sealed class StreamRuntime : IDisposable
    {
        private enum Command
        {
            Play,
            Pause,
            Terminate,
        }

        private readonly AudioClient _audioClient;
        private readonly AudioRenderClient _renderClient;
        private readonly AudioCaptureClient _captureClient;
        private readonly AudioClock _audioClock;
        private readonly nint _audioEvent;
        private readonly nint _controlEvent;
        private readonly nint[] _waitHandles;
        private readonly ConcurrentQueue<Command> _commands = new();
        private readonly Thread _thread;
        private readonly uint _maxFramesInBuffer;
        private readonly ushort _bytesPerFrame;
        private readonly StreamConfig _config;
        private readonly SampleFormat _sampleFormat;
        private readonly TimeSpan _streamLatency;
        private readonly RawOutputDataCallback? _outputCallback;
        private readonly RawInputDataCallback? _inputCallback;
        private readonly StreamErrorCallback _errorCallback;
        private readonly DefaultDeviceMonitor? _defaultDeviceMonitor;
        private readonly ulong _qpcFrequency;
        private readonly bool _isOutput;
        private bool _disposed;
        private bool _playing;

        private StreamRuntime(
            AudioClient audioClient,
            AudioRenderClient renderClient,
            AudioCaptureClient captureClient,
            AudioClock audioClock,
            nint audioEvent,
            uint maxFramesInBuffer,
            uint bufferSize,
            ushort bytesPerFrame,
            StreamConfig config,
            SampleFormat sampleFormat,
            TimeSpan streamLatency,
            RawOutputDataCallback? outputCallback,
            RawInputDataCallback? inputCallback,
            StreamErrorCallback errorCallback,
            DefaultDeviceMonitor? defaultDeviceMonitor,
            bool isOutput)
        {
            _audioClient = audioClient;
            _renderClient = renderClient;
            _captureClient = captureClient;
            _audioClock = audioClock;
            _audioEvent = audioEvent;
            _controlEvent = CreateAutoResetEvent();
            _defaultDeviceMonitor = defaultDeviceMonitor;
            _waitHandles = defaultDeviceMonitor is null
                ? [_controlEvent, _audioEvent]
                : [_controlEvent, _audioEvent, defaultDeviceMonitor.Event];
            _maxFramesInBuffer = maxFramesInBuffer;
            BufferSize = bufferSize;
            _bytesPerFrame = bytesPerFrame;
            _config = config;
            _sampleFormat = sampleFormat;
            _streamLatency = streamLatency;
            _outputCallback = outputCallback;
            _inputCallback = inputCallback;
            _errorCallback = errorCallback;
            _isOutput = isOutput;
            _qpcFrequency = QueryPerformanceFrequencyValue();
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = isOutput ? "cpal_wasapi_out" : "cpal_wasapi_in",
            };
            _thread.Start();
        }

        public uint BufferSize { get; }

        internal static StreamRuntime CreateOutput(
            AudioClient audioClient,
            AudioRenderClient renderClient,
            AudioClock audioClock,
            nint audioEvent,
            uint maxFramesInBuffer,
            uint bufferSize,
            ushort bytesPerFrame,
            StreamConfig config,
            SampleFormat sampleFormat,
            TimeSpan streamLatency,
            RawOutputDataCallback dataCallback,
            StreamErrorCallback errorCallback,
            DefaultDeviceMonitor? defaultDeviceMonitor)
        {
            return new StreamRuntime(
                audioClient,
                renderClient,
                default,
                audioClock,
                audioEvent,
                maxFramesInBuffer,
                bufferSize,
                bytesPerFrame,
                config,
                sampleFormat,
                streamLatency,
                dataCallback,
                null,
                errorCallback,
                defaultDeviceMonitor,
                isOutput: true);
        }

        internal static StreamRuntime CreateInput(
            AudioClient audioClient,
            AudioCaptureClient captureClient,
            AudioClock audioClock,
            nint audioEvent,
            uint maxFramesInBuffer,
            uint bufferSize,
            ushort bytesPerFrame,
            StreamConfig config,
            SampleFormat sampleFormat,
            TimeSpan streamLatency,
            RawInputDataCallback dataCallback,
            StreamErrorCallback errorCallback,
            DefaultDeviceMonitor? defaultDeviceMonitor)
        {
            return new StreamRuntime(
                audioClient,
                default,
                captureClient,
                audioClock,
                audioEvent,
                maxFramesInBuffer,
                bufferSize,
                bytesPerFrame,
                config,
                sampleFormat,
                streamLatency,
                null,
                dataCallback,
                errorCallback,
                defaultDeviceMonitor,
                isOutput: false);
        }

        public void Play()
        {
            PushCommand(Command.Play);
        }

        public void Pause()
        {
            PushCommand(Command.Pause);
        }

        public StreamInstant Now()
        {
            var counter = QueryPerformanceCounterValue();
            var nanos = (UInt128)(ulong)counter * 1_000_000_000 / _qpcFrequency;
            return new StreamInstant((ulong)(nanos / 1_000_000_000), (uint)(nanos % 1_000_000_000));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            PushCommand(Command.Terminate);

            if (_thread.ManagedThreadId != Environment.CurrentManagedThreadId)
            {
                _thread.Join();
            }

            CloseHandle(_controlEvent);
            CloseHandle(_audioEvent);
            _defaultDeviceMonitor?.Dispose();
            _audioClock.Dispose();
            _captureClient.Dispose();
            _renderClient.Dispose();
            _audioClient.Dispose();
        }

        private void PushCommand(Command command)
        {
            if (_disposed && command != Command.Terminate)
            {
                throw new CpalException(ErrorKind.StreamInvalidated, "Stream has been disposed.");
            }

            _commands.Enqueue(command);
            if (!SetEvent(_controlEvent))
            {
                throw new CpalException(ErrorKind.StreamInvalidated, "Failed to signal WASAPI stream command event.");
            }
        }

        private void Run()
        {
            try
            {
                using var apartment = ComApartment.Enter();
                var framesWritten = 0UL;
                var clockFrequency = _isOutput ? _audioClock.GetFrequency() : 0UL;

                while (true)
                {
                    if (!ProcessCommands())
                    {
                        return;
                    }

                    var signaled = WaitForSignal();
                    if (signaled == 0)
                    {
                        continue;
                    }

                    var deviceChanged = _defaultDeviceMonitor is not null && _defaultDeviceMonitor.ConsumeDeviceChanged();
                    if (signaled >= 2 || deviceChanged)
                    {
                        _errorCallback(new CpalException(ErrorKind.DeviceChanged, "Default audio device changed."));
                        if (signaled >= 2)
                        {
                            continue;
                        }
                    }

                    if (_isOutput)
                    {
                        ProcessOutput(clockFrequency, ref framesWritten);
                    }
                    else
                    {
                        ProcessInput();
                    }
                }
            }
            catch (CpalException ex)
            {
                _errorCallback(ex);
            }
            catch (Exception ex)
            {
                _errorCallback(new CpalException(ErrorKind.BackendError, ex.Message, ex));
            }
        }

        private bool ProcessCommands()
        {
            while (_commands.TryDequeue(out var command))
            {
                switch (command)
                {
                    case Command.Play:
                        if (!_playing)
                        {
                            _audioClient.Start();
                            _playing = true;
                        }

                        break;
                    case Command.Pause:
                        if (_playing)
                        {
                            _audioClient.Stop();
                            _playing = false;
                        }

                        break;
                    case Command.Terminate:
                        if (_playing)
                        {
                            _audioClient.Stop();
                            _playing = false;
                        }

                        return false;
                }
            }

            return true;
        }

        private int WaitForSignal()
        {
            fixed (nint* handles = _waitHandles)
            {
                var result = WaitForMultipleObjects((uint)_waitHandles.Length, handles, false, Infinite);
                if (result == WaitFailed)
                {
                    throw new CpalException(ErrorKind.StreamInvalidated, "Failed to wait for WASAPI stream event.");
                }

                return checked((int)(result - WaitObject0));
            }
        }

        private void ProcessOutput(ulong clockFrequency, ref ulong framesWritten)
        {
            var padding = _audioClient.GetCurrentPadding();
            var framesAvailable = _maxFramesInBuffer > padding ? _maxFramesInBuffer - padding : 0;
            if (framesAvailable == 0)
            {
                return;
            }

            var buffer = _renderClient.GetBuffer(framesAvailable);
            var byteCount = checked((int)(framesAvailable * _bytesPerFrame));

            try
            {
                var outputBytes = new Span<byte>((void*)buffer, byteCount);
                FillEquilibrium(outputBytes, _sampleFormat);
                var data = Data.FromPointer(buffer, byteCount / _sampleFormat.SampleSize(), _sampleFormat);
                _outputCallback!(data, new OutputCallbackInfo(OutputTimestamp(clockFrequency, framesWritten)));
            }
            finally
            {
                _renderClient.ReleaseBuffer(framesAvailable, 0);
            }

            framesWritten += framesAvailable;
        }

        private void ProcessInput()
        {
            while (_captureClient.GetNextPacketSize() != 0)
            {
                var captureBuffer = _captureClient.GetBuffer();
                var byteCount = checked((int)(captureBuffer.Frames * _bytesPerFrame));

                try
                {
                    Data data;
                    if (captureBuffer.IsSilent || captureBuffer.Data == 0)
                    {
                        var managedBuffer = new byte[byteCount];
                        FillEquilibrium(managedBuffer, _sampleFormat);
                        data = new Data(managedBuffer, byteCount / _sampleFormat.SampleSize(), _sampleFormat);
                    }
                    else
                    {
                        data = Data.FromPointer(
                            captureBuffer.Data,
                            byteCount / _sampleFormat.SampleSize(),
                            _sampleFormat);
                    }

                    _inputCallback!(data, new InputCallbackInfo(InputTimestamp(captureBuffer.QpcPosition)));
                }
                finally
                {
                    _captureClient.ReleaseBuffer(captureBuffer.Frames);
                }
            }
        }

        private InputStreamTimestamp InputTimestamp(ulong captureQpcPosition)
        {
            return new InputStreamTimestamp(InstantFromWasapiQpc(captureQpcPosition), ClockPosition().Callback);
        }

        private OutputStreamTimestamp OutputTimestamp(ulong clockFrequency, ulong framesWritten)
        {
            var (callback, position) = ClockPosition();
            var consumedNanos = (UInt128)position * 1_000_000_000 / clockFrequency;
            var writtenNanos = (UInt128)framesWritten * 1_000_000_000 / _config.SampleRate;
            var bufferedNanos = writtenNanos > consumedNanos
                ? writtenNanos - consumedNanos
                : UInt128.Zero;

            var buffered = TimeSpan.FromTicks((long)Math.Min((ulong)(bufferedNanos / 100), (ulong)long.MaxValue));
            return new OutputStreamTimestamp(callback, callback + buffered + _streamLatency);
        }

        private (StreamInstant Callback, ulong Position) ClockPosition()
        {
            var (position, qpcPosition) = _audioClock.GetPosition();
            return (InstantFromWasapiQpc(qpcPosition), position);
        }

        private static StreamInstant InstantFromWasapiQpc(ulong qpcPosition100Ns)
        {
            var nanos = (UInt128)qpcPosition100Ns * 100;
            return new StreamInstant((ulong)(nanos / 1_000_000_000), (uint)(nanos % 1_000_000_000));
        }
    }

    private static void FillEquilibrium(Span<byte> buffer, SampleFormat sampleFormat)
    {
        SampleFormatExtensions.FillEquilibrium(buffer, sampleFormat);
    }

    private static long QueryPerformanceCounterValue()
    {
        if (!QueryPerformanceCounter(out var counter))
        {
            throw new CpalException(ErrorKind.BackendError, "QueryPerformanceCounter failed.");
        }

        return counter;
    }

    private static ulong QueryPerformanceFrequencyValue()
    {
        if (!QueryPerformanceFrequency(out var frequency) || frequency <= 0)
        {
            throw new CpalException(ErrorKind.BackendError, "QueryPerformanceFrequency failed.");
        }

        return (ulong)frequency;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort CbSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormatExtensibleStruct
    {
        public WaveFormatEx Format;
        public ushort ValidBitsPerSample;
        public uint ChannelMask;
        public Guid SubFormat;
    }

    [DllImport("Ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(
        ref Guid rclsid,
        nint pUnkOuter,
        uint dwClsContext,
        ref Guid riid,
        out nint ppv);

    [DllImport("Ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [DllImport("Ole32.dll", ExactSpelling = true)]
    private static extern void CoTaskMemFree(nint pv);

    [DllImport("Ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("Ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(ref PropVariant propVariant);

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        ref Guid riid,
        nint activationParams,
        nint completionHandler,
        out nint activationOperation);

    [DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateEventW(
        nint lpEventAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bManualReset,
        [MarshalAs(UnmanagedType.Bool)] bool bInitialState,
        nint lpName);

    [DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetEvent(nint hEvent);

    [DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);

    [DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint WaitForMultipleObjects(
        uint nCount,
        nint* lpHandles,
        [MarshalAs(UnmanagedType.Bool)] bool bWaitAll,
        uint dwMilliseconds);

    [DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [DllImport("Kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryPerformanceCounter(out long lpPerformanceCount);

    [DllImport("Kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryPerformanceFrequency(out long lpFrequency);
}
