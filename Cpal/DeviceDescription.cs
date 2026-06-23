namespace Cpal;

public sealed record DeviceDescription(
    string Name,
    string? Manufacturer,
    string? Driver,
    DeviceType DeviceType,
    InterfaceType InterfaceType,
    DeviceDirection Direction,
    string? Address,
    IReadOnlyList<string> Extended)
{
    public bool SupportsInput => Direction is DeviceDirection.Input or DeviceDirection.Duplex;

    public bool SupportsOutput => Direction is DeviceDirection.Output or DeviceDirection.Duplex;

    public override string ToString()
    {
        var text = Name;

        if (!string.IsNullOrEmpty(Manufacturer))
        {
            text += $" ({Manufacturer})";
        }

        if (DeviceType != DeviceType.Unknown)
        {
            text += $" [{DeviceType.ToDisplayString()}]";
        }

        if (InterfaceType != InterfaceType.Unknown)
        {
            text += $" via {InterfaceType.ToDisplayString()}";
        }

        return text;
    }
}

public enum DeviceType
{
    Speaker,
    Microphone,
    Headphones,
    Headset,
    Earpiece,
    Handset,
    HearingAid,
    Dock,
    Tuner,
    Virtual,
    Unknown,
}

public enum InterfaceType
{
    BuiltIn,
    Usb,
    Bluetooth,
    Pci,
    FireWire,
    Thunderbolt,
    Hdmi,
    Line,
    Spdif,
    Network,
    Virtual,
    DisplayPort,
    Aggregate,
    Unknown,
}

public enum DeviceDirection
{
    Input,
    Output,
    Duplex,
    Unknown,
}

public sealed class DeviceDescriptionBuilder
{
    private readonly List<string> _extended = [];
    private string? _address;
    private DeviceDirection _direction = DeviceDirection.Unknown;
    private string? _driver;
    private InterfaceType _interfaceType = global::Cpal.InterfaceType.Unknown;
    private string? _manufacturer;
    private DeviceType _deviceType = global::Cpal.DeviceType.Unknown;

    public DeviceDescriptionBuilder(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public DeviceDescriptionBuilder Manufacturer(string manufacturer)
    {
        _manufacturer = manufacturer;
        return this;
    }

    public DeviceDescriptionBuilder Driver(string driver)
    {
        _driver = driver;
        return this;
    }

    public DeviceDescriptionBuilder DeviceType(DeviceType deviceType)
    {
        _deviceType = deviceType;
        return this;
    }

    public DeviceDescriptionBuilder InterfaceType(InterfaceType interfaceType)
    {
        _interfaceType = interfaceType;
        return this;
    }

    public DeviceDescriptionBuilder Direction(DeviceDirection direction)
    {
        _direction = direction;
        return this;
    }

    public DeviceDescriptionBuilder Address(string address)
    {
        _address = address;
        return this;
    }

    public DeviceDescriptionBuilder Extended(IEnumerable<string> lines)
    {
        _extended.Clear();
        _extended.AddRange(lines);
        return this;
    }

    public DeviceDescriptionBuilder AddExtendedLine(string line)
    {
        _extended.Add(line);
        return this;
    }

    public DeviceDescription Build()
    {
        return new DeviceDescription(
            Name,
            _manufacturer,
            _driver,
            _deviceType,
            _interfaceType,
            _direction,
            _address,
            _extended.ToArray());
    }
}

public static class DeviceDescriptionHelpers
{
    public static DeviceDirection DirectionFromCaps(bool hasInput, bool hasOutput)
    {
        return (hasInput, hasOutput) switch
        {
            (true, true) => DeviceDirection.Duplex,
            (true, false) => DeviceDirection.Input,
            (false, true) => DeviceDirection.Output,
            _ => DeviceDirection.Unknown,
        };
    }

    public static DeviceDirection DirectionFromCounts(ushort? inputChannels, ushort? outputChannels)
    {
        return DirectionFromCaps(inputChannels is > 0, outputChannels is > 0);
    }
}

public static class DeviceDescriptionDisplayExtensions
{
    public static string ToDisplayString(this DeviceType deviceType)
    {
        return deviceType switch
        {
            DeviceType.Speaker => "Speaker",
            DeviceType.Microphone => "Microphone",
            DeviceType.Headphones => "Headphones",
            DeviceType.Headset => "Headset",
            DeviceType.Earpiece => "Earpiece",
            DeviceType.Handset => "Handset",
            DeviceType.HearingAid => "Hearing Aid",
            DeviceType.Dock => "Dock",
            DeviceType.Tuner => "Tuner",
            DeviceType.Virtual => "Virtual",
            _ => "Unknown",
        };
    }

    public static string ToDisplayString(this InterfaceType interfaceType)
    {
        return interfaceType switch
        {
            InterfaceType.BuiltIn => "Built-in",
            InterfaceType.Usb => "USB",
            InterfaceType.Bluetooth => "Bluetooth",
            InterfaceType.Pci => "PCI",
            InterfaceType.FireWire => "FireWire",
            InterfaceType.Thunderbolt => "Thunderbolt",
            InterfaceType.Hdmi => "HDMI",
            InterfaceType.Line => "Line",
            InterfaceType.Spdif => "S/PDIF",
            InterfaceType.Network => "Network",
            InterfaceType.Virtual => "Virtual",
            InterfaceType.DisplayPort => "DisplayPort",
            InterfaceType.Aggregate => "Aggregate",
            _ => "Unknown",
        };
    }

    public static string ToDisplayString(this DeviceDirection direction)
    {
        return direction switch
        {
            DeviceDirection.Input => "Input",
            DeviceDirection.Output => "Output",
            DeviceDirection.Duplex => "Duplex",
            _ => "Unknown",
        };
    }
}
