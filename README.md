# Watch Dogs 1 × PlayStation 5 DualSense Suite

> **Upgrading to v1.1.3** Close the game, update the hub, then use Setup & About → Install / Update Plugins once. You can create a desktop shortcut on the same page. The dashboard shows the active profile source. Stick prediction is experimental and vanilla gameplay confirmation is pending.

<p align="center">
  <strong>First-Party Grade PS5 DualSense & DualSense Edge Adaptation for Watch Dogs (2014)</strong><br/>
  Adaptive Triggers · True 4ch USB LRA HD Haptics · Exclusive XAudio2 Pad Speaker Phone & Police Radio · Native PS5 Touchpad · Dynamic RGB Lightbar
</p>

<p align="center">
  <a href="README_ZH.md"><strong>简体中文文档</strong></a> ·
  <a href="#quick-start">Quick Start</a> ·
  <a href="#features">Features</a> ·
  <a href="#building-from-source">Build from Source</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>

<p align="center">
  <img src="docs/images/en_01_dash.png" alt="Watch Dogs 1 DualSense Hub Dashboard" width="820"/>
</p>

---

## Highlights

This open-source suite brings modern PlayStation 5 DualSense / DualSense Edge hardware features natively to **Watch Dogs 1 (PC v1.06.329)** — designed for both **Vanilla** and **Windy City V3** modpack, working seamlessly over standard 2-channel Stereo HDMI/TV/speaker audio with zero Windows speaker configuration hacks.

| Subsystem | What It Does |
|---|---|
| **Adaptive Triggers** | **8-tier weapon archetypes** (Light/Heavy Pistol, SMG, Assault Rifle, LMG, Shotgun, Precision Sniper, Heavy Ordnance) with distinct L2 weapon-weight resistance and R2 trigger wall / full-auto mechanical kick. **2-stage GTA6-style vehicle throttle** with shift detents & progressive ABS brake. **0 ms instant trigger release** when opening the Map or Pause menu. |
| **True 4ch HD LRA Haptics** | Drives the DualSense voice-coil actuators directly via 4-channel 48 kHz USB audio (no muddy ERM rumble). Includes a **`<2 ms` native XInput-to-LRA translator** (heavy car crashes, breakable light poles/props, two-stage baton melee punch) plus multi-layered recoil & bolt-reset impulses. |
| **Exclusive Pad Speaker** | Custom XAudio2 ASI hook (`zDS5AudioRouter.asi`) routes incoming **phone callers & police dispatch radio exclusively to the DualSense speaker** (with Utterance Lock + 16s Call Session Memory), while keeping Aiden and street NPCs on your TV/main speakers. Plus synthesized **3-stage ctOS hacking chimes**. |
| **PS5 Native Touchpad & Gyro** | Pure controller input (zero accidental keyboard typing!): **Left-Half Click** = Chicago Map (0 ms trigger release), **Right-Half Click** = Smartphone, plus context-aware **On-Foot & In-Vehicle 4-way swipes**. Optional **Gyro Aiming for Shooting** (Off by default) with factory `0x05` IMU calibration, auto-zero, **Virtual Right Stick (Anti-Deadzone)** and **600 Hz Pure-KBM Native Mouse** dual engines, and live `config.ini` hot-reload. |
| **RGB Lightbar & Extras** | Dynamic ctOS Cyan, Hacking Bright Cyan, Focus Ice White, Combat Amber, Police Red/Blue Flash, and Critical Red + 5 white Player LEDs + synced Mic Mute orange LED & optional stealth blow-to-lure. |
| **Single-Entry Dark Hub** | Clean portable WPF control center (`WatchDogs_DS5.exe`) with system-tray hosting, live hardware preview (triggers, haptics, speaker, lightbar), instant **EN / 中文** switching, and **1-click game plugin install/uninstall**. |

---

## Screenshots

<details>
<summary>View all 5 Control Center panels</summary>

| Triggers & HD Haptics | Speaker & RGB Lightbar |
|---|---|
| ![Triggers](docs/images/en_02_triggers.png) | ![Audio](docs/images/en_03_audio.png) |

| PS5 Split-Click & 4-Way Touchpad | 1-Click Game Plugin Setup |
|---|---|
| ![Touchpad](docs/images/en_04_touchpad.png) | ![Setup](docs/images/en_05_setup.png) |

</details>

---

## Quick Start

