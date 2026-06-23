using Cpal;

Device? maybeDevice;
if (args.Length > 0)
{
    var id = DeviceId.Parse(args[0]);
    maybeDevice = Platform.HostFromId(id.Host).DeviceById(id);
}
else
{
    maybeDevice = Platform.DefaultHost().DefaultOutputDevice();
}
if (!maybeDevice.HasValue)
{
    Console.WriteLine("No default output device.");
    return;
}

var device = maybeDevice.Value;
var supportedConfig = device.DefaultOutputConfig();
var config = supportedConfig.Config();
var sampleFormat = supportedConfig.SampleFormat;

Console.WriteLine($"Device: {device}");
Console.WriteLine($"Config: {config.Channels}ch, {config.SampleRate} Hz, {sampleFormat.ToDisplayString()}");
Console.WriteLine("Playing 440 Hz for 500 ms...");

var phase = 0.0;
var phaseStep = 440.0 * 2.0 * Math.PI / config.SampleRate;

using var stream = device.BuildOutputStreamRaw(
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
    error => Console.Error.WriteLine($"Stream error: {error.Kind} - {error.Message}"));

stream.Play();
Thread.Sleep(500);
TryPause(stream);

Console.WriteLine("Done.");

static void TryPause(IStream stream)
{
    try
    {
        stream.Pause();
    }
    catch (CpalException ex) when (ex.Kind == ErrorKind.UnsupportedOperation)
    {
    }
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
