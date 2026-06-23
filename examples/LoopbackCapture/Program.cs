using Cpal;

var host = Platform.DefaultHost();
var maybeDevice = host.DefaultOutputDevice();
if (!maybeDevice.HasValue)
{
    Console.WriteLine("No default output device.");
    return;
}

var device = maybeDevice.Value;
var supportedConfig = device.DefaultOutputConfig();
var config = supportedConfig.Config();
var sampleFormat = supportedConfig.SampleFormat;
var callbacks = 0;
var peak = 0.0;
var gate = new object();

Console.WriteLine($"Loopback device: {device}");
Console.WriteLine($"Config: {config.Channels}ch, {config.SampleRate} Hz, {sampleFormat.ToDisplayString()}");
Console.WriteLine("Playing and capturing system output for 500 ms...");

var phase = 0.0;
var phaseStep = 440.0 * 2.0 * Math.PI / config.SampleRate;

using var captureStream = device.BuildInputStreamRaw(
    config,
    sampleFormat,
    (data, _) =>
    {
        var localPeak = sampleFormat switch
        {
            SampleFormat.F32 => PeakF32(data.AsReadOnlySpan<float>()),
            SampleFormat.I16 => PeakI16(data.AsReadOnlySpan<short>()),
            SampleFormat.U8 => PeakU8(data.AsReadOnlySpan<byte>()),
            _ => 0.0,
        };

        lock (gate)
        {
            callbacks++;
            peak = Math.Max(peak, localPeak);
        }
    },
    error => Console.Error.WriteLine($"Stream error: {error.Kind} - {error.Message}"));

using var outputStream = device.BuildOutputStreamRaw(
    config,
    sampleFormat,
    (data, _) =>
    {
        switch (sampleFormat)
        {
            case SampleFormat.F32:
                WriteF32(data.AsSpan<float>(), config.Channels, ref phase, phaseStep);
                break;
            case SampleFormat.I16:
                WriteI16(data.AsSpan<short>(), config.Channels, ref phase, phaseStep);
                break;
            case SampleFormat.U8:
                WriteU8(data.AsSpan<byte>(), config.Channels, ref phase, phaseStep);
                break;
            default:
                data.BytesMut.Clear();
                break;
        }
    },
    error => Console.Error.WriteLine($"Output stream error: {error.Kind} - {error.Message}"));

captureStream.Play();
outputStream.Play();
Thread.Sleep(500);
outputStream.Pause();
captureStream.Pause();

lock (gate)
{
    Console.WriteLine($"Callbacks: {callbacks}");
    Console.WriteLine($"Peak: {peak:0.000}");
}

static double PeakF32(ReadOnlySpan<float> data)
{
    var peak = 0.0;
    foreach (var sample in data)
    {
        peak = Math.Max(peak, Math.Abs(sample));
    }

    return peak;
}

static double PeakI16(ReadOnlySpan<short> data)
{
    var peak = 0.0;
    foreach (var sample in data)
    {
        peak = Math.Max(peak, Math.Abs(sample / (double)short.MaxValue));
    }

    return peak;
}

static double PeakU8(ReadOnlySpan<byte> data)
{
    var peak = 0.0;
    foreach (var sample in data)
    {
        peak = Math.Max(peak, Math.Abs((sample - 128) / 127.0));
    }

    return peak;
}

static void WriteF32(Span<float> data, ushort channels, ref double phase, double phaseStep)
{
    for (var frame = 0; frame < data.Length / channels; frame++)
    {
        var value = (float)(Math.Sin(phase) * 0.20);
        phase += phaseStep;

        for (var channel = 0; channel < channels; channel++)
        {
            data[frame * channels + channel] = value;
        }
    }
}

static void WriteI16(Span<short> data, ushort channels, ref double phase, double phaseStep)
{
    for (var frame = 0; frame < data.Length / channels; frame++)
    {
        var value = (short)(Math.Sin(phase) * short.MaxValue * 0.20);
        phase += phaseStep;

        for (var channel = 0; channel < channels; channel++)
        {
            data[frame * channels + channel] = value;
        }
    }
}

static void WriteU8(Span<byte> data, ushort channels, ref double phase, double phaseStep)
{
    for (var frame = 0; frame < data.Length / channels; frame++)
    {
        var value = (byte)(128 + Math.Sin(phase) * 127 * 0.20);
        phase += phaseStep;

        for (var channel = 0; channel < channels; channel++)
        {
            data[frame * channels + channel] = value;
        }
    }
}