### Prerequisites
- Windows 10 / 11 (64-bit)
- PlayStation 5 **DualSense** or **DualSense Edge** connected via **USB cable**, or via a USB wireless bridge adapter in native DualSense mode (**Raspberry Pi Pico 2 W `DS5Dongle`**, **HauteAdapter**, etc. — required for 4-channel LRA HD Haptics and built-in speaker audio)
- [.NET 6.0 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/6.0)
- [ViGEmBus Driver](https://github.com/nefarius/ViGEmBus/releases) (powers the built-in conflict-free Virtual Xbox 360 controller)

### 3-Step Installation
1. **Disable Steam Input** for Watch Dogs (Steam → Right-click *Watch Dogs* → *Properties* → *Controller* → **Disable Steam Input**). Our built-in ViGEm pad takes over cleanly so Steam never overrides your lightbar or adaptive triggers.
2. Download and extract the latest `DS5WatchDogs-vX.Y.Z-win64.zip` from [Releases](../../releases), then launch **`WatchDogs_DS5.exe`**.
   - First time only: open **Setup & About**, verify your *Watch Dogs* root folder, and click **Install / Update Plugins** (deploys `ds5_bridge` and `zDS5AudioRouter.asi`).
3. Return to **Dashboard**, click **Start Engine**, and launch *Watch Dogs 1*!
   - Closing the Hub minimizes it to the system tray while keeping the engine running; right-click the tray icon to exit completely.

---

## Recommended Companion Mods (Not Bundled)

> **Policy Notice**: This release contains **strictly our own original open-source code and binaries**. No third-party mods, game assets, or DLLs are bundled. Please download the optional companion mods below directly from their original authors:

- **PS5 Button Icons**: [DualSense Button Prompts (Nexus Mods #577)](https://www.nexusmods.com/watchdogs/mods/577)
- **Fast Startup Fix (Modern CPUs)**: [systemdetection64 PATCHED (Nexus Mods #393)](https://www.nexusmods.com/watchdogs/mods/393)
- **Windy City V3 Modpack**: Fully compatible. If *Advanced Graphics Options* appears locked in-game, enable `Show Advanced Graphics Options` inside NexusTools GUI.

---

## Project Architecture

```text
watchdogs-dualsense/
├── src/                  # Core background driver (DS5Engine.exe, C# / .NET 6)
│   ├── DualSenseHid.cs       # Low-level USB HID report 0x02 (triggers, RGB, LEDs, speaker)
│   ├── HapticEngine.cs       # 4ch 48kHz WASAPI LRA audio + priority speaker mixer
│   ├── XInputHapticBridge.cs # <2ms ViGEm rumble -> DualSense HD LRA waveform translator
│   ├── WeaponProfiles.cs     # 8-tier adaptive trigger & L2 weapon-weight profiles
│   ├── FireProfiles.cs       # Multi-layer Foster VCA peak-force recoil profiles
│   ├── VehicleTriggers.cs    # 2-stage progressive throttle, gear shift & ABS brake
│   ├── VehicleHaptics.cs     # Continuous engine/road texture & collision synthesis
│   ├── SpeakerSynthesizer.cs # 3-stage ctOS hacking chimes & tactical SFX synthesis
│   ├── AudioRouterClient.cs  # Shared-memory IPC receiver for zDS5AudioRouter.asi
│   └── ...
├── ui/                   # Modern WPF Control Center (WatchDogs_DS5.exe, C# / .NET 6)
├── asi/                  # zDS5AudioRouter.c (C / MSVC x64 XAudio2 voice-routing ASI)
├── game/mod/             # ds5_bridge (Watch Dogs Domino Lua telemetry bridge)
└── build-dist.ps1        # Reproducible release packager
```

---

## Building from Source

### 1. Build `zDS5AudioRouter.asi` (MSVC x64)
Open **x64 Native Tools Command Prompt for VS 2022** inside `asi/` and run:
```bat
build-asi.bat
```

### 2. Build & Package the Portable Release (`WatchDogs_DS5.exe` + `core\DS5Engine.exe`)
With **.NET 6 SDK (x64)** installed, run from the repository root:
```powershell
powershell -ExecutionPolicy Bypass -File build-dist.ps1
```
Output is staged cleanly to `dist\WatchDogs_DS5\` and zipped as `DS5WatchDogs-v<Version>-win64.zip`.

---

## License

Released under the [MIT License](LICENSE).
