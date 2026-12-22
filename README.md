# Synkro

Multi-speaker audio router for Windows. Captures system audio and plays through multiple speakers simultaneously with auto delay compensation, per-device volume/fine-tune, and stereo L/R channel separation.

![Synkro UI](UI.png)

## Features

- **Multi-output routing** — play system audio through 2+ speakers at the same time
- **Auto delay compensation** — syncs wired and Bluetooth speakers automatically
- **Per-device fine-tune** — adjust timing per speaker (±300ms) for perfect sync
- **Stereo L/R separation** — assign Left or Right channel to individual speakers
- **Volume boost up to 500%** — soft compression keeps peaks from clipping
- **Mute and level meter** per output
- **Auto reconnect** — an unplugged or switched-off speaker keeps its settings and resumes when it returns
- **Follow system volume** — optionally apply Windows volume and mute to every output
- **Runs in the background** — tray icon, start with Windows, start playing on launch
- **Source selector** — choose which audio device to capture from (supports VB-Audio Virtual Cable, FxSound, etc.)
- **Format auto-detection** — resamples when capture and output devices use different sample rates
- **Dark theme UI** — clean, minimal interface

## Use case

You have wired speakers + Bluetooth speakers and want them all playing your PC audio in sync. Or you have 2 speakers and want true stereo separation (one plays Left, the other plays Right).

## Requirements

- **Windows 10/11** (64-bit)
- **.NET 8 Desktop Runtime** — [Download here](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) (select ".NET Desktop Runtime" for Windows x64)
- At least **2 audio output devices**

## Quick start

1. Download `Synkro.exe` from [Releases](https://github.com/phatMT97/Synkro/releases)
2. Run the app
3. Select **Source** (the audio device to capture from)
4. Click **+ Add Output Device** for each speaker you want
5. Select the device from the dropdown, adjust volume
6. Click **Start**

## Stereo L/R separation

To split stereo across 2 speakers (one Left, one Right):

1. You need a virtual audio device as the capture source (e.g., [VB-Audio Virtual Cable](https://vb-audio.com/Cable/) — free)
2. Set the virtual device as Windows default output
3. In Synkro, set **Source** = the virtual device
4. Add 2 output devices, set one to **L** and the other to **R**
5. Start — each speaker plays only its assigned channel

Without a virtual device, the capture source always plays native stereo audio (from the OS). L/R filtering only works on output devices routed through Synkro.

### Using FxSound with L/R Separation
If you route audio through **FxSound** (e.g., Windows default output is FxSound, which outputs to VB-Cable):
- FxSound's spatial effects will mix the Left and Right channels before they reach Synkro.
- To prevent this channel bleed, open the FxSound main window and set the **Surround Sound** and **Ambience** sliders to **0** (or turn them off). This ensures FxSound processes Left and Right channels independently, allowing Synkro to split them cleanly.

## Per-device fine-tune

Auto-delay compensates for Bluetooth vs wired latency differences. If sync still isn't perfect:

- Each device has **Sync − / +** buttons (5 ms steps, hold to repeat, click the value to reset)
- If a speaker plays **too early** → increase its fine-tune (+)
- If a speaker plays **too late** → decrease its fine-tune (-)

## Tips

- The left half of the volume slider is 0–100%, the right half is the 100–500% boost. Click the percentage to reset to 100%
- Above 100% the device's own Windows volume is raised too, and put back when you stop
- The source device already plays the audio itself, so an output set to the same device stays silent (playing to it would echo)
- The gear button has the startup, close and system volume options
- Right-click the tray icon to start, stop or exit
- Settings (devices, volume, mute, fine-tune, L/R) are saved automatically

## Build from source

```bash
git clone https://github.com/phatMT97/Synkro.git
cd Synkro

# Build
dotnet build MultiSound/Synkro/Synkro.csproj

# Publish (framework-dependent, ~2MB)
dotnet publish MultiSound/Synkro/Synkro.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true

# Publish (self-contained, ~157MB)
dotnet publish MultiSound/Synkro/Synkro.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

## Tech stack

- C# / .NET 8 / WPF
- [NAudio 2.2.1](https://github.com/naudio/NAudio) — WASAPI loopback capture & output

## License

MIT
