using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using DS5WD;
using Forms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.SolidColorBrush;

namespace WatchDogsDS5
{
    public partial class MainWindow : Window
    {
        readonly string _appDir;
        readonly string _configPath;
        readonly string _engineExePath;
        readonly string _gameFilesDir;

        Config _cfg;
        bool _suppressEvents = true;
        bool _isExiting;
        bool _hardwareBusy;
        string _idleLightMode = "breath";
        string _gyroOutMode = "stick";
        string _gyroActMode = "l2";
        string _gyroSpaceMode = "hybrid";
        const string SuiteVersion = "1.1.4";
        const string ViGEmBusDownloadUrl = "https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe";
        bool _vigemInstalling;
        int _vigemCheckTicks;
        bool _otaBusy;
        OtaUpdateInfo _latestOtaInfo;
        string _lastDetectedPadName = "";
        string _lastPadError = "";
        bool _lastPadConnected;
        bool _padProbeLoggedOnce;
        int _hidProbeTicks;
        double _breathPhase;

        Process _engineProc;
        readonly DispatcherTimer _pollTimer;
        readonly DispatcherTimer _animTimer;
        readonly DispatcherTimer _saveDebounceTimer;
        readonly DispatcherTimer _toastTimer;

        Forms.NotifyIcon _trayIcon;
        System.Drawing.Icon _trayImage;
        Forms.ToolStripMenuItem _trayToggleItem;
        Forms.ToolStripMenuItem _trayOpenItem;
        Forms.ToolStripMenuItem _trayDiagItem;
        Forms.ToolStripMenuItem _trayExitItem;

        static readonly WeaponArchetype[] AllArchetypes = new[]
        {
            WeaponArchetype.LightPistol,
            WeaponArchetype.HeavyPistol,
            WeaponArchetype.Smg,
            WeaponArchetype.AssaultRifle,
            WeaponArchetype.Lmg,
            WeaponArchetype.Shotgun,
            WeaponArchetype.PrecisionSniper,
            WeaponArchetype.HeavyOrdnance
        };

        readonly bool _snapshot = Array.IndexOf(Environment.GetCommandLineArgs(), "--snap") >= 0;

        public MainWindow()
        {
            InitializeComponent();

            _appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
            _configPath = Path.Combine(_appDir, "config.ini");
            _engineExePath = Path.Combine(_appDir, "core", "DS5Engine.exe");
            _gameFilesDir = Path.Combine(_appDir, "game_files");

            UiLogger.Init(_appDir);
            AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
                UiLogger.Log("FATAL", $"AppDomain UnhandledException: {ev.ExceptionObject}");
            Dispatcher.UnhandledException += (_, ev) =>
                UiLogger.Log("ERROR", $"Dispatcher UnhandledException: {ev.Exception}");

            _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            _saveDebounceTimer.Tick += (_, __) => { _saveDebounceTimer.Stop(); SaveConfig(showToast: true); };

            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
            _toastTimer.Tick += (_, __) => { _toastTimer.Stop(); ToastBorder.Visibility = Visibility.Collapsed; };

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
            _pollTimer.Tick += PollTimer_Tick;

            _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
            _animTimer.Tick += AnimTimer_Tick;

            if (!_snapshot) InitTrayIcon();
            LoadConfigAndPopulateUi();
            ApplyLanguage();
            RefreshPluginStatus();
            AttachExistingEngineIfAny();

            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
        }

        // ══════════════════ LIFECYCLE & TRAY ══════════════════

        async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _pollTimer.Start();
            _animTimer.Start();
            PollTimer_Tick(null, EventArgs.Empty);

            var cmdArgs = Environment.GetCommandLineArgs();
            int langIdx = Array.IndexOf(cmdArgs, "--lang");
            if (langIdx >= 0 && langIdx + 1 < cmdArgs.Length)
            {
                Strings.Lang = cmdArgs[langIdx + 1].Equals("en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
                ApplyLanguage();
            }
            int snapIdx = Array.IndexOf(cmdArgs, "--snap");
            if (snapIdx >= 0 && snapIdx + 1 < cmdArgs.Length)
            {
                await RenderAllPagesToAsync(cmdArgs[snapIdx + 1]);
                _isExiting = true;
                Close();
                return;
            }

            if (ChkAutoStart.IsChecked == true && !IsEngineRunning())
            {
                await ProbeControllerOnceAsync();
                StartEngine(silentToast: false);
            }

            // Background silent OTA update check (non-blocking)
            _ = CheckForUpdatesAsync(silent: true);
        }

        async Task RenderAllPagesToAsync(string outDir)
        {
            Directory.CreateDirectory(outDir);
            await Task.Delay(500); // allow async HID probe & layout settle
            RadioButton[] navs = { NavDash, NavTriggers, NavAudio, NavTouchpad, NavSetup };
            string[] names = { "01_dash.png", "02_triggers.png", "03_audio.png", "04_touchpad.png", "05_setup.png" };
            for (int i = 0; i < navs.Length; i++)
            {
                navs[i].IsChecked = true;
                UpdateLayout();
                await Task.Delay(120);
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(this);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var fs = File.Create(Path.Combine(outDir, names[i]));
                enc.Save(fs);

                // 触摸板页顺带滚到底部并预览开启态的体感射击卡片（不落盘 config.ini）
                if (i == 3)
                {
                    bool prevGyro = ChkGyro.IsChecked == true;
                    _suppressEvents = true;
                    ChkGyro.IsChecked = true;
                    UpdateGyroModeButtons();
                    MainScroll?.ScrollToBottom();
                    UpdateLayout();
                    await Task.Delay(120);
                    var rtb2 = new System.Windows.Media.Imaging.RenderTargetBitmap(
                        (int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    rtb2.Render(this);
                    var enc2 = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc2.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb2));
                    using (var fs2 = File.Create(Path.Combine(outDir, "04b_gyro.png")))
                        enc2.Save(fs2);
                    ChkGyro.IsChecked = prevGyro;
                    UpdateGyroModeButtons();
                    _suppressEvents = false;
                }
            }
        }

