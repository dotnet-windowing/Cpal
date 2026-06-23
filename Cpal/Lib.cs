using System.Runtime.InteropServices;

namespace Cpal;

public readonly record struct DeviceId(HostId Host, string Id)
{
    public override string ToString()
    {
        return $"{Host.ToDisplayString()}:{Id}";
    }

    public static DeviceId Parse(string text)
    {
        var separator = text.IndexOf(':');
        if (separator <= 0 || separator == text.Length - 1)
        {
            throw new CpalException(
                ErrorKind.InvalidInput,
                $"Failed to parse device ID '{text}': expected 'host:device_id' format.");
        }

        var host = HostIdExtensions.Parse(text[..separator]);
        return new DeviceId(host, text[(separator + 1)..]);
    }

    public static DeviceId? TryParse(string text)
    {
        try
        {
            return Parse(text);
        }
        catch (CpalException)
        {
            return null;
        }
    }
}

public record struct BufferSize
{
    public readonly record struct Default;

    public readonly record struct Fixed(uint FrameCount);

    private const byte DefaultTag = 0;
    private const byte FixedTag = 1;

    private byte _tag;
    private Default _default;
    private Fixed _fixed;

    public BufferSize(Default value)
    {
        this = default;
        _tag = DefaultTag;
        _default = value;
    }

    public BufferSize(Fixed value)
    {
        this = default;
        _tag = FixedTag;
        _fixed = value;
    }

    public static BufferSize DefaultValue => new(new Default());

    public static BufferSize FixedValue(uint frameCount) => new(new Fixed(frameCount));

    public bool TryGetValue(out Default value)
    {
        value = _default;
        return _tag == DefaultTag;
    }

    public bool TryGetValue(out Fixed value)
    {
        value = _fixed;
        return _tag == FixedTag;
    }

    public bool IsDefault => _tag == DefaultTag;

    public uint? FixedFrameCount => _tag == FixedTag ? _fixed.FrameCount : null;
}

public readonly record struct StreamConfig(ushort Channels, uint SampleRate, BufferSize BufferSize);

public record struct SupportedBufferSize
{
    public readonly record struct Range(uint Min, uint Max);

    public readonly record struct Unknown;

    private const byte UnknownTag = 0;
    private const byte RangeTag = 1;

    private byte _tag;
    private Range _range;
    private Unknown _unknown;

    public SupportedBufferSize(Range value)
    {
        this = default;
        _tag = RangeTag;
        _range = value;
    }

    public SupportedBufferSize(Unknown value)
    {
        this = default;
        _tag = UnknownTag;
        _unknown = value;
    }

    public static SupportedBufferSize UnknownValue => new(new Unknown());

    public static SupportedBufferSize RangeValue(uint min, uint max) => new(new Range(min, max));

    public bool TryGetValue(out Range value)
    {
        value = _range;
        return _tag == RangeTag;
    }

    public bool TryGetValue(out Unknown value)
    {
        value = _unknown;
        return _tag == UnknownTag;
    }
}

public readonly record struct SupportedStreamConfigRange(
    ushort Channels,
    uint MinSampleRate,
    uint MaxSampleRate,
    SupportedBufferSize BufferSize,
    SampleFormat SampleFormat)
{
    public SupportedStreamConfig WithSampleRate(uint sampleRate)
    {
        return TryWithSampleRate(sampleRate)
            ?? throw new CpalException(ErrorKind.UnsupportedConfig, "Sample rate is out of range.");
    }

    public SupportedStreamConfig? TryWithSampleRate(uint sampleRate)
    {
        return MinSampleRate <= sampleRate && sampleRate <= MaxSampleRate
            ? new SupportedStreamConfig(Channels, sampleRate, BufferSize, SampleFormat)
            : null;
    }

    public SupportedStreamConfig WithMaxSampleRate()
    {
        return new SupportedStreamConfig(Channels, MaxSampleRate, BufferSize, SampleFormat);
    }

    public bool ContainsRate(uint rate)
    {
        return MinSampleRate <= rate && rate <= MaxSampleRate;
    }

    public SupportedStreamConfig? TryWithStandardSampleRate()
    {
        foreach (var rate in new[] { CpalConstants.SampleRate48K, CpalConstants.SampleRateCd })
        {
            if (ContainsRate(rate))
            {
                return WithSampleRate(rate);
            }
        }

        return null;
    }

    public SupportedStreamConfig WithStandardSampleRate()
    {
        return TryWithStandardSampleRate()
            ?? throw new CpalException(
                ErrorKind.UnsupportedConfig,
                "No standard sample rate (48000 or 44100 Hz) in supported range.");
    }
}

