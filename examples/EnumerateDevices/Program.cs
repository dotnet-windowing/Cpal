using Cpal;

Console.WriteLine("Available hosts:");
foreach (var hostId in Platform.AvailableHosts())
{
    Console.WriteLine($"  {hostId.Name()} ({hostId.ToDisplayString()})");
}

var host = Platform.DefaultHost();
Console.WriteLine();
Console.WriteLine($"Default host: {host.Id.Name()}");

Console.WriteLine();
Console.WriteLine("Devices:");
foreach (var device in host.Devices())
{
    PrintDevice(device);
}

Console.WriteLine();
PrintDefaultDevice("Default input", host.DefaultInputDevice(), static device => device.DefaultInputConfig());
PrintDefaultDevice("Default output", host.DefaultOutputDevice(), static device => device.DefaultOutputConfig());

static void PrintDevice(Device device)
{
    try
    {
        var description = device.Description();
        Console.WriteLine($"  {description.Name}");
        Console.WriteLine($"    id: {device.Id()}");
        Console.WriteLine($"    direction: {description.Direction.ToDisplayString()}");
        Console.WriteLine($"    type: {description.DeviceType.ToDisplayString()}");
        Console.WriteLine($"    interface: {description.InterfaceType.ToDisplayString()}");
        if (!string.IsNullOrWhiteSpace(description.Manufacturer))
        {
            Console.WriteLine($"    manufacturer: {description.Manufacturer}");
        }

        if (!string.IsNullOrWhiteSpace(description.Driver))
        {
            Console.WriteLine($"    driver: {description.Driver}");
        }

        Console.WriteLine($"    input: {device.SupportsInput()}, output: {device.SupportsOutput()}");
    }
    catch (CpalException ex)
    {
        Console.WriteLine($"  <device unavailable>: {ex.Kind} - {ex.Message}");
    }
}

static void PrintDefaultDevice(
    string label,
    Device? maybeDevice,
    Func<Device, SupportedStreamConfig> defaultConfig)
{
    Console.WriteLine(label + ":");
    if (!maybeDevice.HasValue)
    {
        Console.WriteLine("  none");
        return;
    }

    var device = maybeDevice.Value;
    Console.WriteLine($"  device: {device}");

    try
    {
        var config = defaultConfig(device);
        Console.WriteLine(
            $"  config: {config.Channels}ch, {config.SampleRate} Hz, {config.SampleFormat.ToDisplayString()}, buffer {FormatBufferSize(config.BufferSize)}");
    }
    catch (CpalException ex)
    {
        Console.WriteLine($"  config error: {ex.Kind} - {ex.Message}");
    }
}

static string FormatBufferSize(SupportedBufferSize bufferSize)
{
    if (bufferSize.TryGetValue(out SupportedBufferSize.Range range))
    {
        return range.Min == range.Max
            ? $"{range.Min} frames"
            : $"{range.Min}-{range.Max} frames";
    }

    return "unknown";
}