        void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_isExiting && ChkMinTray.IsChecked == true)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            _pollTimer.Stop();
            _animTimer.Stop();
            if (!_snapshot) StopEngine(showToast: false);
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayImage?.Dispose();
                }
            }
            catch { }
        }

        void InitTrayIcon()
        {
            try
            {
                using var stream = System.Windows.Application.GetResourceStream(new Uri("Signal.ico", UriKind.Relative)).Stream;
                _trayImage = new System.Drawing.Icon(stream, 32, 32);
                _trayIcon = new Forms.NotifyIcon
                {
                    Icon = _trayImage,
                    Text = "Watch Dogs 1 · DualSense Hub",
                    Visible = true
                };

                var menu = new Forms.ContextMenuStrip();
                _trayOpenItem = new Forms.ToolStripMenuItem("打开控制中心", null, (_, __) => RestoreFromTray());
                _trayToggleItem = new Forms.ToolStripMenuItem("启动驱动", null, (_, __) => Dispatcher.Invoke(() => ToggleEngine()));
                _trayDiagItem = new Forms.ToolStripMenuItem("导出诊断日志（反馈问题）", null, (_, __) => Dispatcher.Invoke(() => ExportDiagnosticLog()));
                _trayExitItem = new Forms.ToolStripMenuItem("彻底退出", null, (_, __) => Dispatcher.Invoke(ForceExit));
                menu.Items.Add(_trayOpenItem);
                menu.Items.Add(_trayToggleItem);
                menu.Items.Add(_trayDiagItem);
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add(_trayExitItem);

                _trayIcon.ContextMenuStrip = menu;
                _trayIcon.DoubleClick += (_, __) => Dispatcher.Invoke(RestoreFromTray);
            }
            catch { }
        }

        void RestoreFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        void ForceExit()
        {
            _isExiting = true;
            Close();
        }

        // ══════════════════ TITLEBAR & NAVIGATION ══════════════════

        void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
                DragMove();
        }

        void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        void BtnLang_Click(object sender, RoutedEventArgs e)
        {
            Strings.Lang = Strings.IsEn ? "zh" : "en";
            ApplyLanguage();
            SaveConfig(showToast: false);
        }

        void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (PageDash == null) return;
            if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int idx))
            {
                PageDash.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
                PageTriggers.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
                PageAudio.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
                PageTouchpad.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
                PageSetup.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
                MainScroll?.ScrollToTop();
                if (idx == 4) RefreshPluginStatus();
            }
        }

        void BtnQuickInstallNav_Click(object sender, RoutedEventArgs e)
        {
            NavSetup.IsChecked = true;
        }

        // ══════════════════ CONFIG LOAD / SAVE ══════════════════

        void LoadConfigAndPopulateUi()
        {
            _suppressEvents = true;
            _cfg = Config.Load(_configPath);

            string lang = _cfg.GetString("UI", "Lang", "zh");
            Strings.Lang = lang.Equals("en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";

            // Quick switches
            ChkVirtualPad.IsChecked = _cfg.GetBool("General", "VirtualPad", true);
            ChkVoiceRouter.IsChecked = _cfg.GetBool("Speaker", "VoiceRadioFilter", true);
            ChkAutoStart.IsChecked = _cfg.GetBool("UI", "AutoStartEngine", false);
            ChkMinTray.IsChecked = _cfg.GetBool("UI", "MinimizeToTray", true);

            // Triggers & Haptics
            SldTrStr.Value = Clamp(_cfg.GetFloat("Triggers", "Strength", 1.0f), 0.5, 1.5);
            SldTrAim.Value = Clamp(_cfg.GetInt("Triggers", "AimForce", 85), 30, 180);
            SldHaInt.Value = Clamp(_cfg.GetFloat("Haptics", "Intensity", 1.0f), 0.3, 2.0);
            SldHaNoise.Value = Clamp(_cfg.GetFloat("Haptics", "NoiseFloor", 0.06f), 0.01, 0.25);

            // Gyro Aiming (optional, default off)
            ChkGyro.IsChecked = _cfg.GetBool("Gyro", "AimEnabled", false);
            _gyroOutMode = _cfg.GetString("Gyro", "OutputMode", "stick").ToLowerInvariant();
            if (_gyroOutMode != "stick" && _gyroOutMode != "mouse") _gyroOutMode = "stick";
            _gyroActMode = _cfg.GetString("Gyro", "Activation", "l2").ToLowerInvariant();
            if (_gyroActMode != "l2" && _gyroActMode != "always") _gyroActMode = "l2";
            _gyroSpaceMode = _cfg.GetString("Gyro", "Space", "hybrid").ToLowerInvariant();
            if (_gyroSpaceMode != "hybrid" && _gyroSpaceMode != "yaw" && _gyroSpaceMode != "roll") _gyroSpaceMode = "hybrid";
            float legacyGyroSens = _cfg.GetFloat("Gyro", "Sensitivity", 1.0f);
            SldGyroSensX.Value = Clamp(_cfg.GetFloat("Gyro", "SensitivityX", legacyGyroSens), 0.2, 3.0);
            SldGyroSensY.Value = Clamp(_cfg.GetFloat("Gyro", "SensitivityY", legacyGyroSens * 0.85f), 0.2, 3.0);
            SldGyroAdz.Value = Clamp(_cfg.GetFloat("Gyro", "AntiDeadzone", 0.18f) * 100.0, 0, 35);
            SldGyroSmooth.Value = Clamp(_cfg.GetFloat("Gyro", "Smoothing", 0.35f) * 100.0, 0, 90);
            ChkGyroInvX.IsChecked = _cfg.GetBool("Gyro", "InvertX", false);
            ChkGyroInvY.IsChecked = _cfg.GetBool("Gyro", "InvertY", false);
            ChkGyroVeh.IsChecked = _cfg.GetBool("Gyro", "EnableInVehicle", false);

            // Speaker & Lightbar
            ChkSpEn.IsChecked = _cfg.GetBool("Speaker", "Enabled", true);
            SldSpVol.Value = Clamp(_cfg.GetInt("Speaker", "Volume", 100), 0, 255);
            SldSpGain.Value = Clamp(_cfg.GetFloat("Speaker", "Gain", 1.0f), 0.2, 1.5);
            ChkMicLure.IsChecked = _cfg.GetBool("Microphone", "VoiceLure", true);
            _idleLightMode = _cfg.GetString("Lightbar", "IdleEffect", "breath").ToLowerInvariant();
            if (_idleLightMode != "breath" && _idleLightMode != "static" && _idleLightMode != "off")
                _idleLightMode = "breath";
            SldLbDepth.Value = Clamp(_cfg.GetFloat("Lightbar", "BreathDepth", 0.45f), 0.05, 0.50);

            // Touchpad
            ChkTpEn.IsChecked = _cfg.GetBool("Touchpad", "Enabled", true);
            SldTpDead.Value = Clamp(_cfg.GetInt("Touchpad", "DeadZone", 140), 60, 300);

            // Game Dir (auto-detect if missing or invalid)
            string savedDir = _cfg.GetString("UI", "GameDir", "");
            if (!IsValidGameDir(savedDir))
                savedDir = AutoDetectWatchDogsDir() ?? savedDir;
            TxtGamePath.Text = savedDir;

            UpdateSliderReadouts();
            UpdateLbModeButtons();
            UpdateGyroModeButtons();
            _suppressEvents = false;
        }

        void SaveConfig(bool showToast)
        {
            try
            {
                var ic = CultureInfo.InvariantCulture;
                var prev = Config.Load(_configPath);

                int verbose = prev.GetInt("General", "Verbose", 1);
                int forceStandalone = prev.GetInt("General", "ForceStandalone", 0);
                int minPulseGap = prev.GetInt("Haptics", "MinPulseGapMs", 40);
                int writeInterval = prev.GetInt("Lightbar", "WriteIntervalMs", 50);
                int aimTakeUp = prev.GetInt("Triggers", "AimTakeUp", 40);
                int aimBreak = prev.GetInt("Triggers", "AimBreak", 100);
                float micThresh = prev.GetFloat("Microphone", "Threshold", 0.24f);

                string kProf = prev.GetString("Touchpad", "KeyProfiler", "Tab");
                string kCrouch = prev.GetString("Touchpad", "KeyCrouch", "C");
                string kInter = prev.GetString("Touchpad", "KeyInteract", "E");
                string kMap = prev.GetString("Touchpad", "KeyMap", "M");
                string kWp = prev.GetString("Touchpad", "KeyWeaponPrev", "1");
                string kWn = prev.GetString("Touchpad", "KeyWeaponNext", "2");
                string kCam = prev.GetString("Touchpad", "KeyCamera", "C");
                string kHorn = prev.GetString("Touchpad", "KeyHorn", "F");
                string kRp = prev.GetString("Touchpad", "KeyRadioPrev", "1");
                string kRn = prev.GetString("Touchpad", "KeyRadioNext", "2");

                var sb = new StringBuilder();
                sb.AppendLine("; 看门狗 1 × DualSense (PS5) 适配配置文件 / Watch Dogs 1 x DualSense Config");
                sb.AppendLine("; 由 WatchDogs_DS5 控制中心自动维护，可手动微调 / Managed by WatchDogs_DS5 Hub");
                sb.AppendLine();
                sb.AppendLine("[General]");
                sb.AppendLine($"Verbose={verbose}");
                sb.AppendLine($"ForceStandalone={forceStandalone}");
                sb.AppendLine($"VirtualPad={(ChkVirtualPad.IsChecked == true ? 1 : 0)}");
                sb.AppendLine();
                sb.AppendLine("[Haptics]");
                sb.AppendLine($"Intensity={SldHaInt.Value.ToString("0.00", ic)}");
                sb.AppendLine($"NoiseFloor={SldHaNoise.Value.ToString("0.00", ic)}");
                sb.AppendLine($"MinPulseGapMs={minPulseGap}");
                sb.AppendLine();
                sb.AppendLine("[Speaker]");
                sb.AppendLine($"Enabled={(ChkSpEn.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"Volume={(int)Math.Round(SldSpVol.Value)}");
                sb.AppendLine($"Gain={SldSpGain.Value.ToString("0.00", ic)}");
                sb.AppendLine($"VoiceRadioFilter={(ChkVoiceRouter.IsChecked == true ? 1 : 0)}");
                sb.AppendLine();
                sb.AppendLine("[Lightbar]");
                sb.AppendLine($"IdleEffect={_idleLightMode}");
                sb.AppendLine($"BreathDepth={SldLbDepth.Value.ToString("0.00", ic)}");
                sb.AppendLine($"WriteIntervalMs={writeInterval}");
                sb.AppendLine();
                sb.AppendLine("[Triggers]");
                sb.AppendLine($"Strength={SldTrStr.Value.ToString("0.00", ic)}");
                sb.AppendLine($"AimTakeUp={aimTakeUp}");
                sb.AppendLine($"AimBreak={aimBreak}");
                sb.AppendLine($"AimForce={(int)Math.Round(SldTrAim.Value)}");
                sb.AppendLine();
                sb.AppendLine("[Microphone]");
                sb.AppendLine($"VoiceLure={(ChkMicLure.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"Threshold={micThresh.ToString("0.00", ic)}");
                sb.AppendLine();
                int gyroL2Thr = prev.GetInt("Gyro", "L2Threshold", 55);
                sb.AppendLine("[Gyro]");
                sb.AppendLine($"AimEnabled={(ChkGyro.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"OutputMode={_gyroOutMode}");
                sb.AppendLine($"Activation={_gyroActMode}");
                sb.AppendLine($"Space={_gyroSpaceMode}");
                sb.AppendLine($"Sensitivity={SldGyroSensX.Value.ToString("0.00", ic)}");
                sb.AppendLine($"SensitivityX={SldGyroSensX.Value.ToString("0.00", ic)}");
                sb.AppendLine($"SensitivityY={SldGyroSensY.Value.ToString("0.00", ic)}");
                sb.AppendLine($"AntiDeadzone={(SldGyroAdz.Value / 100.0).ToString("0.00", ic)}");
                sb.AppendLine($"Smoothing={(SldGyroSmooth.Value / 100.0).ToString("0.00", ic)}");
                sb.AppendLine($"InvertX={(ChkGyroInvX.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"InvertY={(ChkGyroInvY.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"EnableInVehicle={(ChkGyroVeh.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"L2Threshold={gyroL2Thr}");
                sb.AppendLine();
                sb.AppendLine("[Touchpad]");
                sb.AppendLine($"Enabled={(ChkTpEn.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"DeadZone={(int)Math.Round(SldTpDead.Value)}");
                sb.AppendLine($"KeyProfiler={kProf}");
                sb.AppendLine($"KeyCrouch={kCrouch}");
                sb.AppendLine($"KeyInteract={kInter}");
                sb.AppendLine($"KeyMap={kMap}");
                sb.AppendLine($"KeyWeaponPrev={kWp}");
                sb.AppendLine($"KeyWeaponNext={kWn}");
                sb.AppendLine($"KeyCamera={kCam}");
                sb.AppendLine($"KeyHorn={kHorn}");
                sb.AppendLine($"KeyRadioPrev={kRp}");
                sb.AppendLine($"KeyRadioNext={kRn}");
                sb.AppendLine();
                sb.AppendLine("[UI]");
                sb.AppendLine($"Lang={Strings.Lang}");
                sb.AppendLine($"AutoStartEngine={(ChkAutoStart.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"MinimizeToTray={(ChkMinTray.IsChecked == true ? 1 : 0)}");
                sb.AppendLine($"GameDir={TxtGamePath.Text.Trim()}");

                File.WriteAllText(_configPath, sb.ToString(), new UTF8Encoding(false));
                if (showToast) ShowToast(Strings.T("msg.saved"));
            }
            catch (Exception ex)
            {
                ShowToast("Save Error: " + ex.Message, isError: true);
            }
        }

        void SettingChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressEvents) return;
            RefreshViGEmStatus();
            SaveConfig(showToast: true);
        }

        void SliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsInitialized || _suppressEvents) return;
            UpdateSliderReadouts();
            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Start();
        }

        void UpdateSliderReadouts()
        {
            if (!IsInitialized || ValTpDead == null) return;
            var ic = CultureInfo.InvariantCulture;
            ValTrStr.Text = SldTrStr.Value.ToString("0.00", ic) + "x";
            ValTrAim.Text = ((int)Math.Round(SldTrAim.Value)).ToString(ic);
            ValHaInt.Text = SldHaInt.Value.ToString("0.00", ic) + "x";
            ValHaNoise.Text = SldHaNoise.Value.ToString("0.00", ic);
            ValGyroSensX.Text = SldGyroSensX.Value.ToString("0.00", ic) + "x";
            ValGyroSensY.Text = SldGyroSensY.Value.ToString("0.00", ic) + "x";
            ValGyroAdz.Text = ((int)Math.Round(SldGyroAdz.Value)).ToString(ic) + "%";
            ValGyroSmooth.Text = ((int)Math.Round(SldGyroSmooth.Value)).ToString(ic) + "%";
            ValSpVol.Text = ((int)Math.Round(SldSpVol.Value)).ToString(ic);
            ValSpGain.Text = SldSpGain.Value.ToString("0.00", ic) + "x";
            ValLbDepth.Text = SldLbDepth.Value.ToString("0.00", ic);
            ValTpDead.Text = ((int)Math.Round(SldTpDead.Value)).ToString(ic) + " px";
        }

        void BtnLbMode_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string mode)
            {
                _idleLightMode = mode;
                UpdateLbModeButtons();
                if (!_suppressEvents) SaveConfig(showToast: true);
            }
        }

        void ChkGyro_Click(object sender, RoutedEventArgs e)
        {
            UpdateGyroModeButtons();
            if (!_suppressEvents) SaveConfig(showToast: true);
        }

        void BtnGyroOut_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string mode)
            {
                _gyroOutMode = mode;
                UpdateGyroModeButtons();
                if (!_suppressEvents) SaveConfig(showToast: true);
            }
        }

        void BtnGyroAct_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string mode)
            {
                _gyroActMode = mode;
                UpdateGyroModeButtons();
                if (!_suppressEvents) SaveConfig(showToast: true);
            }
        }

        void BtnGyroSpace_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string mode)
            {
                _gyroSpaceMode = mode;
                UpdateGyroModeButtons();
                if (!_suppressEvents) SaveConfig(showToast: true);
            }
        }

        void UpdateGyroModeButtons()
        {
            if (!IsInitialized || PanelGyroOptions == null) return;
            var activeBg = new MediaBrush(MediaColor.FromRgb(0x1D, 0x35, 0x57));
            var activeBd = (MediaBrush)FindResource("CyanBrush");
            var idleBg = new MediaBrush(MediaColor.FromRgb(0x18, 0x22, 0x34));
            var idleBd = new MediaBrush(MediaColor.FromRgb(0x28, 0x38, 0x54));

            void StyleBtn(Button b, bool active)
            {
                b.Background = active ? activeBg : idleBg;
                b.BorderBrush = active ? activeBd : idleBd;
            }

            StyleBtn(BtnGyroOutStick, _gyroOutMode == "stick");
            StyleBtn(BtnGyroOutMouse, _gyroOutMode == "mouse");
            StyleBtn(BtnGyroActL2, _gyroActMode == "l2");
            StyleBtn(BtnGyroActAlways, _gyroActMode == "always");
            StyleBtn(BtnGyroSpHybrid, _gyroSpaceMode == "hybrid");
            StyleBtn(BtnGyroSpYaw, _gyroSpaceMode == "yaw");
            StyleBtn(BtnGyroSpRoll, _gyroSpaceMode == "roll");

            bool en = ChkGyro.IsChecked == true;
            PanelGyroOptions.IsEnabled = en;
            PanelGyroOptions.Opacity = en ? 1.0 : 0.45;

            bool stickMode = _gyroOutMode == "stick";
            PanelGyroAdz.IsEnabled = en && stickMode;
            PanelGyroAdz.Opacity = stickMode ? 1.0 : 0.40;
            TxtGyroOutHint.Text = Strings.T(stickMode ? "gy.hint.stick" : "gy.hint.mouse");
        }

        void UpdateLbModeButtons()
        {
            var activeBg = new MediaBrush(MediaColor.FromRgb(0x1D, 0x35, 0x57));
            var activeBd = (MediaBrush)FindResource("CyanBrush");
            var idleBg = new MediaBrush(MediaColor.FromRgb(0x1B, 0x26, 0x3B));
            var idleBd = new MediaBrush(MediaColor.FromRgb(0x2A, 0x3B, 0x59));

            void StyleBtn(Button b, bool on)
            {
                b.Background = on ? activeBg : idleBg;
                b.BorderBrush = on ? activeBd : idleBd;
            }
            StyleBtn(BtnLbBreath, _idleLightMode == "breath");
            StyleBtn(BtnLbStatic, _idleLightMode == "static");
            StyleBtn(BtnLbOff, _idleLightMode == "off");
        }

        // ══════════════════ ENGINE PROCESS HOST ══════════════════

        bool IsEngineRunning()
        {
            try
            {
                if (_engineProc != null && !_engineProc.HasExited) return true;
                return Process.GetProcessesByName("DS5Engine").Length > 0;
            }
            catch { return false; }
        }

        void AttachExistingEngineIfAny()
        {
            try
            {
                var procs = Process.GetProcessesByName("DS5Engine");
                if (procs.Length > 0) _engineProc = procs[0];
            }
            catch { }
            UpdateEngineStatusUi();
        }

        void BtnStartStop_Click(object sender, RoutedEventArgs e) => ToggleEngine();

        void ToggleEngine()
        {
            if (IsEngineRunning()) StopEngine(showToast: true);
            else StartEngine(silentToast: false);
        }

        void StartEngine(bool silentToast)
        {
            if (IsEngineRunning()) { UpdateEngineStatusUi(); return; }

            if (!File.Exists(_engineExePath))
            {
                ShowToast(Strings.T("msg.noengine"), isError: true);
                return;
            }

            SaveConfig(showToast: false);

            var args = new StringBuilder();
            args.Append($"--config \"{_configPath}\"");
            string gameDir = TxtGamePath.Text.Trim();
            if (IsValidGameDir(gameDir))
            {
                string stateFile = Path.Combine(gameDir, "data_win64", "logs", "ds5_state.txt");
                args.Append($" --state \"{stateFile}\"");
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = _engineExePath,
                    Arguments = args.ToString(),
                    WorkingDirectory = Path.GetDirectoryName(_engineExePath) ?? _appDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                _engineProc = Process.Start(psi);
                UiLogger.Log("INFO", $"Started DS5Engine (PID={_engineProc?.Id}) args={args}");
                UpdateEngineStatusUi();
                if (!silentToast)
                {
                    if (ChkVirtualPad.IsChecked == true && !IsViGEmBusInstalled())
                        ShowToast(Strings.T("msg.vigem.startwarn"), isError: true);
                    else
                        ShowToast(Strings.T("msg.started"));
                }
            }
            catch (Exception ex)
            {
                UiLogger.Log("ERROR", $"StartEngine failed: {ex}");
                ShowToast("Start Error: " + ex.Message, isError: true);
            }
        }

        void StopEngine(bool showToast)
        {
            try
            {
                if (_engineProc != null && !_engineProc.HasExited)
                {
                    _engineProc.Kill(entireProcessTree: true);
                    _engineProc.WaitForExit(1500);
                }
            }
            catch { }
            _engineProc = null;

            try
            {
                foreach (var p in Process.GetProcessesByName("DS5Engine"))
                {
                    try { p.Kill(); } catch { }
                }
            }
            catch { }

            // Cleanly release DualSense triggers on engine stop
            try
            {
                using var hid = new DualSenseHid();
                if (hid.Open())
                {
                    hid.ResetEffects();
                    hid.SetLightbarAndPlayerLeds(0, 120, 210, 0, 0x04);
                }
            }
            catch { }

            UpdateEngineStatusUi();
            if (showToast) ShowToast(Strings.T("msg.stopped"));
        }

        void UpdateEngineStatusUi()
        {
            bool running = IsEngineRunning();

            if (running)
            {
                EnginePillDot.Fill = (MediaBrush)FindResource("GreenBrush");
                EnginePillBorder.BorderBrush = new MediaBrush(MediaColor.FromRgb(0x10, 0xB9, 0x81));
                TxtEnginePill.Text = Strings.T("pill.running");
                TxtEnginePill.Foreground = (MediaBrush)FindResource("TextMain");

                BtnStartStop.Content = Strings.T("btn.stop");
                BtnStartStop.Foreground = System.Windows.Media.Brushes.White;
                BtnStartStop.Background = (System.Windows.Media.Brush)FindResource("StopBtnGrad");
            }
            else
            {
                EnginePillDot.Fill = (MediaBrush)FindResource("TextMuted");
                EnginePillBorder.BorderBrush = new MediaBrush(MediaColor.FromRgb(0x25, 0x35, 0x4E));
                TxtEnginePill.Text = Strings.T("pill.stopped");
                TxtEnginePill.Foreground = (MediaBrush)FindResource("TextSub");

                BtnStartStop.Content = Strings.T("btn.start");
                BtnStartStop.ClearValue(Control.ForegroundProperty);
                BtnStartStop.Background = (System.Windows.Media.Brush)FindResource("PrimaryBtnGrad");
            }

            if (_trayToggleItem != null)
                _trayToggleItem.Text = running ? Strings.T("btn.stop") : Strings.T("btn.start");
        }

        // ══════════════════ LIVE POLLING & HERO ANIMATION ══════════════════

        void PollTimer_Tick(object sender, EventArgs e)
        {
            bool running = IsEngineRunning();
            UpdateEngineStatusUi();

            // 1. Controller detection (NEVER open HID while DS5Engine is running!)
            if (running)
            {
                HeroDevDot.Fill = (MediaBrush)FindResource("GreenBrush");
                TxtDevBadge.Text = string.IsNullOrEmpty(_lastDetectedPadName)
                    ? (Strings.IsEn ? "DualSense Active (USB)" : "DualSense 已接管运行中")
                    : $"{_lastDetectedPadName} · USB";
                TxtHeroTitle.Text = string.IsNullOrEmpty(_lastDetectedPadName)
                    ? "DualSense Wireless Controller"
                    : _lastDetectedPadName;
            }
            else if (!_snapshot && !_hardwareBusy)
            {
                _hidProbeTicks++;
                if (_hidProbeTicks == 1 || _hidProbeTicks % 2 == 0)
                {
                    ProbeControllerNonBlocking();
                }
            }

            // 2. Live Watch Dogs 1 process & Lua ds5_state.txt status
            UpdateGameTelemetryUi();

            // 3. Periodic ViGEmBus driver status check (every 5s)
            _vigemCheckTicks++;
            if (_vigemCheckTicks == 1 || _vigemCheckTicks % 5 == 0)
                RefreshViGEmStatus();
        }

        void ProbeControllerNonBlocking() => _ = ProbeControllerOnceAsync();

        async Task ProbeControllerOnceAsync()
        {
            var (ok, name, err) = await Task.Run(() =>
            {
                try
                {
                    using var hid = new DualSenseHid();
                    if (hid.Open())
                        return (true, string.IsNullOrWhiteSpace(hid.ProductName) ? "DualSense Controller" : hid.ProductName, "");
                    return (false, "", hid.LastError ?? "");
                }
                catch (Exception ex)
                {
                    return (false, "", ex.Message);
                }
            });

            if (IsEngineRunning()) return;
            bool stateChanged = !_padProbeLoggedOnce || ok != _lastPadConnected || (!ok && err != _lastPadError);
            _padProbeLoggedOnce = true;
            _lastPadConnected = ok;
            _lastPadError = err;
            if (stateChanged)
            {
                UiLogger.Log(ok ? "INFO" : "WARN", ok
                    ? $"Controller detected: {name}"
                    : $"Controller not detected: {err}");
            }
            if (ok)
            {
                _lastDetectedPadName = name;
                HeroDevDot.Fill = (MediaBrush)FindResource("CyanBrush");
                TxtDevBadge.Text = Strings.IsEn ? "USB Connected · Ready" : "USB 直连就绪";
                TxtHeroTitle.Text = name;
            }
            else
            {
                HeroDevDot.Fill = (MediaBrush)FindResource("AmberBrush");
                TxtDevBadge.Text = Strings.T("dev.none");
                TxtHeroTitle.Text = "DualSense Wireless Controller";
            }
        }

        void BtnShortcut_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    "Watch Dogs 1 - DualSense.lnk");
                if (File.Exists(path))
                {
                    ShowToast(Strings.IsEn ? "Desktop shortcut already exists" : "桌面快捷方式已存在");
                    return;
                }
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                dynamic link = shell.CreateShortcut(path);
                link.TargetPath = Environment.ProcessPath;
                link.WorkingDirectory = _appDir;
                link.IconLocation = Environment.ProcessPath + ",0";
                link.Save();
                ShowToast(Strings.IsEn ? "Desktop shortcut created" : "已创建桌面快捷方式");
            }
            catch (Exception ex) { ShowToast(ex.Message, isError: true); }
        }

        string FeedbackStatus()
        {
            bool en = Strings.IsEn;
            string idle = en ? "Start the engine and enter the game to see the active profile." : "启动驱动并进入游戏后，这里会显示反馈类型和识别来源。";
            try
            {
                if (_engineProc == null || _engineProc.HasExited) return idle;
                string path = Path.Combine(_appDir, "logs", "feedback.log");
                if (!File.Exists(path)) return idle;
                var f = File.ReadAllText(path).Split('|');
                if (f.Length != 6 || f[0] != _engineProc.Id.ToString()) return idle;
                if (f[1] == "idle") return en ? "Waiting for game focus" : "等待游戏切至前台";
                if (f[1] == "vehicle") return en ? "Driving feedback" : "驾驶反馈";
                if (f[1] == "paused") return en ? "Feedback paused" : "反馈已暂停";
                string source = f[3] switch
                {
                    "1" => en ? "Stick prediction" : "摇杆预测",
                    "3" => en ? "Game wheel" : "游戏轮盘",
                    "5" => en ? "Ammo change" : "弹药变化",
                    _ => en ? "Default" : "默认配置"
                };
                string bridge = f[1] == "fallback" ? (en ? "Standalone" : "独立模式")
                    : (en ? $"Ammo {f[4]}/6 · Wheel " : $"弹药 {f[4]}/6 · 轮盘监听") +
                      (f[5] == "True" ? (en ? "on" : "开") : (en ? "off" : "关"));
                string label = WeaponProfiles.DisplayName(f[2], en);
                int start = label.IndexOf('[');
                if (start >= 0 && label.EndsWith("]")) label = label.Substring(start + 1).TrimEnd(']');
                return $"{label}   /   {source}   ·   {bridge}";
            }
            catch (Exception) { return idle; }
        }

        void UpdateGameTelemetryUi()
        {
            TxtFeedback.Text = FeedbackStatus();
            DotLua.Fill = (MediaBrush)FindResource("AmberBrush");
            bool gameAlive = false;
            DateTime gameStartUtc = DateTime.MinValue;
            try
            {
                var procs = Process.GetProcessesByName("watch_dogs");
                if (procs.Length > 0)
                {
                    gameAlive = true;
                    try { gameStartUtc = procs[0].StartTime.ToUniversalTime(); } catch { }
                }
                foreach (var p in procs) { try { p.Dispose(); } catch { } }
            }
            catch { }

            string gameDir = TxtGamePath.Text.Trim();
            bool validDir = IsValidGameDir(gameDir);
            string statePath = validDir
                ? Path.Combine(gameDir, "data_win64", "logs", "ds5_state.txt")
                : "";

            if (!gameAlive)
            {
                GameStateDot.Fill = (MediaBrush)FindResource("TextMuted");
                TxtGameState.Text = Strings.T("game.wait");
                TxtGameDetail.Text = IsEngineRunning() ? (Strings.IsEn ? "Engine ready" : "驱动已就绪") : (Strings.IsEn ? "Idle" : "待机");
                DotLua.Fill = (MediaBrush)FindResource("AmberBrush");
                return;
            }

            GameStateDot.Fill = (MediaBrush)FindResource("GreenBrush");
            if (!string.IsNullOrEmpty(statePath) && File.Exists(statePath))
            {
                try
                {
                    var lastWriteUtc = File.GetLastWriteTimeUtc(statePath);
                    var age = DateTime.UtcNow - lastWriteUtc;
                    if (age.TotalSeconds < 2.2)
                    {
                        var bridge = new GameStateBridge(statePath);
                        var st = bridge.Poll();
                        DotLua.Fill = (MediaBrush)FindResource("GreenBrush");

                        if (st.InVehicle)
                        {
                            string veh = string.IsNullOrEmpty(st.VehicleName) ? "Car" : st.VehicleName;
                            TxtGameState.Text = Strings.T("game.veh", veh);
                        }
                        else
                        {
                            TxtGameState.Text = Strings.T("game.foot");
                        }

                        var detail = new List<string>();
                        if (st.FelonyLevel > 0) detail.Add(Strings.T("game.wanted", st.FelonyLevel));
                        if (!string.IsNullOrEmpty(st.CurrentWeapon)) detail.Add(WeaponProfiles.DisplayName(st.CurrentWeapon, Strings.IsEn));
                        detail.Add($"HP {(int)st.HealthPercent}%");
                        TxtGameDetail.Text = string.Join(" · ", detail);
                        return;
                    }

                    // 只要本次游戏启动后已经写过 ds5_state.txt，说明 Lua 状态桥已正常接入，
                    // 当前只是游戏切到后台暂停或读条，绝不能误显示成“独立兜底模式”！
                    if (gameStartUtc > DateTime.MinValue && lastWriteUtc >= gameStartUtc.AddSeconds(-5))
                    {
                        DotLua.Fill = (MediaBrush)FindResource("GreenBrush");
                        TxtGameState.Text = Strings.IsEn ? "Lua Bridge Connected" : "Lua 状态桥已连接";
                        TxtGameDetail.Text = Strings.IsEn
                            ? "Paused in background / loading (resumes in game)"
                            : "游戏在后台暂停或读条中（切回游戏自动恢复）";
                        return;
                    }
                }
                catch { }
            }

            // 刚启动游戏且检测到 NexusTools 时，在进主菜单/读条的前 35 秒显示加载等待，而不是急着报兜底模式
            bool hasNexusTools = false;
            if (validDir) DiagnosticReport.CheckNexusToolsLoader(gameDir, out _, out hasNexusTools, out _);
            bool recentlyLaunched = gameStartUtc > DateTime.MinValue && (DateTime.UtcNow - gameStartUtc).TotalSeconds < 35;

            TxtGameState.Text = Strings.IsEn ? "Watch Dogs 1 Running" : "Watch Dogs 1 运行中";
            if (hasNexusTools && recentlyLaunched)
            {
                TxtGameDetail.Text = Strings.IsEn
                    ? "Waiting to enter world (Main menu / loading…)"
                    : "等待进入游戏世界（主菜单 / 读条中…）";
            }
            else
            {
                TxtGameDetail.Text = Strings.IsEn
                    ? "Standalone Fallback (HD Rumble / Basic Triggers)"
                    : "独立兜底模式（基础 HD 震动 / 举枪扳机）";
            }
        }

        void AnimTimer_Tick(object sender, EventArgs e)
        {
            if (_hardwareBusy) return;
            _breathPhase += 0.08;
            double b = 0.55 + 0.45 * Math.Sin(_breathPhase);
            if (_idleLightMode == "static") b = 0.92;
            else if (_idleLightMode == "off") b = 0.12;

            DsLightLeftGlow.Opacity = b * 0.85;
            DsLightRightGlow.Opacity = b * 0.85;
            DsAura.Opacity = b * 0.28;
        }

        void SetHeroLightbarColor(MediaColor color)
        {
            var brush = new MediaBrush(color);
            DsLightLeft.Stroke = brush;
            DsLightRight.Stroke = brush;
            DsLightLeftGlow.Stroke = brush;
            DsLightRightGlow.Stroke = brush;
            DsAura.Fill = brush;
        }

        // ══════════════════ LIVE HARDWARE PREVIEWS ══════════════════

        bool EnsureCanPreviewHardware()
        {
            if (IsEngineRunning())
            {
                ShowToast(Strings.T("tr.pausehint"), isError: false);
                return false;
            }
            if (_hardwareBusy) return false;
            return true;
        }

        void CmbWeapon_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateTriggerTravelBar();
        }

        void UpdateTriggerTravelBar()
        {
            int idx = CmbWeapon.SelectedIndex;
            if (idx < 0 || idx >= AllArchetypes.Length) idx = 0;
            var p = WeaponProfiles.ForArchetype(AllArchetypes[idx]);

            double takeUp = Math.Max(5, p.TakeUp / 238.0 * 100.0);
            double resist = p.FullAuto
                ? Math.Max(22, (160 - p.TakeUp) / 238.0 * 100.0)
                : Math.Max(10, (p.Break - p.TakeUp) / 238.0 * 100.0);
            double after = Math.Max(5, 100.0 - takeUp - resist);

            ColFreeTravel.Width = new GridLength(takeUp, GridUnitType.Star);
            ColResistZone.Width = new GridLength(resist, GridUnitType.Star);
            ColAfterBreak.Width = new GridLength(after, GridUnitType.Star);

            TxtWeaponSpec.Text = p.FullAuto
                ? (Strings.IsEn ? $"Full-Auto · {p.BuzzFreq}Hz Kick · L2 {p.AimForce}" : $"全自动连发 · {p.BuzzFreq}Hz 反推 · L2阻尼 {p.AimForce}")
                : (Strings.IsEn ? $"TakeUp {p.TakeUp} · Break {p.Break} · Force {p.Force}" : $"行程 {p.TakeUp}→{p.Break} · 墙力 {p.Force} · L2 {p.AimForce}");
        }

        async void BtnTryTrigger_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureCanPreviewHardware()) return;
            int idx = Math.Max(0, Math.Min(AllArchetypes.Length - 1, CmbWeapon.SelectedIndex));
            var arch = AllArchetypes[idx];
            float str = (float)SldTrStr.Value;
            byte aimF = (byte)Math.Round(SldTrAim.Value);

            _hardwareBusy = true;
            BtnTryTrigger.IsEnabled = false;
            ShowToast(Strings.IsEn ? "Pull L2 / R2 now (4s preview)…" : "请立即扣动 L2 / R2 感受扳机（4 秒预览）…");

            await Task.Run(async () =>
            {
                try
                {
                    TriggerProfile.Intensity = str;
                    AimTrigger.Force = aimF;
                    var prof = WeaponProfiles.ForArchetype(arch);
                    using var hid = new DualSenseHid();
                    if (!hid.Open()) return;
                    hid.SetBothTriggers(prof.Build(), AimTrigger.BuildForWeapon(prof, true), force: true);
                    await Task.Delay(4000);
                    hid.ResetEffects();
                }
                catch { }
            });

            BtnTryTrigger.IsEnabled = true;
            _hardwareBusy = false;
        }

        async void BtnHapticTest_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureCanPreviewHardware()) return;
            if (sender is not Button btn || btn.Tag is not string kind) return;

            float intensity = (float)SldHaInt.Value;
            _hardwareBusy = true;

            await Task.Run(async () =>
            {
                try
                {
                    using var hid = new DualSenseHid();
                    if (hid.Open()) hid.ReleaseRumbleToAudioHaptics();

                    using var eng = new HapticEngine();
                    if (!eng.Open(preferExclusive: false)) return;

                    switch (kind)
                    {
                        case "pistol":
                            eng.Impulse(0.55f * intensity, 0.85f * intensity, 28, 108f, 0.65f);
                            await Task.Delay(55);
                            eng.Impulse(0.25f * intensity, 0.35f * intensity, 18, 280f, 0.85f);
                            await Task.Delay(260);
                            break;
                        case "ak":
                            for (int i = 0; i < 4; i++)
                            {
                                eng.Impulse(0.68f * intensity, 0.96f * intensity, 34, 96f, 0.60f);
                                eng.VibrateSweep(0.42f * intensity, 0.72f * intensity, 54, 110f, 54f, 0.25f);
                                await Task.Delay(105);
                            }
                            await Task.Delay(200);
                            break;
                        case "sniper":
                            eng.Impulse(0.95f * intensity, 1.00f * intensity, 48, 78f, 0.55f);
                            eng.VibrateSweep(0.85f * intensity, 1.00f * intensity, 130, 92f, 44f, 0.30f);
                            await Task.Delay(320);
                            break;
                        case "melee":
                            eng.Impulse(0.92f * intensity, 1.00f * intensity, 38, 125f, 0.65f);
                            eng.VibrateSweep(0.92f * intensity, 1.00f * intensity, 96, 88f, 48f, 0.24f);
                            await Task.Delay(260);
                            break;
                        case "crash":
                            eng.Impulse(1.00f * intensity, 1.00f * intensity, 56, 72f, 0.65f);
                            eng.VibrateSweep(0.95f * intensity, 0.95f * intensity, 220, 84f, 40f, 0.30f);
                            await Task.Delay(360);
                            break;
                        case "hack":
                            eng.VibrateSweep(0.45f * intensity, 0.45f * intensity, 55, 165f, 230f, 0.15f);
                            await Task.Delay(95);
                            eng.VibrateSweep(0.65f * intensity, 0.65f * intensity, 75, 190f, 290f, 0.18f);
                            await Task.Delay(240);
                            break;
                    }
                }
                catch { }
            });

            _hardwareBusy = false;
        }

        async void BtnSpeakerTest_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureCanPreviewHardware()) return;
            if (sender is not Button btn || btn.Tag is not string evtName) return;
            if (!Enum.TryParse<SpeakerEvent>(evtName, out var evt)) return;

            byte vol = (byte)Math.Round(SldSpVol.Value);
            float gain = (float)SldSpGain.Value;
            _hardwareBusy = true;

            await Task.Run(async () =>
            {
                try
                {
                    using var hid = new DualSenseHid();
                    if (hid.Open()) hid.SetSpeakerVolume(vol, true, 7);

                    using var eng = new HapticEngine
                    {
                        SpeakerEnabled = true,
                        SpeakerVolume = vol,
                        SpeakerGain = gain,
                        SpeakerCooldownMs = 0
                    };
                    if (!eng.Open(preferExclusive: false)) return;
                    eng.PlayEvent(evt, 1.0f);
                    await Task.Delay(evt == SpeakerEvent.PhoneRing || evt == SpeakerEvent.RadioChatter ? 1400 : 750);
                }
                catch { }
            });

            _hardwareBusy = false;
        }

        async void BtnLightTest_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string preset) return;

            MediaColor uiColor = preset switch
            {
                "hack"   => MediaColor.FromRgb(0x00, 0xFF, 0xE5),
                "focus"  => MediaColor.FromRgb(0xCB, 0xEB, 0xFF),
                "combat" => MediaColor.FromRgb(0xFF, 0x8C, 0x00),
                "wanted" => MediaColor.FromRgb(0xEF, 0x44, 0x44),
                "crit"   => MediaColor.FromRgb(0xEF, 0x44, 0x44),
                _        => MediaColor.FromRgb(0x00, 0xD4, 0xFF),
            };
            SetHeroLightbarColor(uiColor);

            if (!EnsureCanPreviewHardware()) return;
            _hardwareBusy = true;

            await Task.Run(async () =>
            {
                try
                {
                    using var hid = new DualSenseHid();
                    if (!hid.Open()) return;

                    if (preset == "wanted")
                    {
                        for (int i = 0; i < 10; i++)
                        {
                            bool red = (i % 2 == 0);
                            hid.SetLightbarAndPlayerLeds(red ? (byte)255 : (byte)0, 0, red ? (byte)0 : (byte)255, 0, 0x1F);
                            Dispatcher.Invoke(() => SetHeroLightbarColor(red
                                ? MediaColor.FromRgb(0xEF, 0x44, 0x44)
                                : MediaColor.FromRgb(0x3B, 0x82, 0xF6)));
                            await Task.Delay(170);
                        }
                        hid.SetLightbarAndPlayerLeds(0, 180, 255, 0, 0x04);
                        Dispatcher.Invoke(() => SetHeroLightbarColor(MediaColor.FromRgb(0x00, 0xD4, 0xFF)));
                    }
                    else
                    {
                        byte r = uiColor.R, g = uiColor.G, b = uiColor.B;
                        hid.SetLightbarAndPlayerLeds(r, g, b, 0, 0x04);
                        await Task.Delay(250);
                    }
                }
                catch { }
            });

            _hardwareBusy = false;
        }

        // ══════════════════ ONE-CLICK PLUGIN DEPLOYMENT ══════════════════

        static bool IsValidGameDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            return File.Exists(Path.Combine(dir, "bin", "Watch_Dogs.exe"))
                || File.Exists(Path.Combine(dir, "bin", "watch_dogs.exe"));
        }

        static string AutoDetectWatchDogsDir()
        {
            var candidates = new List<string>
            {
                @"E:\SteamLibrary\steamapps\common\Watch_Dogs",
                @"C:\Program Files (x86)\Steam\steamapps\common\Watch_Dogs",
                @"D:\SteamLibrary\steamapps\common\Watch_Dogs",
                @"F:\SteamLibrary\steamapps\common\Watch_Dogs",
                @"G:\SteamLibrary\steamapps\common\Watch_Dogs",
                @"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games\Watch_Dogs",
                @"D:\Ubisoft\Watch_Dogs"
            };

            // Also parse Steam libraryfolders.vdf
            try
            {
                string vdf = @"C:\Program Files (x86)\Steam\steamapps\libraryfolders.vdf";
                if (File.Exists(vdf))
                {
                    string txt = File.ReadAllText(vdf);
                    foreach (Match m in Regex.Matches(txt, "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string lib = m.Groups[1].Value.Replace(@"\\", @"\");
                        candidates.Add(Path.Combine(lib, "steamapps", "common", "Watch_Dogs"));
                    }
                }
            }
            catch { }

            return candidates.FirstOrDefault(IsValidGameDir);
        }

        void TxtGamePath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressEvents) return;
            RefreshPluginStatus();
            _saveDebounceTimer.Stop();
            _saveDebounceTimer.Start();
        }

        void BtnBrowseGame_Click(object sender, RoutedEventArgs e)
        {
            using var dlg = new Forms.FolderBrowserDialog
            {
                Description = Strings.T("st.dir"),
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(TxtGamePath.Text) ? TxtGamePath.Text : ""
            };
            if (dlg.ShowDialog() == Forms.DialogResult.OK)
            {
                TxtGamePath.Text = dlg.SelectedPath;
                SaveConfig(showToast: false);
                RefreshPluginStatus();
            }
        }

        void RefreshPluginStatus()
        {
            string gameDir = TxtGamePath.Text.Trim();
            bool valid = IsValidGameDir(gameDir);

            bool bridgeOk = valid && Directory.Exists(Path.Combine(gameDir, "data_win64", "mods", "ds5_bridge"));
            const string script = @"workspace\domino\user\windycity\mods\ds5_bridge\autostart.lua";
            string bundled = Path.Combine(_gameFilesDir, "ds5_bridge", script);
            string installed = valid ? Path.Combine(gameDir, "data_win64", "mods", "ds5_bridge", script) : "";
            bool updateLua = bridgeOk && File.Exists(bundled) && (!File.Exists(installed) || !SameFileHash(bundled, installed));
            BtnLuaUpdate.Visibility = updateLua ? Visibility.Visible : Visibility.Collapsed;
            string dstAsi = valid ? Path.Combine(gameDir, "bin", "zDS5AudioRouter.asi") : "";
            string srcAsi = Path.Combine(_gameFilesDir, "zDS5AudioRouter.asi");
            bool asiExists = valid && File.Exists(dstAsi);
            bool asiLatest = asiExists && File.Exists(srcAsi) && SameFileHash(dstAsi, srcAsi);

            DotBridgeInst.Fill = (MediaBrush)FindResource(bridgeOk && !updateLua ? "GreenBrush" : "AmberBrush");
            TxtBridgeStatus.Text = updateLua ? (Strings.IsEn ? "Update available" : "可更新") : bridgeOk ? Strings.T("st.ok") : Strings.T("st.miss");

            DotAsiInst.Fill = (MediaBrush)FindResource(asiLatest ? "GreenBrush" : (asiExists ? "CyanBrush" : "AmberBrush"));
            if (asiLatest)
                TxtAsiStatus.Text = Strings.T("st.ok");
            else if (asiExists)
                TxtAsiStatus.Text = Strings.IsEn ? "Installed (Update Available)" : "已安装（可更新至最新版）";
            else
                TxtAsiStatus.Text = Strings.T("st.miss");

            bool hasAsiLoader = false, hasNexusTools = false;
            if (valid)
                DiagnosticReport.CheckNexusToolsLoader(gameDir, out hasAsiLoader, out hasNexusTools, out _);

            if (DotNexusInst != null && TxtNexusStatus != null)
            {
                DotNexusInst.Fill = (MediaBrush)FindResource(hasNexusTools ? "GreenBrush" : (hasAsiLoader ? "CyanBrush" : "AmberBrush"));
                TxtNexusStatus.Text = !valid
                    ? Strings.T("st.miss")
                    : (hasNexusTools ? Strings.T("st.nt.ok") : (hasAsiLoader ? Strings.T("st.nt.asi") : Strings.T("st.nt.miss")));
            }
            if (BannerNexusWarn != null)
            {
                BannerNexusWarn.Visibility = (valid && !hasNexusTools) ? Visibility.Visible : Visibility.Collapsed;
                if (TxtNexusWarnTitle != null) TxtNexusWarnTitle.Text = Strings.T("st.nt.warn.t");
                if (TxtNexusWarnDesc != null) TxtNexusWarnDesc.Text = Strings.T("st.nt.warn.d");
            }

            RefreshViGEmStatus();
        }

        static bool IsViGEmBusInstalled()
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ViGEmBus");
                return key != null;
            }
            catch { return false; }
        }

        void RefreshViGEmStatus()
        {
            if (!IsInitialized || BannerVigemWarn == null) return;
            bool installed = IsViGEmBusInstalled();
            bool vpadWanted = ChkVirtualPad?.IsChecked == true;

            BannerVigemWarn.Visibility = (!installed && vpadWanted) ? Visibility.Visible : Visibility.Collapsed;

            if (DotXInput != null)
            {
                DotXInput.Fill = (MediaBrush)FindResource(installed ? "GreenBrush" : (vpadWanted ? "AmberBrush" : "TextMuted"));
            }
            if (DotVigemInst != null)
            {
                DotVigemInst.Fill = (MediaBrush)FindResource(installed ? "GreenBrush" : "AmberBrush");
            }
            if (TxtVigemStatus != null)
            {
                TxtVigemStatus.Text = Strings.T(installed ? "vigem.st.ok" : "vigem.st.miss");
            }
            if (!_vigemInstalling && BtnInstallVigemSetup != null)
            {
                BtnInstallVigemSetup.Content = Strings.T(installed ? "vigem.btn.reinst" : "vigem.btn.inst");
                BtnInstallVigemSetup.BorderBrush = (MediaBrush)FindResource(installed ? "TextMuted" : "AmberBrush");
            }
        }

        async void BtnInstallVigem_Click(object sender, RoutedEventArgs e)
        {
            if (_vigemInstalling) return;
            _vigemInstalling = true;
            if (BtnInstallVigemDash != null) BtnInstallVigemDash.IsEnabled = false;
            if (BtnInstallVigemSetup != null) BtnInstallVigemSetup.IsEnabled = false;

            try
            {
                string redistDir = Path.Combine(_appDir, "redist");
                string installer = Path.Combine(redistDir, "ViGEmBus_Setup.exe");
                if (!File.Exists(installer))
                {
                    string alt = Path.Combine(redistDir, "ViGEmBus_1.22.0_x64_x86_arm64.exe");
                    if (File.Exists(alt)) installer = alt;
                }

                if (!File.Exists(installer))
                {
                    if (BtnInstallVigemDash != null) BtnInstallVigemDash.Content = Strings.T("vigem.btn.dl");
                    if (BtnInstallVigemSetup != null) BtnInstallVigemSetup.Content = Strings.T("vigem.btn.dl");
                    Directory.CreateDirectory(redistDir);
                    UiLogger.Log("INFO", $"Bundled ViGEmBus installer not found locally; downloading from {ViGEmBusDownloadUrl}");

                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("WatchDogs-DS5-Hub/" + SuiteVersion);
                    byte[] data = await http.GetByteArrayAsync(ViGEmBusDownloadUrl);
                    await File.WriteAllBytesAsync(installer, data);
                    UiLogger.Log("INFO", $"Downloaded ViGEmBus installer ({data.Length} bytes) to {installer}");
                }

                if (BtnInstallVigemDash != null) BtnInstallVigemDash.Content = Strings.T("vigem.btn.run");
                if (BtnInstallVigemSetup != null) BtnInstallVigemSetup.Content = Strings.T("vigem.btn.run");

                UiLogger.Log("INFO", $"Launching ViGEmBus installer: {installer}");
                var psi = new ProcessStartInfo
                {
                    FileName = installer,
                    UseShellExecute = true,
                    Verb = "runas"
                };

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    await proc.WaitForExitAsync();
                    UiLogger.Log("INFO", $"ViGEmBus installer exited with code {proc.ExitCode}");
                }

                bool nowOk = IsViGEmBusInstalled();
                RefreshViGEmStatus();
                if (nowOk)
                    ShowToast(Strings.T("msg.vigem.ok"));
                else
                    ShowToast(Strings.T("msg.vigem.cancel"), isError: false);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                // User declined UAC prompt
                UiLogger.Log("WARN", "ViGEmBus UAC elevation canceled by user");
                ShowToast(Strings.T("msg.vigem.cancel"), isError: false);
            }
            catch (Exception ex)
            {
                UiLogger.Log("ERROR", $"InstallViGEmBus failed: {ex}");
                ShowToast(Strings.T("msg.vigem.err", ex.Message), isError: true);
            }
            finally
            {
                _vigemInstalling = false;
                if (BtnInstallVigemDash != null)
                {
                    BtnInstallVigemDash.IsEnabled = true;
                    BtnInstallVigemDash.Content = Strings.T("vigem.btn.inst");
                }
                if (BtnInstallVigemSetup != null)
                {
                    BtnInstallVigemSetup.IsEnabled = true;
                }
                RefreshViGEmStatus();
            }
        }

        void BtnInstallPlugins_Click(object sender, RoutedEventArgs e)
        {
            string gameDir = TxtGamePath.Text.Trim();
            if (!IsValidGameDir(gameDir))
            {
                ShowToast(Strings.T("msg.badpath"), isError: true);
                return;
            }
            if (Process.GetProcessesByName("watch_dogs").Length > 0)
            {
                ShowToast(Strings.T("msg.locked"), isError: true);
                return;
            }

            try
            {
                string srcBridge = Path.Combine(_gameFilesDir, "ds5_bridge");
                string dstBridge = Path.Combine(gameDir, "data_win64", "mods", "ds5_bridge");
                if (Directory.Exists(srcBridge))
                    CopyDirectory(srcBridge, dstBridge);

                // 确保纯原版游戏存在 data_win64\logs 目录，防止 Lua io.open 写 ds5_state.txt 失败
                Directory.CreateDirectory(Path.Combine(gameDir, "data_win64", "logs"));

                string srcAsi = Path.Combine(_gameFilesDir, "zDS5AudioRouter.asi");
                string dstAsi = Path.Combine(gameDir, "bin", "zDS5AudioRouter.asi");
                if (File.Exists(srcAsi))
                    File.Copy(srcAsi, dstAsi, overwrite: true);

                RefreshPluginStatus();
                ShowToast(Strings.T("msg.installed"));
            }
            catch (Exception ex)
            {
                ShowToast("Install Error: " + ex.Message, isError: true);
            }
        }

        void BtnUninstallPlugins_Click(object sender, RoutedEventArgs e)
        {
            string gameDir = TxtGamePath.Text.Trim();
            if (!IsValidGameDir(gameDir))
            {
                ShowToast(Strings.T("msg.badpath"), isError: true);
                return;
            }
            if (Process.GetProcessesByName("watch_dogs").Length > 0)
            {
                ShowToast(Strings.T("msg.locked"), isError: true);
                return;
            }

            try
            {
                string dstBridge = Path.Combine(gameDir, "data_win64", "mods", "ds5_bridge");
                if (Directory.Exists(dstBridge)) Directory.Delete(dstBridge, recursive: true);

                string dstAsi = Path.Combine(gameDir, "bin", "zDS5AudioRouter.asi");
                if (File.Exists(dstAsi)) File.Delete(dstAsi);

                RefreshPluginStatus();
                ShowToast(Strings.T("msg.removed"));
            }
            catch (Exception ex)
            {
                ShowToast("Uninstall Error: " + ex.Message, isError: true);
            }
        }

        // ══════════════════ OTA ONLINE UPDATES ══════════════════

        async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (_otaBusy) return;
            await CheckForUpdatesAsync(silent: false);
        }

        async Task CheckForUpdatesAsync(bool silent)
        {
            if (_otaBusy) return;
            _otaBusy = true;
            if (!silent && BtnCheckUpdate != null)
            {
                BtnCheckUpdate.IsEnabled = false;
                BtnCheckUpdate.Content = Strings.T("st.checking");
            }

            try
            {
                var info = await OtaUpdater.CheckForUpdateAsync(SuiteVersion);
                if (!string.IsNullOrEmpty(info.Error))
                {
                    UiLogger.Log("WARN", $"OTA check failed: {info.Error}");
                    if (!silent) ShowToast(Strings.T("msg.ota.checkerr", info.Error), isError: true);
                    return;
                }

                _latestOtaInfo = info;
                UiLogger.Log("INFO", $"OTA check OK: local=v{SuiteVersion}, latest={info.LatestTag}, hasUpdate={info.HasUpdate}");

                if (info.HasUpdate)
                {
                    RefreshOtaBannerText();
                    BannerOtaUpdate.Visibility = Visibility.Visible;
                    if (!silent)
                    {
                        ShowToast(Strings.T("msg.ota.found", info.LatestVersion));
                        if (NavDash != null) NavDash.IsChecked = true;
                    }
                }
                else
                {
                    BannerOtaUpdate.Visibility = Visibility.Collapsed;
                    if (!silent) ShowToast(Strings.T("msg.ota.latest", SuiteVersion));
                }
            }
            catch (Exception ex)
            {
                UiLogger.Log("ERROR", $"OTA check exception: {ex}");
                if (!silent) ShowToast(Strings.T("msg.ota.checkerr", ex.Message), isError: true);
            }
            finally
            {
                _otaBusy = false;
                if (BtnCheckUpdate != null)
                {
                    BtnCheckUpdate.IsEnabled = true;
                    BtnCheckUpdate.Content = Strings.T("st.update");
                }
            }
        }

        void RefreshOtaBannerText()
        {
            if (_latestOtaInfo == null || !_latestOtaInfo.HasUpdate) return;
            TxtOtaTitle.Text = Strings.T("ota.title", _latestOtaInfo.LatestVersion, SuiteVersion);
            TxtOtaDesc.Text = Strings.T("ota.desc");
            BtnOtaNotes.Content = Strings.T("ota.btn.notes");
            if (!_otaBusy) BtnOtaNow.Content = Strings.T("ota.btn.now");
        }

        void BtnOtaNotes_Click(object sender, RoutedEventArgs e)
        {
            string url = !string.IsNullOrEmpty(_latestOtaInfo?.ReleasePageUrl)
                ? _latestOtaInfo.ReleasePageUrl
                : OtaUpdater.LatestReleaseUrl;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        async void BtnOtaNow_Click(object sender, RoutedEventArgs e)
        {
            if (_otaBusy || _latestOtaInfo == null || !_latestOtaInfo.HasUpdate) return;
            _otaBusy = true;
            BtnOtaNow.IsEnabled = false;
            BtnOtaNotes.IsEnabled = false;
            if (BtnCheckUpdate != null) BtnCheckUpdate.IsEnabled = false;
            BtnOtaNow.Content = Strings.T("ota.btn.dl", 0);

            try
            {
                UiLogger.Log("INFO", $"Starting OTA download: {_latestOtaInfo.DownloadUrl}");
                var progress = new Progress<int>(pct =>
                {
                    BtnOtaNow.Content = Strings.T("ota.btn.dl", pct);
                });

                string zipPath = await OtaUpdater.DownloadAndVerifyZipAsync(_latestOtaInfo, progress);
                UiLogger.Log("INFO", $"OTA zip downloaded & verified: {zipPath}");

                BtnOtaNow.Content = Strings.T("ota.btn.apply");
                StopEngine(showToast: false);
                OtaUpdater.LaunchHotSwapUpdater(zipPath, _appDir, Environment.ProcessId);
                UiLogger.Log("INFO", "Launched OTA hot-swap updater script, exiting current hub...");
                ForceExit();
            }
            catch (Exception ex)
            {
                UiLogger.Log("ERROR", $"OTA update failed: {ex}");
                ShowToast(Strings.T("msg.ota.dlerr", ex.Message), isError: true);
                _otaBusy = false;
                BtnOtaNow.IsEnabled = true;
                BtnOtaNotes.IsEnabled = true;
                if (BtnCheckUpdate != null) BtnCheckUpdate.IsEnabled = true;
                BtnOtaNow.Content = Strings.T("ota.btn.now");
            }
        }

        // ══════════════════ UTILITIES ══════════════════

        void BtnExportDiag_Click(object sender, RoutedEventArgs e) => ExportDiagnosticLog();

        async void ExportDiagnosticLog()
        {
            if (BtnExportDiag != null) BtnExportDiag.IsEnabled = false;
            try
            {
                string gameDir = TxtGamePath.Text.Trim();
                bool engineRunning = IsEngineRunning();
                string padName = _lastDetectedPadName;
                string padErr = _lastPadError;
                bool padConnected = _lastPadConnected;

                string reportPath = await Task.Run(() =>
                    DiagnosticReport.Generate(
                        _appDir,
                        _configPath,
                        gameDir,
                        SuiteVersion,
                        engineRunning,
                        padConnected,
                        padName,
                        padErr));

                UiLogger.Log("INFO", $"Exported diagnostic report: {reportPath}");
                ShowToast(Strings.T("msg.diag.ok"));
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{reportPath}\"") { UseShellExecute = true });
                }
                catch { }
            }
            catch (Exception ex)
            {
                UiLogger.Log("ERROR", $"ExportDiagnosticLog failed: {ex}");
                ShowToast(Strings.T("msg.diag.err", ex.Message), isError: true);
            }
            finally
            {
                if (BtnExportDiag != null) BtnExportDiag.IsEnabled = true;
            }
        }

        void BtnOpenCfg_Click(object sender, RoutedEventArgs e)
        {
            if (!File.Exists(_configPath)) SaveConfig(showToast: false);
            try { Process.Start(new ProcessStartInfo(_configPath) { UseShellExecute = true }); } catch { }
        }

        void BtnOpenDir_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", _appDir) { UseShellExecute = true }); } catch { }
        }

        void BtnResetDef_Click(object sender, RoutedEventArgs e)
        {
            _suppressEvents = true;
            ChkVirtualPad.IsChecked = true;
            ChkVoiceRouter.IsChecked = true;
            ChkAutoStart.IsChecked = false;
            ChkMinTray.IsChecked = true;
            SldTrStr.Value = 1.0;
            SldTrAim.Value = 85;
            SldHaInt.Value = 1.0;
            SldHaNoise.Value = 0.06;
            ChkGyro.IsChecked = false;
            _gyroOutMode = "stick";
            _gyroActMode = "l2";
            _gyroSpaceMode = "hybrid";
            SldGyroSensX.Value = 1.0;
            SldGyroSensY.Value = 0.85;
            SldGyroAdz.Value = 18;
            SldGyroSmooth.Value = 35;
            ChkGyroInvX.IsChecked = false;
            ChkGyroInvY.IsChecked = false;
            ChkGyroVeh.IsChecked = false;
            ChkSpEn.IsChecked = true;
            SldSpVol.Value = 100;
            SldSpGain.Value = 1.0;
            ChkMicLure.IsChecked = true;
            _idleLightMode = "breath";
            SldLbDepth.Value = 0.45;
            ChkTpEn.IsChecked = true;
            SldTpDead.Value = 140;
            UpdateSliderReadouts();
            UpdateLbModeButtons();
            UpdateGyroModeButtons();
            _suppressEvents = false;
            SaveConfig(showToast: true);
        }

        // ══════════════════ LANGUAGE APPLICATION ══════════════════

        void ApplyLanguage()
        {
            Title = Strings.T("app.title");
            TxtAppTitle.Text = Strings.T("app.title");
            TxtTitleVersion.Text = "v" + SuiteVersion;
            TxtAboutVersion.Text = $"Watch Dogs 1 · DualSense Suite v{SuiteVersion}";
            TxtBrandSub.Text = Strings.IsEn ? "DualSense  /  Control Hub" : "DualSense  /  控制中心";
            BtnShortcut.Content = Strings.IsEn ? "Create desktop shortcut" : "创建桌面快捷方式";
            BtnLuaUpdate.Content = Strings.IsEn ? "Lua bridge update available  →  Open Setup and select Install / Update Plugins" : "检测到旧版 Lua 状态桥  →  前往部署页面，点击「安装 / 更新游戏插件」";
            BtnLang.Content = Strings.IsEn ? "中文" : "EN";

            TxtNavDash.Text = Strings.T("nav.dash");
            TxtNavTriggers.Text = Strings.T("nav.triggers");
            TxtNavAudio.Text = Strings.T("nav.audio");
            TxtNavTouchpad.Text = Strings.T("nav.touchpad");
            TxtNavSetup.Text = Strings.T("nav.setup");

            if (_snapshot) TxtDevBadge.Text = Strings.IsEn ? "USB  /  DualSense + Edge" : "USB  /  DualSense 与 Edge";
            TxtHeroSub.Text = Strings.IsEn
                ? "USB 4ch LRA HD Haptics · 8-Tier Adaptive Triggers · XAudio2 Exclusive Pad Speaker"
                : "USB 4ch LRA HD 触觉 · 8 档自适应扳机 · XAudio2 专属电话喇叭";
            BtnQuickInstallNav.Content = Strings.IsEn ? "Game Plugins" : "检查游戏插件";

            TxtBadgeHaptics.Text = Strings.T("badge.haptics");
            TxtBadgeXInput.Text = Strings.T("badge.xinput");
            TxtBadgeSpeaker.Text = Strings.T("badge.speaker");
            TxtBadgeLua.Text = Strings.T("badge.lua");

            TxtDashQuick.Text = Strings.T("dash.quick");
            TxtDashVpad.Text = Strings.T("dash.vpad");
            TxtDashVpadDesc.Text = Strings.T("dash.vpad.desc");
            TxtDashRouter.Text = Strings.T("dash.router");
            TxtDashRouterDesc.Text = Strings.T("dash.router.desc");
            TxtDashAutoStart.Text = Strings.T("dash.autostart");
            TxtDashAutoStartDesc.Text = Strings.T("dash.autostart.d");
            TxtDashTray.Text = Strings.T("dash.tray");
            TxtDashTrayDesc.Text = Strings.T("dash.tray.d");
            TxtVigemWarnTitle.Text = Strings.T("vigem.warn.t");
            TxtVigemWarnDesc.Text = Strings.T("vigem.warn.d");
            if (!_vigemInstalling) BtnInstallVigemDash.Content = Strings.T("vigem.btn.inst");
            RefreshOtaBannerText();

            TxtTrCard.Text = Strings.T("tr.card");
            TxtTrStr.Text = Strings.T("tr.str");
            TxtTrAim.Text = Strings.T("tr.aim");
            TxtTrPreview.Text = Strings.T("tr.preview");
            BtnTryTrigger.Content = Strings.T("tr.try");
            TxtHaCard.Text = Strings.T("ha.card");
            TxtHaInt.Text = Strings.T("ha.int");
            TxtHaNoise.Text = Strings.T("ha.noise");
            TxtHaTest.Text = Strings.T("ha.test");
            BtnHaPistol.Content = Strings.T("ha.t.pistol");
            BtnHaAk.Content = Strings.T("ha.t.ak");
            BtnHaSniper.Content = Strings.T("ha.t.sniper");
            BtnHaMelee.Content = Strings.T("ha.t.melee");
            BtnHaCrash.Content = Strings.T("ha.t.crash");
            BtnHaHack.Content = Strings.T("ha.t.hack");

            // Populate weapon selector combo cleanly
            int prevSel = Math.Max(0, CmbWeapon.SelectedIndex);
            CmbWeapon.Items.Clear();
            string[] wpNames = Strings.IsEn
                ? new[] {
                    "1. Light / Suppressed Pistol (P9mm, 1911)",
                    "2. Heavy Pistol / Revolver (D-50, .357)",
                    "3. High-RPM SMG (Vector, MP5)",
                    "4. Assault Rifle (AK-47, 416, ACR)",
                    "5. Light Machine Gun (U100)",
                    "6. Shotgun (M1014, SG-590)",
                    "7. Precision Sniper (SVD, SR-25)",
                    "8. Heavy Anti-Materiel / Launcher (M107, GL-94)"
                }
                : new[] {
                    "1. 轻型 / 消音手枪（P9mm, 1911）",
                    "2. 重手枪 / 左轮（沙漠之鹰 D50, .357）",
                    "3. 高速冲锋枪（Vector, MP5）",
                    "4. 全自动突击步枪（AK-47, 416, ACR）",
                    "5. 轻机枪 / 重火力连发（U100）",
                    "6. 霰弹枪（M1014, SG-590）",
                    "7. 精准狙击步枪（SVD, SR-25）",
                    "8. 重型反器材 / 榴弹（M107 巴雷特, GL-94）"
                };
            foreach (var w in wpNames) CmbWeapon.Items.Add(w);
            CmbWeapon.SelectedIndex = Math.Min(prevSel, wpNames.Length - 1);
            UpdateTriggerTravelBar();

            TxtSpCard.Text = Strings.T("sp.card");
            TxtSpEn.Text = Strings.T("sp.en");
            TxtSpEnDesc.Text = Strings.T("sp.en.d");
            TxtSpVol.Text = Strings.T("sp.vol");
            TxtSpGain.Text = Strings.T("sp.gain");
            TxtSpMic.Text = Strings.T("sp.mic");
            TxtSpMicDesc.Text = Strings.T("sp.mic.d");
            TxtSpTest.Text = Strings.T("sp.test");
            BtnSpHStart.Content = Strings.T("sp.t.hstart");
            BtnSpHOk.Content = Strings.T("sp.t.hok");
            BtnSpRing.Content = Strings.T("sp.t.ring");
            BtnSpRadio.Content = Strings.T("sp.t.radio");
            BtnSpSwap.Content = Strings.T("sp.t.swap");
            BtnSpHeart.Content = Strings.T("sp.t.heart");

            TxtLbCard.Text = Strings.T("lb.card");
            TxtLbIdle.Text = Strings.T("lb.idle");
            BtnLbBreath.Content = Strings.T("lb.m.breath");
            BtnLbStatic.Content = Strings.T("lb.m.static");
            BtnLbOff.Content = Strings.T("lb.m.off");
            TxtLbDepth.Text = Strings.T("lb.depth");
            TxtLbTest.Text = Strings.T("lb.test");
            TxtLbCIdle.Text = Strings.T("lb.c.idle");
            TxtLbCHack.Text = Strings.T("lb.c.hack");
            TxtLbCFocus.Text = Strings.T("lb.c.focus");
            TxtLbCCombat.Text = Strings.T("lb.c.combat");
            TxtLbCWanted.Text = Strings.T("lb.c.wanted");
            TxtLbCCrit.Text = Strings.T("lb.c.crit");

            TxtTpMapCard.Text = Strings.T("tp.mapcard");
            TxtTpLeftClick.Text = Strings.T("tp.leftclick");
            TxtTpRightClick.Text = Strings.T("tp.rightclick");
            TxtTpFootH.Text = Strings.T("tp.foot.h");
            TxtTpFootUp.Text = Strings.T("tp.foot.up");
            TxtTpFootDn.Text = Strings.T("tp.foot.dn");
            TxtTpFootLt.Text = Strings.T("tp.foot.lt");
            TxtTpFootRt.Text = Strings.T("tp.foot.rt");
            TxtTpVehH.Text = Strings.T("tp.veh.h");
            TxtTpVehUp.Text = Strings.T("tp.veh.up");
            TxtTpVehDn.Text = Strings.T("tp.veh.dn");
            TxtTpVehRt.Text = Strings.T("tp.veh.rt");
            TxtTpVehLt.Text = Strings.T("tp.veh.lt");
            TxtTpCfgCard.Text = Strings.T("tp.cfgcard");
            TxtTpEn.Text = Strings.T("tp.en");
            TxtTpEnDesc.Text = Strings.T("tp.en.d");
            TxtTpDead.Text = Strings.T("tp.dead");

            TxtGyroCard.Text = Strings.T("gy.card");
            TxtGyroCardDesc.Text = Strings.T("gy.card.d");
            TxtGyroOutLabel.Text = Strings.T("gy.out");
            BtnGyroOutStick.Content = Strings.T("gy.out.stick");
            BtnGyroOutMouse.Content = Strings.T("gy.out.mouse");
            TxtGyroActLabel.Text = Strings.T("gy.act");
            BtnGyroActL2.Content = Strings.T("gy.act.l2");
            BtnGyroActAlways.Content = Strings.T("gy.act.always");
            TxtGyroSpaceLabel.Text = Strings.T("gy.space");
            BtnGyroSpHybrid.Content = Strings.T("gy.sp.hybrid");
            BtnGyroSpYaw.Content = Strings.T("gy.sp.yaw");
            BtnGyroSpRoll.Content = Strings.T("gy.sp.roll");
            TxtGyroSensX.Text = Strings.T("gy.sx");
            TxtGyroSensY.Text = Strings.T("gy.sy");
            TxtGyroAdz.Text = Strings.T("gy.adz");
            TxtGyroSmooth.Text = Strings.T("gy.smooth");
            TxtGyroInvX.Text = Strings.T("gy.invx");
            TxtGyroInvY.Text = Strings.T("gy.invy");
            TxtGyroVeh.Text = Strings.T("gy.veh");
            UpdateGyroModeButtons();

            TxtStCard.Text = Strings.T("st.card");
            TxtStDir.Text = Strings.T("st.dir");
            BtnBrowseGame.Content = Strings.T("st.browse");
            BtnInstallPlugins.Content = Strings.T("st.install");
            BtnUninstallPlugins.Content = Strings.T("st.uninstall");
            TxtStTips.Text = Strings.T("st.tips");
            TxtStTipsBody.Text = Strings.T("st.tips.body");
            if (!_otaBusy) BtnCheckUpdate.Content = Strings.T("st.update");
            BtnExportDiag.Content = Strings.T("st.diag");
            BtnOpenCfg.Content = Strings.T("st.opencfg");
            BtnOpenDir.Content = Strings.T("st.opendir");
            BtnResetDef.Content = Strings.T("st.reset");

            if (_trayOpenItem != null) _trayOpenItem.Text = Strings.IsEn ? "Open Control Hub" : "打开控制中心";
            if (_trayDiagItem != null) _trayDiagItem.Text = Strings.T("tray.diag");
            if (_trayExitItem != null) _trayExitItem.Text = Strings.IsEn ? "Exit Completely" : "彻底退出";

            UpdateEngineStatusUi();
            UpdateGameTelemetryUi();
            RefreshPluginStatus();
        }

        // ══════════════════ HELPERS ══════════════════

        void ShowToast(string msg, bool isError = false)
        {
            TxtToast.Text = msg;
            ToastBorder.BorderBrush = (MediaBrush)FindResource(isError ? "RedBrush" : "CyanBrush");
            ToastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        static void CopyDirectory(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (var file in Directory.GetFiles(sourceDir))
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
            foreach (var sub in Directory.GetDirectories(sourceDir))
                CopyDirectory(sub, Path.Combine(destDir, Path.GetFileName(sub)));
        }

        static bool SameFileHash(string pathA, string pathB)
        {
            try
            {
                using var sha = SHA256.Create();
                using var fa = File.OpenRead(pathA);
                using var fb = File.OpenRead(pathB);
                var ha = sha.ComputeHash(fa);
                var hb = sha.ComputeHash(fb);
                return ha.SequenceEqual(hb);
            }
            catch { return false; }
        }
    }
}