public readonly record struct SupportedStreamConfig(
    ushort Channels,
    uint SampleRate,
    SupportedBufferSize BufferSize,
    SampleFormat SampleFormat)
{
    public StreamConfig Config()
    {
        return new StreamConfig(Channels, SampleRate, Cpal.BufferSize.DefaultValue);
    }
}

public readonly struct Data
{
    private readonly Memory<byte> _bytes;
    private readonly nint _pointer;
    private readonly int _byteLength;

    public Data(Memory<byte> bytes, int length, SampleFormat sampleFormat)
    {
        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        var requiredBytes = checked(length * sampleFormat.SampleSize());
        if (bytes.Length < requiredBytes)
        {
            throw new ArgumentException("The memory block is too small for the declared sample count and format.", nameof(bytes));
        }

        _bytes = bytes;
        _pointer = 0;
        _byteLength = requiredBytes;
        Length = length;
        SampleFormat = sampleFormat;
    }

    private Data(nint pointer, int length, SampleFormat sampleFormat)
    {
        if (pointer == 0)
        {
            throw new ArgumentNullException(nameof(pointer));
        }

        if (length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        _bytes = default;
        _pointer = pointer;
        _byteLength = checked(length * sampleFormat.SampleSize());
        Length = length;
        SampleFormat = sampleFormat;
    }

    internal static Data FromPointer(nint pointer, int length, SampleFormat sampleFormat)
    {
        return new Data(pointer, length, sampleFormat);
    }

    public int Length { get; }

    public SampleFormat SampleFormat { get; }

    public int ByteLength => _byteLength;

    public unsafe ReadOnlySpan<byte> Bytes => _pointer != 0
        ? new ReadOnlySpan<byte>((void*)_pointer, ByteLength)
        : _bytes.Span[..ByteLength];

    public unsafe Span<byte> BytesMut => _pointer != 0
        ? new Span<byte>((void*)_pointer, ByteLength)
        : _bytes.Span[..ByteLength];

    public ReadOnlySpan<TSample> AsReadOnlySpan<TSample>()
        where TSample : unmanaged
    {
        EnsureSampleFormat<TSample>();
        return MemoryMarshal.Cast<byte, TSample>(Bytes);
    }

    public Span<TSample> AsSpan<TSample>()
        where TSample : unmanaged
    {
        EnsureSampleFormat<TSample>();
        return MemoryMarshal.Cast<byte, TSample>(BytesMut);
    }

    private void EnsureSampleFormat<TSample>()
        where TSample : unmanaged
    {
        var expected = SampleFormatExtensions.FromSampleType<TSample>();
        if (expected != SampleFormat)
        {
            throw new CpalException(
                ErrorKind.InvalidInput,
                $"Host supplied incorrect sample type. Expected {SampleFormat.ToDisplayString()}, got {expected.ToDisplayString()}.");
        }
    }
}

public static class CpalConstants
{
    public const uint SampleRateCd = 44_100;
    public const uint SampleRate48K = 48_000;

    public static ReadOnlySpan<uint> CommonSampleRates =>
    [
        5512, 8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000, 64000, 88200,
        96000, 176400, 192000, 352800, 384000, 705600, 768000, 1411200, 1536000, 2822400,
        3072000, 5644800, 6144000, 11289600, 12288000, 22579200, 24576000,
    ];
}
