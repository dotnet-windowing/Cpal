# Cpal

Cpal is a C# port of the Rust [cpal](https://github.com/RustAudio/cpal) cross-platform audio library. The port keeps the Rust API shape where it makes sense: Rust traits are represented as C# interfaces, `Option<T>` maps to nullable values, Rust errors map to `CpalException`, and tagged unions are represented as record structs with explicit variants.

The current implementation targets .NET 10 and uses low-level interop for platform backends. The WASAPI backend avoids `ComImport` and uses raw COM/vtable calls to stay friendlier to Native AOT.

## Status

Implemented backends:

- WASAPI on Windows
- ALSA on Linux

The platform layer uses `OperatingSystem.IsWindows()` and `OperatingSystem.IsLinux()` for runtime backend dispatch.

## Features

- Host and device enumeration
- Default input/output devices
- Supported stream config probing
- Raw and typed input/output streams
- Stream play/pause/dispose
- Stream timestamps
- WASAPI shared-mode input/output and loopback capture
- ALSA non-blocking streams with `pollfd` + self-pipe wakeup
- ALSA xrun/suspend recovery, fixed/default buffer handling, and hardware timestamp fallback logic

## Requirements

- .NET 10 SDK
- Windows for WASAPI
- Linux with `libasound.so.2` for ALSA

On Debian/Ubuntu/WSL:

```bash
sudo apt-get update
sudo apt-get install -y libasound2t64 libasound2-dev alsa-utils
```

For WSLg audio through PulseAudio, install the ALSA PulseAudio plugin and add a default ALSA route:

```bash
sudo apt-get install -y libasound2-plugins pulseaudio-utils

cat > ~/.asoundrc <<'EOF'
pcm.!default {
    type pulse
}

ctl.!default {
    type pulse
}
EOF
```

## Build

```bash
dotnet build Cpal.slnx
```

## Examples

Enumerate hosts and devices:

```bash
dotnet run --project examples/EnumerateDevices/EnumerateDevices.csproj
```

Play a short beep on the default output device:

```bash
dotnet run --project examples/BeepOutput/BeepOutput.csproj
```

Capture a short input meter sample:

```bash
dotnet run --project examples/InputMeter/InputMeter.csproj
```

Capture loopback audio on Windows/WASAPI:

```bash
dotnet run --project examples/LoopbackCapture/LoopbackCapture.csproj
```

Examples that use input/output devices can also take a device ID:

```bash
dotnet run --project examples/BeepOutput/BeepOutput.csproj -- alsa:default
dotnet run --project examples/BeepOutput/BeepOutput.csproj -- alsa:null
```

## Repository Layout

- `Cpal/` - library source
- `Cpal/Host/Wasapi/` - WASAPI backend
- `Cpal/Host/Alsa/` - ALSA backend
- `Cpal/Platform/` - runtime platform dispatch and tagged backend wrappers
- `examples/` - small runnable examples

## Notes

This repository is still a port-in-progress. WASAPI and ALSA are functional, but more validation is needed on real Linux hardware for `hw:*`/`plughw:*`, USB device hotplug, suspend/resume, and hardware-specific ALSA timestamp paths.
