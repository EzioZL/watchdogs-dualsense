================================================================
  Watch Dogs 1 × PlayStation 5 DualSense / DualSense Edge Suite
  Full First-Party Grade Adaptation · v1.1.3

Upgrading to v1.1.3 Close the game, update the hub, then use Setup & About → Install / Update Plugins once. You can create a desktop shortcut on the same page. The dashboard shows the active profile source. Stick prediction is experimental and vanilla gameplay confirmation is pending.
================================================================

[Clean Single-Entry Layout]
  WatchDogs_DS5.exe   <- Single entry point (Modern dark WPF Hub + Tray host + 1-click installer)
  config.ini          <- Settings file (managed automatically by the Hub, also editable manually)
  README_EN.txt       <- This guide
  README_ZH.txt       <- 简体中文说明
  core\               <- Background core engine (DS5Engine.exe, hosted silently by the Hub)
  game_files\         <- Game-side plugin sources (ds5_bridge + zDS5AudioRouter.asi)

----------------------------------------------------------------
[Quick Start — 3 Simple Steps]
  1. Connect your DualSense or DualSense Edge controller via USB cable.
     * IMPORTANT: In Steam, right-click Watch Dogs -> Properties -> Controller ->
       "Disable Steam Input". Our built-in ViGEm virtual Xbox pad handles XInput cleanly
       with zero lightbar or trigger conflicts.

  2. Double-click WatchDogs_DS5.exe:
     - First time only: open "Setup & About", confirm your Watch Dogs 1 folder, and click
       "Install / Update Plugins".
     - Return to "Dashboard" and click "Start Engine" (optional: enable Auto-Start on launch).

  3. Launch Watch Dogs 1 and play!
     (Closing the Hub minimizes it to the system tray while keeping the engine alive;
      right-click the tray icon to exit completely.)

----------------------------------------------------------------
[Key Features]
  • Adaptive Triggers (8 Weapon Archetypes + 2-Stage GTA6-Style Gas & ABS Brake)
    - Distinct L2 weapon-weight resistance and R2 crisp break-wall / full-auto mechanical kick
      across 8 classes (Light/Heavy Pistol, SMG, Assault Rifle, LMG, Shotgun, Sniper, Ordnance).
    - Progressive vehicle throttle with shift detent & ABS braking; instant 0ms trigger release
      on Map/Pause menu with zero motor chatter.

  • True 4-Channel USB LRA HD Haptics + <2ms Native XInput Rumble Translator
    - Drives the DualSense voice-coil actuators directly over 4ch 48kHz USB audio (no muddy ERM rumble).
    - Translates native game XInput rumble in <2ms into crisp HD waveforms: heavy car crashes,
      breakable poles/props, two-stage baton melee strikes, multi-layer gunfire recoil & bolt reset.

  • Exclusive Zero-Echo Phone Calls & Police Radio on Controller Speaker + ctOS Hack SFX
    - zDS5AudioRouter.asi extracts incoming callers & police radio directly from XAudio2 to the
      DualSense speaker (with Utterance Lock + 16s Active Call Session Memory), keeping Aiden
      and street NPCs on your main speakers/TV.
    - 3-stage synthesized ctOS hacking chimes (Fiber Inject -> Handshake Ticks -> Unlock Arpeggio).

  • PS5 Native Split-Click & 4-Way Touchpad (Pure Controller Input — Zero Keyboard Typing)
    - Left-Half Click: Chicago Map (0ms trigger release) | Right-Half Click: Aiden's Smartphone
    - On-Foot 4-Way Swipes: Up=Draw/Holster (Triangle), Down=Focus (R3), Left=Cover (Circle), Right=Hack (Square)
    - In-Vehicle 4-Way Swipes: Up=Camera View, Down=Horn (L3), Right=Next Track, Left=Toggle Radio

  • Dynamic RGB Lightbar, 5 White Player LEDs & Mic Mute Sync
    - Live states: ctOS Cyan, Hacking Bright Cyan, Focus Ice White, Combat Amber, Police Red/Blue Flash, Critical Red.
    - Bottom Mute button orange LED stays synced; optional L2 Gyro fine-tuning & stealth blow-to-lure.

----------------------------------------------------------------
[Prerequisites & Recommended Companion Mods (Not Bundled — Download Separately)]
  • Requirements: Windows 10/11 (64-bit), .NET 6 Desktop Runtime (x64), ViGEmBus driver.
  • Recommended #1 (PS5 Button Icons): Nexus Mods #577 — DualSense Button Prompts
  • Recommended #2 (Fast Startup on Modern CPUs): Nexus Mods #393 — systemdetection64 PATCHED
  • Compatibility: Fully verified on both Vanilla Watch Dogs 1 (v1.06.329) and Windy City V3 modpack,
    running cleanly on standard 2-channel Stereo HDMI/TV/speaker output without changing Windows audio format.
