namespace Cpal;

public enum ErrorKind
{
    DeviceBusy,
    DeviceChanged,
    DeviceNotAvailable,
    HostUnavailable,
    InvalidInput,
    PermissionDenied,
    RealtimeDenied,
    ResourceExhausted,
    StreamInvalidated,
    UnsupportedConfig,
    UnsupportedOperation,
    Xrun,
    BackendError,
    Other,
}

public sealed class CpalException : Exception
{
    public CpalException(ErrorKind kind)
        : base(kind.ToDisplayString())
    {
        Kind = kind;
    }

    public CpalException(ErrorKind kind, string message)
        : base(message)
    {
        Kind = kind;
    }

    public CpalException(ErrorKind kind, string message, Exception innerException)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public ErrorKind Kind { get; }
}

public static class ErrorKindExtensions
{
    public static string ToDisplayString(this ErrorKind kind)
    {
        return kind switch
        {
            ErrorKind.DeviceBusy =>
                "The requested device is temporarily busy. Another application or stream may be using it.",
            ErrorKind.DeviceChanged =>
                "The audio route changed. The stream was automatically rerouted to a different device.",
            ErrorKind.DeviceNotAvailable =>
                "The requested audio device is not available. It may have been disconnected.",
            ErrorKind.HostUnavailable =>
                "The requested audio host is not available. The subsystem or daemon may not be installed or running.",
            ErrorKind.InvalidInput => "Invalid input or argument.",
            ErrorKind.PermissionDenied => "Permission denied. Grant the required access and retry.",
            ErrorKind.RealtimeDenied =>
                "Real-time scheduling was refused for the audio thread. Audio may be subject to increased latency or glitches under load.",
            ErrorKind.ResourceExhausted =>
                "An OS resource limit was reached. Freeing resources and retrying may succeed.",
            ErrorKind.StreamInvalidated =>
                "The stream configuration is no longer valid and must be rebuilt.",
            ErrorKind.UnsupportedConfig =>
                "The requested stream configuration is not supported by the device.",
            ErrorKind.UnsupportedOperation => "The requested operation is not supported.",
            ErrorKind.Xrun => "A buffer underrun or overrun occurred.",
            ErrorKind.BackendError => "The audio backend returned an unclassified error.",
            _ => "An error occurred.",
        };
    }
}
