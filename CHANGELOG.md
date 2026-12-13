# Changelog

## v1.1.5 (2026-12-13)

### Fixed
- **Watch Dogs 1 Weapon Wheel Slot Mapping (Fixes #3, #5)**: Corrected `AmmoWeaponIdentifier.WeaponFromWheelPos()` to match Watch Dogs 1's actual 4-cardinal firearm wheel layout (`Top` = Pistols, `Right` = Assault Rifles / SMGs, `Bottom` = Sniper Rifles / Grenade Launchers, `Left` = Shotguns) and kept all 4 diagonal slots as non-firearm gadgets (`""`). Previously, selecting Assault Rifles (`Right`) predicted Sniper (single-shot trigger wall instead of full-auto kick), selecting Shotguns (`Left`) was ignored, and diagonal gadgets overwrote the active gun.
- **0 ms Instant R2 Trigger Arming & Atomic HID Output Locking (`DualSenseHid.cs`, `Program.cs`)**:
  - Lowered L2 arming threshold from `28` to `8` and added an immediate 0 ms edge arm/disarm directly inside the 600 Hz `InputLoop`, ensuring R2's weapon wall or full-auto kick is fully armed before fast/simultaneous L2+R2 pulls cross `TakeUp` (while keeping R2 100% `Off` for sprinting when L2 is released).
  - Moved all `DualSenseHid` report construction (`NewReportLocked`) and per-trigger deduplication inside `lock (_writeLock)`, eliminating cross-thread buffer clearing races, and set `O_FLAG0` per changed trigger side (`0x04` / `0x08`) so arming R2 never needlessly re-sends L2.
  - Invalidated trigger dedup cache on `config.ini` hot-reload so trigger slider changes take effect immediately.
- **Exit Log Spam (`Program.cs`)**: Guarded the `"Lua 状态桥已上线"` log line with `_gameRunning` so closing the game no longer repeats that line during the 2.2 s stale window.

## v1.1.4 (2026-12-13)

### Fixed
- **False "Standalone Fallback" Status on Alt+Tab Pause & Main Menu Loading (Fixes #4)**:
  - **Control Hub (`MainWindow.xaml.cs`)**: When the player Alt+Tabs out of Watch Dogs 1, the game pauses its Lua `OnUpdate` loop after 2.2 s, which previously caused the sidebar status to falsely flip to "Standalone Fallback". The Hub now compares `ds5_state.txt`'s timestamp against the running `watch_dogs` process start time and displays **"Lua Bridge Connected · Paused in background / loading"** whenever Lua has already been active during the current game session (and shows a brief "Waiting to enter world" state during the first 35 s of startup when NexusTools is detected).
  - **Core Engine (`Program.cs`)**: Delayed printing the fallback log notice during the initial main-menu/loading window until 25 s of foreground time without Lua (or actual in-game rumble/fire without Lua), and logs `"Lua 状态桥已上线，当前运行于完整模式！"` as soon as `ds5_state.txt` goes live so engine logs clearly reflect the active full mode.

## v1.1.3 (2026-12-13)

- Fixed integer-valued decimal counters being discarded when the wheel monitor is unavailable. The Lua bridge now samples all six feedback channels on every update.
- Added provisional L1 + right stick profile selection when the game monitor is absent. A game wheel event or a recent single-channel decrease can correct it. The six category mappings do not distinguish all eight preset types. Vanilla layout and timing still need player verification.
- Added dashboard feedback source, diagnostic snapshot, Lua update reminder and offline replay tests.
- Redesigned the bilingual hub with a Chicago network motif, multi-resolution app and tray icon, and optional desktop shortcut.
- **Upgrade** Close the game, update the hub, then use Setup & About → Install / Update Plugins once.

## v1.1.2 (2026-12-12)

### Fixed
- **Zero In-Game Vibration Without NexusTools / Lua Bridge (`Program.cs`)**: Previously, when a player ran pure Vanilla Watch Dogs 1 without installing `TroploNexusTools` (or before `ds5_state.txt` went live), `TickStandalone` kept `_isLiveInWorld = false` and blocked all haptics and triggers even while actively playing in-game. Now, whenever `Watch_Dogs.exe` is in the foreground (and not in Map/Pause), the engine automatically activates **Standalone Fallback Mode**:
  - Immediately forwards `<2 ms` native game XInput rumble into DualSense 4-channel HD voice-coil waveforms (`XInputHapticBridge`) with zero main-menu false rumble.
  - Activates gentle L2 aim damping, crisp R2 trigger wall, and gun-fire HD impulse while holding L2 (staying completely `Off` in menus and while sprinting).
  - Enables explosion/impact audio haptics once active gameplay rumble/firing is detected, and hot-switches seamlessly to full 8-tier/driving/speaker mode the instant `ds5_bridge` comes online.

### Added
- **NexusTools / ASI Loader Prerequisite Detection (`DiagnosticsHelper.cs`, `MainWindow.xaml`)**:
  - Upgraded the Setup & About status area to a clean 2×2 grid adding a dedicated **NexusTools / ASI Loader** indicator (`dinput8.dll` / `TroploNexusTools*` check) plus a clear amber notice banner whenever a valid Vanilla Watch Dogs folder is missing the prerequisite loader.
  - Added ASI / NexusTools detection directly to exported diagnostic logs (`Export Diagnostic Log`) and updated the sidebar game status readout to clearly indicate `Standalone Fallback` when running without the Lua bridge.

## v1.1.1 (2026-12-11)

### Changed
- **PS5 Telemetry-Calibrated GTA 6 Driving Triggers & Controller Body Micro-Vibration (`VehicleTriggers` + `VehicleHaptics` + `WasapiDirectOut`)**:
  - Calibrated directly against real PS5 DualSense USB HID (`0x02`) & 4-channel 48 kHz LRA audio captures (Muscle Car reference, scaled across all 7 vehicle classes: Sedan, Muscle, Sports, Offroad/SUV, Heavy, Bike, Boat).
  - Replaced heavy brake pushback and ABS trigger buzz with ultra-light DualSense native `0x21` (`FeedbackZones`): smooth natural pull across `0%–70%`, subtle Level 1–2 tactile cues in `70%–100%` while moving forward, and automatic `0x05 Off` on L2 when stationary or reversing.
  - Added a dedicated DualSense voice-coil (`ch2`/`ch3`) dual-peak (`90–154 Hz` primary + `0.5x` sub-harmonic on Muscle, scaled per class) mid-travel pedal micro-vibration layer (`48%–94%` press depth, RMS `0.020–0.042`), smoothly rising in frequency with press depth & gear RPM and fading cleanly to zero at full pull (`94%–100%`).

### Fixed
- **Gyro Aiming Thread Safety & In-Vehicle L2 Guard (`GyroAimController`)**: Added thread synchronization around `SendInput`, deferred `ResetBias()` cleanly onto the input loop thread, and prevented native mouse gyro from hijacking L2 (brake/reverse) while driving.
- **Clean HID Shutdown (`DualSenseHid`)**: Calls `CancelIoEx` on the dedicated read handle before closing to prevent exit delays on certain USB/wireless bridge drivers.

## v1.1.0 (2026-12-11)

### Added
- **Optional Gyro Aiming for Shooting (`GyroAimController`, Off by Default)**: Full-featured motion aiming card in **Touchpad & Controls** compatible with **Standard DualSense (`0x0CE6`) & DualSense Edge (`0x0DF2`)**, **Vanilla Watch Dogs 1, Windy City / Modpacks, and Mod-Free Standalone mode**:
  - **Factory IMU `0x05` Calibration & Auto-Zero**: Reads Sony's USB Feature Report `0x05` calibration table on classic DualSense and recognizes firmware pre-calibrated IMU (`0.0625°/s`) on DualSense Edge, combined with continuous stillness auto-zero drift tracking.
  - **Dual Output Engines**:
    - **Virtual Right Stick · Anti-Deadzone (Recommended)**: Circular anti-deadzone compensation (`18%` default) with stick-blend fadeout and adaptive jitter smoothing — zero KB/M HUD icon flicker and retains native aim assist.
    - **Native Mouse · 1:1 Zero-Deadzone**: 600 Hz raw `SendInput` sub-pixel output using the controller's hardware 3 MHz `SensorTimestamp`. While holding L2 to aim with ViGEm active, temporarily silences virtual gamepad axes/triggers and routes aim/fire/movement cleanly via native RMB/LMB/WASD + unified mouse stream, eliminating Watch Dogs 1's notorious mixed-input stutter.
  - **Fine-Grained Controls & Live Hot-Reload**: Configurable activation (`Hold L2` / `Always On`), horizontal space (`Hybrid Yaw+Roll` / `Yaw Only` / `Roll Only`), independent X/Y sensitivity, anti-deadzone, jitter smoothing, X/Y invert, and optional in-vehicle L2 aiming. `DS5Engine` now hot-reloads `config.ini` within ~600 ms with no restart required.
- **Control Hub Single-Instance Guard & Tray Wakeup**: Launching `WatchDogs_DS5.exe` while it is already minimized to the system tray now brings the existing window to the foreground instead of spawning duplicate tray instances.

### Improved
- **USB Wired, Pico 2 W (`DS5Dongle`) & HauteAdapter Wireless Bridge Compatibility**:
  - Split `DualSenseHid` into dedicated independent read and write handles (`_readHandle` + locked `_writeHandle`) with `AboveNormal` input thread priority, eliminating 600 Hz input stalls caused by 50 ms lightbar/trigger writes on Windows synchronous handles.
  - Upgraded `HapticEngine` and `DualSenseMic` WASAPI endpoint discovery to match by USB hardware Instance ID (`VID_054C` + `PID_0CE6`/`PID_0DF2`) first (prioritizing 4-channel render endpoints) plus adapter name fallbacks (`DS5Dongle`, `HauteAdapter`), guaranteeing reliable 4ch HD haptics, speaker, and mic detection across wired USB and wireless USB bridge adapters.
  - Disabled `ViGEmPad.AutoSubmitReport` in favor of full-state deduplication with a single atomic `SubmitReport()` per changed frame, reducing kernel IOCTL traffic by >85%.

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
