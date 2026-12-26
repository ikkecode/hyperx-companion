# AGENTS.md

Windows 10/11 .NET 10 WPF (`ThemeMode="System"`) tray utility for the HyperX Cloud III S Wireless (`VID_03F0&PID_06BE`).

## HID Protocol (`VID_03F0&PID_06BE`)

- Interface: `HID\VID_03F0&PID_06BE*COL05*` (`UsagePage 0x01C0`, 64-byte reports, GUID `{4d1e55b2-f16f-11cf-88cb-001111000030}`).
- Output report `0x0C`: `[0x0C, 0x02, 0x03, rw, 0x00, op, val...]` (`rw`: `0x00` = set, `0x01` = get).
- Opcodes:
  - `0x02` (get): link status (`inBuf[6] != 0` = connected)
  - `0x04` (get): hardware mute (`1` = muted, `0` = unmuted)
  - `0x06` (get): battery percentage (`1..100`)
  - `0x16` (get): sidetone / Mic Monitoring (`1` = on, `0` = off)
  - `0x0D` (set): sidetone / Mic Monitoring (`1` = on, `0` = off)

## Build

Windows PowerShell:

```powershell
dotnet build src/HyperXCompanion/HyperXCompanion.csproj -c Release
```

WSL:

```bash
cmd.exe /c "dotnet build D:\Development\hyperx-companion\src\HyperXCompanion\HyperXCompanion.csproj -c Release --disable-build-servers -m:1" < /dev/null
```
