# Changelog

## v1.0.3 (2026-12-11)

### Fixed
- **Setup & About Footer Button Clipping**: Replaced the single-row button strip in the Utilities card with a responsive `WrapPanel` + dedicated right-aligned version footer, preventing the 5th button (`Reset Defaults` / `恢复默认配置`) from clipping in both Chinese and English layouts.
- **OTA Hot-Swap Subfolder Retry Hardening**: Updated `OtaUpdater.cs` hot-swap script (`apply_update.ps1`) to copy files recursively with per-file retry backoff (12 × 300 ms) for all subdirectories including `core\DS5Engine.exe`, preventing missed updates when file handles or antivirus scanners release slowly.

## v1.0.2 (2026-12-11)

### Fixed
- **Standard PS5 DualSense (`PID 0x0CE6`) 48-Byte USB Output Report Support (Fixes #1)**: Standard DualSense controllers report a 48-byte USB HID output report length (`OutLen=48`), whereas DualSense Edge (`PID 0x0DF2`) reports `OutLen=64`. `DualSenseHid` now accepts 48–64 byte USB output reports and writes the exact device-reported `OutputReportByteLength` (all control fields `O_ID..O_BLUE` fit within bytes `0..47`), fixing both detection failure and `WriteFile` rejection on standard DualSense controllers.
- **Auto-Start Controller Name Display**: When `AutoStartEngine=1` is enabled, the Control Hub now completes one non-blocking HID probe before launching `DS5Engine.exe` so the detected controller name displays accurately in the UI and diagnostic reports.

## v1.0.1 (2026-12-11)

### Fixed
- **Universal DualSense & DualSense Edge USB Detection**: Removed the hardcoded `col01` HID path filter in `DualSenseHid.cs` that broke detection on standard Windows single-collection drivers (both standard DualSense `PID 0x0CE6` and DualSense Edge `PID 0x0DF2`, including Pico 2 W USB adapters). Now matches accurately by Sony VID/PID and HID Gamepad capabilities (`UsagePage=0x0001`, `Usage=0x0005`, `OutputReportByteLength=64`), and properly frees `SetupDiDestroyDeviceInfoList` handles.
- **Vanilla Watch Dogs 1 + NexusTools Compatibility**: Automatically creates `data_win64\logs\` during plugin installation and engine startup so Lua `io.open` never silently fails; prevents `loading=1` from locking haptics and triggers when `ds5_monitor` (`Scripts_Loader`) is absent on vanilla installations while keeping full Windy City / Living City modpack behavior intact.

### Added
- **Built-In OTA Online Updates (`OtaUpdater.cs`)**: Rate-limit-free update checks via GitHub Releases redirect, Dashboard update banner, manual "Check Updates" button, verified ZIP downloads, and lossless hot-swap updating that preserves `config.ini` and `logs\`.
- **Automatic Engine/UI Logging & 1-Click Diagnostic Export (`DiagnosticsHelper.cs`)**: Background `DS5Engine.exe` output now logs with timestamps to `logs\ds5_engine.log`, and the Hub provides a 1-click "Export Diagnostic Log" button (Setup page & tray menu) capturing Sony HID enumeration, WASAPI 4ch endpoints, driver/process checks, plugin status, and log tails.
- **ViGEmBus Driver Warning Banner & Offline 1-Click Installer**: Detects missing ViGEmBus driver on Dashboard/Setup and installs the bundled official signed `v1.22.0` driver offline (with GitHub Release fallback).

## v1.0.0 (2026-12-10)

### Added
- **Modern WPF Control Center (`WatchDogs_DS5.exe`)**: Frameless obsidian-dark PS5 × ctOS UI with live glowing DualSense SVG preview, system-tray hosting, instant EN/ZH switching, live trigger/haptic/speaker/lightbar previews, and one-click game plugin install/uninstall.
- **Clean Single-Entry Portable Layout**: Only `WatchDogs_DS5.exe` in the root folder (`core\DS5Engine.exe` hosted silently; `game_files\` managed automatically).
- **Exclusive XAudio2 Phone & Police Radio Router (`zDS5AudioRouter.asi`)**: 2nd-order 4600 Hz HPF + 340 Hz LPF voice-timbre extractor with Utterance Lock and 16-second Active Call Session Memory — callers & police radio play exclusively on the DualSense speaker while keeping Aiden and street NPCs on main speakers.
- **3-Stage ctOS Hacking Speaker SFX**: Synthesized high-clarity 1.5–5 kHz `HackStart`, `HackTick`, and `HackSuccess` chimes.
- **`<2 ms` Native XInput-to-LRA Translator (`XInputHapticBridge`)**: Translates native game XInput rumble events into crisp DualSense voice-coil HD waveforms for car collisions, breakable light poles/props, and two-stage baton melee strikes.
- **8-Tier Weapon Adaptive Triggers & 2-Stage Vehicle Throttle**: Distinct L2 weight resistance + R2 trigger wall / full-auto kick + GTA6-style throttle with 0 ms instant release on Map/Pause.
- **PS5 Native Split-Click & 4-Way Touchpad**: Left-Half Click (Map), Right-Half Click (Phone), On-Foot & In-Vehicle 4-way swipes via pure controller signals (zero keyboard typing).
- **Dynamic RGB Lightbar & 5 Player LEDs**: Strict 2-row + dark-border scan bar detector (zero false yellow flashes), police red/blue flash, and synced Mic Mute LED.
