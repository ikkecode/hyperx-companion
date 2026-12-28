# HyperX Companion

A lightweight Windows 10/11 system tray utility for the **HyperX Cloud III S Wireless** (`VID_03F0&PID_06BE`), built with **.NET 10 WPF (Windows 11 Fluent)**.

## Features

- **Switch microphones from the headset**: toggle Mute twice within 2s (mute/unmute or unmute/mute) or hold the Mute button (~3s) to switch between your headset microphone and a secondary microphone.
- **Hardware mute sync**: keeps Windows default microphone mute in sync with the headset's physical Mute button.
- **System tray icon & battery**: 32x32 dynamic tray badge showing default microphone, mute state, and battery percentage, plus a native Fluent context menu.
- **Native Windows 11 Settings & notifications**: configure microphones, mute/switch behavior, tray icon visibility, Windows toast notifications, low-battery warnings, and Start with Windows in one place.

## Download

Grab the latest release from [GitHub Releases](https://github.com/ikkecode/hyperx-companion/releases/latest):

- **`HyperXCompanion-v*-win-x64.zip`**: small (~130 KB), requires [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
- **`HyperXCompanion-v*-win-x64-standalone.zip`**: self-contained, no .NET runtime required.

Extract `HyperXCompanion.exe` anywhere and run it. Settings are saved to `%AppData%\HyperXCompanion\settings.json`.

## Build & Publish

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows:

```powershell
dotnet publish src/HyperXCompanion/HyperXCompanion.csproj -c Release -r win-x64 -o dist
& "dist\HyperXCompanion.exe" --settings
```

## Credits

- App and tray headset glyph based on the `headset` icon from [Lucide](https://lucide.dev) (ISC License).
