using Cpal;

Device? maybeDevice;
if (args.Length > 0)
{
    var id = DeviceId.Parse(args[0]);
    maybeDevice = Platform.HostFromId(id.Host).DeviceById(id);
}
else
{
    maybeDevice = Platform.DefaultHost().DefaultInputDevice();
}
if (!maybeDevice.HasValue)
{
    Console.WriteLine("No default input device.");
    return;
}

var device = maybeDevice.Value;
var supportedConfig = device.DefaultInputConfig();
var config = supportedConfig.Config();
var sampleFormat = supportedConfig.SampleFormat;
var callbacks = 0;
var peak = 0.0;
var gate = new object();

Console.WriteLine($"Device: {device}");
Console.WriteLine($"Config: {config.Channels}ch, {config.SampleRate} Hz, {sampleFormat.ToDisplayString()}");
Console.WriteLine("Capturing for 500 ms...");

using var stream = device.BuildInputStreamRaw(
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

stream.Play();
Thread.Sleep(500);
TryPause(stream);

lock (gate)
{
    Console.WriteLine($"Callbacks: {callbacks}");
    Console.WriteLine($"Peak: {peak:0.000}");
}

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
