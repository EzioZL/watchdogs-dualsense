# Watch Dogs 1 × DualSense Suite — Engineering & Compatibility Invariants

Every future update, refactor, or release **MUST** preserve 100% compatibility across all supported controllers, USB/wireless bridge adapters, and Watch Dogs 1 installations below. Never introduce regressions against any item in this matrix.

## 1. Supported Controllers (Both Mandatory)
- **Standard PS5 DualSense (`VID 0x054C`, `PID 0x0CE6`)**
  - Native USB HID Output Report `0x02` length is **48 bytes** (`OutLen=48`, bytes `0..47`).
  - Uses per-axis factory IMU calibration table in Feature Report `0x05` (`speedPlus + speedMinus > 0`).
- **PS5 DualSense Edge (`VID 0x054C`, `PID 0x0DF2`)**
  - Native USB HID Output Report `0x02` length is **64 bytes** (`OutLen=64`; control fields `0..47` match standard DualSense).
  - Uses firmware pre-calibrated IMU in Feature Report `0x05` (`speedPlus=1024, speedMinus=-1024, range=16384 -> 0.0625 deg/s per LSB`).
- **Hard Rules (`src/DualSenseHid.cs`)**:
  - **NEVER** hardcode `OutLen == 64` or pass a hardcoded `64` bytes to `WriteFile` — always accept `48..64` bytes for USB and write the exact device-reported `caps.OutputReportByteLength`.
  - **NEVER** filter HID device paths by `"col01"` substring — single-collection Windows drivers, standard DS5, and wireless adapters expose `MI_03` without `col01`. Always match by `VID == 0x054C`, `PID ∈ {0x0CE6, 0x0DF2}`, `UsagePage == 0x0001`, `Usage == 0x0005`, and USB `OutLen ∈ [48, 64]` (keep Bluetooth `OutLen == 78` separately identified).
  - Keep all output report control offsets within `0..47` so both 48-byte DS5 and 64-byte DSE receive every trigger, lightbar, player LED, and speaker command.

## 2. Supported Connection Modes & Adapters (All Mandatory)
- **Direct USB Wired** (standard DualSense & DualSense Edge)
- **Raspberry Pi Pico 2 W Wireless USB Bridge (`DS5Dongle`)**
- **HauteAdapter Wireless USB Bridge (`HauteAdapter`)**
- **Hard Rules (`src/DualSenseHid.cs`, `src/HapticEngine.cs`, `src/DualSenseMic.cs`, `src/DiagnosticsHelper.cs`)**:
  - Keep **dual-handle HID I/O** (`_readHandle` + locked `_writeHandle`, with single-handle fallback and `CancelIoEx` on `Dispose()`) so 50 ms lightbar/trigger writes never stall 600 Hz input reads on USB or wireless bridges.
  - Keep `HapticEngine.IsDualSenseAudioDevice()` as the **single source of truth** for WASAPI Render/Capture/Diagnostics discovery: match by USB hardware instance ID (`VID_054C` + `PID_0CE6`/`PID_0DF2`) first, prefer 4-channel endpoints, and keep fallback name matching for `DualSense`, `Wireless Controller`, `DS5Dongle`, and `HauteAdapter`.
  - Keep `ViGEmPad.AutoSubmitReport = false` with full-state deduplication and single atomic `SubmitReport()` per changed frame.

## 3. Supported Watch Dogs 1 Installations (All Mandatory)
- **Vanilla Watch Dogs 1 (PC v1.06.329) + TroploNexusTools (no Windy City / no `Scripts_Loader`)**
- **Modpacks (Windy City V3 / Living City / `Scripts_Loader`)**
- **Mod-Free Standalone Mode** (no Lua bridge installed)
- **Hard Rules (`autostart.lua`, `src/GameStateBridge.cs`, `src/Program.cs`, `ui/MainWindow.xaml.cs`)**:
  - Always auto-create `<GameDir>\data_win64\logs\` in both plugin installation (`BtnInstallPlugins_Click`) and engine startup (`Program.Main`) because vanilla Watch Dogs 1 does not ship with that folder and Lua `io.open` does not create missing parent directories.
  - In `autostart.lua` and `GameStateBridge.Parse()`, **NEVER** allow `loading=1` to lock haptics/triggers when `monitorReady == false` (`monitor=0`, vanilla without `Scripts_Loader`). Keep full `LoadingScreenMonitor_v2` behavior intact whenever `monitorReady == true` (modpacks).
  - Keep `GyroAimController` optional (off by default), thread-safe (`_sendLock` + deferred `_pendingReset`), and never hijack L2 to RMB/WASD while `inVehicle == true`.

## 4. Driving Trigger Feel (`src/VehicleTriggers.cs`)
- **L2 Brake / Reverse**: No heavy pushback resistance.
- **L2 & R2 Mid-Travel Micro-Vibration**: Use official DualSense Opcode `0x26` (`TriggerEffect.VibrationZones`) with `0` across `0%–50%` (Zones `0..4`), subtle 1–2 level micro-vibration across `50%–90%` (Zones `5..8`) whose frequency increases smoothly with press depth, and `0` / `Off()` at full pull (`90%–100%`, Zone `9`).

## 5. Release & Diagnostics Checklist
- Bump version consistently across `src/Program.cs`, `ui/MainWindow.xaml.cs` (`SuiteVersion` dynamically drives titlebar & footer), `src/DS5WatchDogs.csproj`, `ui/WatchDogs_DS5.csproj`, `build-dist.ps1`, `app/README_ZH.txt`, `app/README_EN.txt`, and `CHANGELOG.md`.
- Preserve automatic timestamped engine/UI logging (`logs\ds5_engine.log`, `logs\ds5_ui.log`), 1-click diagnostic report export, bundled offline ViGEmBus warning/installer, and rate-limit-free OTA hot-swap updates (preserving user `config.ini` and `logs\`).
