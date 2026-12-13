using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DS5WD
{
    internal static class Program
    {
        const string Version = "1.1.5";
        static EngineLogTee _logTee;

        // 运行模式
        public enum Mode { Standalone, WithMod }

        static Mode _mode;
        static bool _forceStandalone;

        static DualSenseHid _hid;
        static HapticEngine _haptics;
        static LightbarController _lights;
        static AudioLoopback _audio;
        static AudioHaptics _audioHaptics;
        static TriggerInference _inference;
        static ContextInference _context;
        static GameStateBridge _bridge;
        static readonly AmmoWeaponIdentifier _ammoId = new();
        static volatile bool _allowPrediction;
        static string _pendingPrediction;
        static long _lastR2Input = -10000;
        static string _feedbackPath, _lastFeedback;
        static long _nextFeedbackCheck;

        static void PublishFeedback(long now)
        {
            if (now < _nextFeedbackCheck) return;
            _nextFeedbackCheck = now + 250;
            var state = _isLiveInWorld ? _bridge?.Current : null;
            string mode = !_isForegroundNow ? "idle" : _inVehicleNow ? "vehicle" :
                _standaloneActivePlay ? "fallback" : _isLoadingOrMenu ? "paused" : "live";
            string status = $"{Environment.ProcessId}|{mode}|{_ammoId.LockedWeapon}|{_ammoId.Confidence}|{AmmoWeaponIdentifier.ChannelCount(state?.AmmoTable)}|{state?.MonitorReady == true}";
            if (_lastFeedback == status) return;
            try
            {
                _feedbackPath ??= Path.Combine(ResolveLogDir(), "feedback.log");
                File.WriteAllText(_feedbackPath, status);
                _lastFeedback = status;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        static EventRouter _events;
        static VehicleHaptics _vehicleHaptics;
        static WeaponHaptics _weaponHaptics;
        static HackHaptics _hackHaptics;
        static FootstepHaptics _footstepHaptics;
        static TouchGestureRecognizer _touch = new TouchGestureRecognizer();
        static GestureDispatcher _gestures = new GestureDispatcher();
        static GyroAimController _gyro = new GyroAimController();
        static ViGEmPad _vpad;
        static DualSenseMic _mic;
        static ScanBarDetector _scanBar;
        static AudioRouterClient _audioRouter;
        static XInputHapticBridge _xinputHaptics;
        static readonly Stopwatch _appClock = Stopwatch.StartNew();
        static bool _enableVirtualPad;
        static bool _voiceRadioFilter = true;
        static volatile bool _inVehicleNow;
        static volatile bool _isLiveInWorld;
        static volatile bool _isForegroundNow;
        static volatile bool _isLoadingOrMenu;
        static volatile bool _mapOrMenuOpen;
        static volatile bool _standaloneActivePlay;
        static long _lastNativeRumbleMs;
        static long _lastPadInputMs;
        static bool _standaloneNoticePrinted;
        static bool _everSawLiveLua;
        static long _fallbackWaitStartMs;
        static long _mapOpenedAtMs;
        static bool _mapAnchorCaptured;
        static float _mapOpenPosX, _mapOpenPosY;
        static volatile bool _hasHackTargetNow;
        static volatile bool _inHackingModeNow;
        static volatile HackKind _curHackKind = HackKind.Unknown;
        static volatile bool _isWantedNow;
        static long _eavesdropWindowUntilMs;
        static bool _lastR2Armed;
        static long _meleeWindowUntilMs;
        static long _lastMeleeHitMs;
        static long _squareHeldSinceMs;
        static long _lastHackPulseMs;
        static long _lastAutoFireHapticMs;

        // 游戏进程是否在跑（每 2 秒查一次，不用每帧枚举）
        static bool _gameRunning;
        static long _lastGameCheckMs = -5000;
        static bool _idleReleased;

        // 当前扳机深度与转向（输入线程写，主线程读），车辆扳机与方向性漂移/撞击需要它
        static volatile byte _curL2, _curR2;
        static volatile float _curSteerNorm;
        static long _lastSpeakerCfgMs;
        static long _lastModProbeMs;
        static long _lastCfgWatchMs;
        static DateTime _lastCfgWriteUtc = DateTime.MinValue;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint procId);

        /// <summary>
        /// 游戏是不是当前前台窗口。
        /// 只判断进程在不在不够：切到浏览器或者桌面时，游戏还在跑，
        /// 扳机却一直被写着力感，手一碰就顶，很莫名其妙。
        /// </summary>
        static bool IsGameForeground()
        {
            try
            {
                var h = GetForegroundWindow();
                // 独占全屏切换瞬间或非交互桌面下启动时 GetForegroundWindow() 会返回 0，
                // 此时不能永久锁死驱动，回退为检查游戏进程是否存活。
                if (h == IntPtr.Zero) return _gameRunning;
                uint procId;
                GetWindowThreadProcessId(h, out procId);
                if (procId == 0) return _gameRunning;
                var p = Process.GetProcessById((int)procId);
                return p.ProcessName.Equals("watch_dogs", StringComparison.OrdinalIgnoreCase);
            }
            catch { return _gameRunning; }
        }
        static bool IsGameRunning(long now)
        {
            if (now - _lastGameCheckMs > 2000)
            {
                _lastGameCheckMs = now;
                try { _gameRunning = Process.GetProcessesByName("watch_dogs").Length > 0; }
                catch { _gameRunning = false; }
            }
            return _gameRunning;
        }

        static volatile bool _running = true;
        static volatile string _lastWeapon = "Pistols.1911";
        static long _lastTriggerUpdateMs;
        static long _lastFireTimeMs;
        static long _lastFireMs;
        static bool _lastAiming;
        static volatile TriggerProfile _currentProfile = WeaponProfiles.Unarmed;
        static bool _verbose;
        static bool _checkOnly;
        static bool _enableTelemetry;
        static bool _wasPlayable;
        static long _audioRouterMuteUntilMs = 2500;
        static string StatePath;
        static string ConfigPath;

        static string ResolveConfigPath()
        {
            if (!string.IsNullOrEmpty(ConfigPath)) return ConfigPath;
            string local = Path.Combine(AppContext.BaseDirectory, "config.ini");
            if (File.Exists(local)) return local;
            string parent = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "config.ini"));
            if (File.Exists(parent)) return parent;
            return local;
        }

        static string ResolveLogDir()
        {
            string cfgPath = ResolveConfigPath();
            string cfgDir = Path.GetDirectoryName(cfgPath);
            if (!string.IsNullOrEmpty(cfgDir) && Directory.Exists(cfgDir))
                return Path.Combine(cfgDir, "logs");
            return Path.Combine(AppContext.BaseDirectory, "logs");
        }

        [STAThread]
        static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            ParseArgs(args);
            _logTee = EngineLogTee.Install(ResolveLogDir());
            AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
            {
                try { Console.Error.WriteLine($"[FATAL] UnhandledException: {ev.ExceptionObject}"); } catch { }
                try { _logTee?.Flush(); } catch { }
            };

            // 触觉频率扫描：判断执行器对哪个频段响应最好。
            // 这一条是盲区，只能靠人感受，所以做成独立入口。
            if (Array.IndexOf(args, "--haptic-test") >= 0)
            {
                bool excl = Array.IndexOf(args, "--exclusive") >= 0;
                RunHapticTest(excl);
                return;
            }
            if (Array.IndexOf(args, "--led-test") >= 0)
            {
                RunLedTest();
                return;
            }

            // 虚拟手柄：默认自动尝试启用（若已装 ViGEmBus，可在 Steam 里单游戏关掉 Steam Input，
            // 彻底杜绝灯条与扳机被 Steam 覆盖）
            try
            {
                var early = Config.Load(ResolveConfigPath());
                _enableVirtualPad = early.GetBool("General", "VirtualPad", true);
            }
            catch { _enableVirtualPad = true; }
            Banner();

            // 确保纯原版游戏的 data_win64\logs 目录存在，防止 Lua io.open 写 ds5_state.txt 静默失败
            try
            {
                string stateDir = Path.GetDirectoryName(StatePath);
                if (!string.IsNullOrEmpty(stateDir) && Directory.Exists(Path.GetDirectoryName(stateDir)))
                    Directory.CreateDirectory(stateDir);
            }
            catch { }

            _hid = new DualSenseHid();
            if (!_hid.Open())
            {
                Console.WriteLine($"[HID] 打开失败原因：{_hid.LastError}");
                var diags = DualSenseHid.EnumerateSonyHidDiagnostics(testReadWrite: true);
                Console.WriteLine($"[HID] 扫描到 {diags.Count} 个 Sony (VID=0x054C) HID 接口：");
                foreach (var d in diags)
                {
                    Console.WriteLine($"  - PID=0x{d.ProductId:X4} Name='{d.ProductName}' Usage=0x{d.UsagePage:X4}:0x{d.Usage:X4} In={d.InputReportLength} Out={d.OutputReportLength} Match={d.IsMatch} RW={d.CanOpenReadWrite}(err={d.OpenRwError}) | {d.Note}");
                    Console.WriteLine($"    Path={d.Path}");
                }
                Fail($"未找到 DualSense 手柄（{_hid.LastError}）。\n\n"
                   + "请检查：\n"
                   + "  1. 手柄是否用 USB 数据线直连（当前不支持纯蓝牙音频触觉）\n"
                   + "  2. 是否被 DSX / HidHide 占用（关掉它们再试）");
                try { _logTee?.Dispose(); } catch { }
                return;
            }
            Console.WriteLine($"手柄　　：{_hid.ProductName} (PID=0x{_hid.ProductId:X4}, OutLen={_hid.OutputReportLength})");

            // 读取普通 DualSense (0x0CE6) / DualSense Edge (0x0DF2) 出厂 IMU 0x05 标定表
            var imuCal = _hid.ReadImuCalibration();
            _gyro.SetCalibration(imuCal);
            if (imuCal.FirmwarePreCalibrated)
                Console.WriteLine($"体感校准：已识别固件预标定 IMU (Scale={imuCal.GyroYawDegPerLsb:F4}°/s) + 静止自动零偏归零");
            else if (imuCal.FromFactory)
                Console.WriteLine($"体感校准：已加载出厂 IMU 标定表 (Bias={imuCal.GyroPitchBias}/{imuCal.GyroYawBias}/{imuCal.GyroRollBias}, Scale={imuCal.GyroYawDegPerLsb:F5}°/s)");
            else
                Console.WriteLine("体感校准：使用标准 DualSense 标称系数 + 静止自动零偏归零");

            // 虚拟 Xbox 手柄：把 DualSense 翻译成 XInput，游戏不用 Steam Input 也能认
            // 默认关闭——只在游戏既认不出手柄、又不想靠 Steam Input 时才开
            if (_enableVirtualPad)
            {
                _vpad = new ViGEmPad();
                if (_vpad.Start())
                    Console.WriteLine("虚拟手柄：已启用 Xbox 360 控制器（建议在 Steam 对本游戏禁用 Steam 输入，灯条/扳机零冲突）");
                else
                    Console.WriteLine($"虚拟手柄：未启用（{_vpad.Error}；若需彻底摆脱 Steam 覆盖可安装 ViGEmBus）");
            }

            _haptics = new HapticEngine();
            bool audioOk = _haptics.Open();
            if (audioOk)
            {
                // 把扬声器开关和音量下发到手柄，否则 ch2/ch3 没声音
                _haptics.ApplySpeakerConfig(_hid);
            }
            Console.WriteLine(audioOk
                ? "触觉通道：4ch 就绪（扬声器已启用）"
                : $"触觉通道：不可用（{_haptics.LastError}）");

            if (audioOk)
            {
                _audioRouter = new AudioRouterClient();
                if (_audioRouter.Start())
                {
                    _audioRouter.OnAudioChunk = (buf, gain) => _haptics?.PushHiFiVoiceStream(buf, gain);
                    Console.WriteLine("专属喇叭：0 延迟 XAudio2 共享内存路由已就绪（配合 zDS5AudioRouter.asi 可实现电台/来电仅手柄响、电视 0 串音）");
                }
            }

            _lights = new LightbarController(_hid);
            _lights.SetState(LightState.Idle);
            _lights.UpdatePlayerLeds(null, false);

            _mic = new DualSenseMic(_hid, _haptics);
            if (_mic.Open())
            {
                _mic.OnVoiceLureTriggered = () =>
                {
                    // 声控诱饵：向游戏发送诱饵/交互快捷键（可配合游戏内道具栏）
                    _gestures?.Dispatch(TouchGesture.Tap, Environment.TickCount64);
                };
                Console.WriteLine($"麦克风　：{_mic.DeviceName}（Mute 键橙灯同步 + 潜行声控诱饵已就绪）");
            }
            else
            {
                Console.WriteLine($"麦克风　：Mute 键橙灯已就绪（声控采集未开启：{_mic.LastError}；如需吹气诱饵请在 Windows 隐私设置允许桌面应用访问麦克风）");
            }

            _weaponHaptics = new WeaponHaptics(_haptics);
            _vehicleHaptics = new VehicleHaptics(_haptics);
            _hackHaptics = new HackHaptics(_haptics);
            _footstepHaptics = new FootstepHaptics(_haptics) { Verbose = _verbose };
            _scanBar = new ScanBarDetector();
            _xinputHaptics = new XInputHapticBridge(_haptics);

            if (_vpad != null && _vpad.IsActive)
            {
                _vpad.FeedbackReceived += (large, small) =>
                {
                    long nowMs = _appClock.ElapsedMilliseconds;
                    if (large > 0 || small > 0) _lastNativeRumbleMs = nowMs;
                    // 完整模式按 Lua 状态精准门控；独立兜底模式（纯原版未装 NexusTools / Lua 桥未上线）只要游戏在前台且未开地图/暂停，
                    // 直接放行原生 <2ms XInput→HD 音圈震动转译（主菜单本身不发游戏震动，零误震，彻底解决纯原版进游戏无震动！）
                    bool fullPlay = _isLiveInWorld && _isForegroundNow && !_isLoadingOrMenu;
                    bool fallbackPlay = !_isLiveInWorld && _isForegroundNow && !_mapOrMenuOpen;
                    bool playableNow = fullPlay || fallbackPlay;
                    bool meleeWin = nowMs < _meleeWindowUntilMs;
                    bool firedRec = (nowMs - _lastFireTimeMs) < 260;
                    float spd = _vehicleHaptics?.CurrentSpeed ?? 0f;
                    _xinputHaptics?.OnFeedback(
                        large, small, nowMs, playableNow, _inVehicleNow, meleeWin, firedRec,
                        _curSteerNorm, spd,
                        t => _vehicleHaptics?.MarkExternalImpact(t),
                        t => _vehicleHaptics?.MarkExternalBump(t));
                };
            }

            // ── 判断模式 ──
            _mode = DetectMode();
            Console.WriteLine($"运行模式：{(_mode == Mode.WithMod ? "完整模式（游戏 Lua 插件已连接）" : "独立模式（不需要 mod）")}");

            // ── 音频回环：两种模式都需要 ──
            // 独立模式靠它推断武器和开火，完整模式靠它做基础触觉。
            // 之前只在独立模式开，导致完整模式下完全没有音频驱动的震动。
            _audio = new AudioLoopback();
            bool audioOpen = _audio.Open();
            if (audioOpen)
            {
                Console.WriteLine($"音频监听：{_audio.DeviceName}  {_audio.SampleRate}Hz");
                _audioHaptics = new AudioHaptics(_haptics, _audio);
                _audio.OnVoiceAudio = (buf, gain) => _haptics?.StreamVoiceToSpeaker(buf, gain);
                _audio.OnFastImpact = (bassSpike, crunchSpike, trans, leftE, rightE) =>
                {
                    long nowMs = _appClock.ElapsedMilliseconds;
                    bool fullPlay = _isLiveInWorld && _isForegroundNow && !_isLoadingOrMenu;
                    bool fallbackPlay = _standaloneActivePlay && (nowMs - _lastNativeRumbleMs < 25000 || nowMs - _lastFireTimeMs < 25000);
                    if (!fullPlay && !fallbackPlay) return;
                    // 刚开枪 260ms 内，绝不把枪声当成撞车或落地
                    if (nowMs - _lastFireTimeMs < 260) return;

                    if (_inVehicleNow && _vehicleHaptics != null)
                    {
                        float panL = 0.65f + 0.35f * leftE;
                        float panR = 0.65f + 0.35f * rightE;
                        // 实测 CSV 标定的 3 档零延迟车内声学触觉：重撞车 / 轻撞电线杆垃圾桶 / 过减速带马路牙子
                        bool heavyThudCrash = (bassSpike >= 5.80f && crunchSpike >= 2.60f && trans >= 0.55f);
                        bool metalHitCrash  = (crunchSpike >= 4.80f && bassSpike >= 1.50f);
                        if (heavyThudCrash || metalHitCrash)
                        {
                            float sev = Math.Min(1.0f, Math.Max((bassSpike - 3.8f) / 4.2f, (crunchSpike - 3.2f) / 3.5f));
                            bool fired = _vehicleHaptics.TryTriggerAudioCrash(nowMs, sev, panL, panR);
                            TelemetryRecorder.RecordAudioSpike(_vehicleHaptics.CurrentSpeed, bassSpike, crunchSpike, trans, fired ? "CRASH_AUDIO" : "CRASH_SKIP");
                        }
                        else if (crunchSpike >= 3.05f && bassSpike >= 1.20f)
                        {
                            // 撞飞电线杆 / 垃圾桶 / 消防栓 / 邮筒：不掉车血不掉速的轻小物体脆裂敲击！
                            float sev = Math.Min(0.90f, (crunchSpike - 2.4f) / 2.6f);
                            bool fired = _vehicleHaptics.TryTriggerAudioPropHit(nowMs, sev, panL, panR);
                            TelemetryRecorder.RecordAudioSpike(_vehicleHaptics.CurrentSpeed, bassSpike, crunchSpike, trans, fired ? "PROP_HIT" : "PROP_SKIP");
                        }
                        else if (bassSpike >= 3.15f && trans >= 0.42f && crunchSpike >= 1.15f)
                        {
                            // 过减速带 / 上下马路牙子橡胶轮胎低频闷响（覆盖轿车与 V8 肌肉车，带节拍鼓点防误触！）
                            float sev = Math.Min(0.92f, Math.Max((bassSpike - 2.6f) / 3.5f, trans * 0.65f));
                            bool fired = _vehicleHaptics.TryTriggerAudioBump(nowMs, sev);
                            TelemetryRecorder.RecordAudioSpike(_vehicleHaptics.CurrentSpeed, bassSpike, crunchSpike, trans, fired ? "BUMP_AUDIO" : "BUMP_SKIP");
                        }
                        else if (_enableTelemetry && (bassSpike >= 2.15f || crunchSpike >= 1.80f))
                        {
                            TelemetryRecorder.RecordAudioSpike(_vehicleHaptics.CurrentSpeed, bassSpike, crunchSpike, trans, "AUDIO_SPIKE");
                        }
                    }
                    else if (!_inVehicleNow && _footstepHaptics != null && _footstepHaptics.IsAirborne)
                    {
                        // 高处跳落瞬间捕获落地声响 → <15ms 零延迟着地冲击！
                        if (bassSpike >= 2.10f || trans >= 0.26f)
                        {
                            float sev = Math.Min(1.0f, Math.Max((bassSpike - 1.65f) / 2.5f, trans));
                            _footstepHaptics.TryTriggerAudioLanding(nowMs, sev);
                        }
                    }
                };
            }
            else
            {
                Console.WriteLine($"音频监听：失败（{_audio.LastError}）");
            }

            if (_mode == Mode.Standalone)
            {
                if (audioOpen)
                {
                    _context = new ContextInference(_audio);
                }
                else
                {
                    Console.WriteLine("　　　　　没有音频监听，触觉只能用固定手感。");
                }
                _inference = new TriggerInference();
            }
            else
            {
                _bridge = new GameStateBridge(StatePath);
                _events = new EventRouter(_haptics, _lights, _vehicleHaptics, _weaponHaptics, _hackHaptics, _footstepHaptics);
                Console.WriteLine($"状态源　：已连接");
                Console.WriteLine($"武器原型：{WeaponProfiles.Count} 档");
            }

            // 加载 config.ini
            LoadConfig();

            if (!_checkOnly && _enableTelemetry)
            {
                TelemetryRecorder.Start();
            }

            if (_checkOnly)
            {
                Console.WriteLine(new string('-', 58));
                Console.WriteLine("自检完成，所有已连接硬件与子系统均已初始化完毕。");
                Console.Out.Flush();
                Shutdown();
                return;
            }

            Console.WriteLine(new string('-', 58));
            Console.WriteLine("运行中。关闭窗口或 Ctrl+C 退出。");
            Console.WriteLine();

            _haptics.PlayEvent(SpeakerEvent.FocusEnter, 0.7f);
            Thread.Sleep(120);

            var inputThread = new Thread(InputLoop) { IsBackground = true, Name = "hid-input", Priority = ThreadPriority.AboveNormal };
            inputThread.Start();

            long lastLog = 0;

            while (_running)
            {
                long now = _appClock.ElapsedMilliseconds;

                if (_mode == Mode.WithMod) TickWithMod(now);
                else TickStandalone(now);
                PublishFeedback(now);

                // 每 500ms 重新声明一次音频输出路径。
                // 手柄的音频路径是写在输出报告里的，而灯条和扳机的报告不带这个字节，
                // 手柄会一路退回默认的耳机路径，触觉通道随之断开。
                // PadForge 的文档明确说默认路径就是耳机。
                if (now - _lastSpeakerCfgMs > 500)
                {
                    _lastSpeakerCfgMs = now;
                    try { _haptics.ApplySpeakerConfig(_hid); } catch { }
                }

                // 每 600ms 轻量检查 config.ini 修改时间：界面改完参数（如陀螺仪灵敏度/模式）免重启驱动即刻生效
                if (now - _lastCfgWatchMs > 600)
                {
                    _lastCfgWatchMs = now;
                    TryHotReloadConfig();
                }

                if (_verbose && now - lastLog > 1000)
                {
                    lastLog = now;
                    LogStatus(now);
                }

                // 5ms 高频主循环：大幅压缩 Lua 坐标/减速带/坠落状态读取延迟，CPU 占用仍极低
                Thread.Sleep(5);
            }

            Shutdown();
        }

        // ── 完整模式 ──────────────────────────────────
        static void TickWithMod(long now)
        {
            var state = _bridge.Poll();
            // NexusTools script:OnUpdate 实测约 6.6Hz（150-300ms 一刷），保留 2200ms 稳健防抖窗口，彻底杜绝开车时 R2 忽有力忽没力！
            bool live = !state.IsStale(now, 2200);
            IsGameRunning(now);
            bool fg = IsGameForeground();
            if (!_gameRunning)
            {
                _everSawLiveLua = false;
                _standaloneNoticePrinted = false;
                _fallbackWaitStartMs = 0;
            }
            else if (live)
            {
                if (!_everSawLiveLua || _standaloneNoticePrinted)
                {
                    Console.WriteLine("状态源　：Lua 状态桥已上线，当前运行于完整模式！");
                }
                _everSawLiveLua = true;
                _standaloneNoticePrinted = false;
                _fallbackWaitStartMs = 0;
            }

            // 地图/菜单自愈：按下地图键后先给 800ms 过渡宽限期（避开高速开车切地图的滑行动画），
            // 等画面彻底定住后锁下静止锚点，只有后续真实移动超过 2.5 米才自动退出地图态！
            if (_mapOrMenuOpen && live && state.HasPos)
            {
                if (now - _mapOpenedAtMs >= 800)
                {
                    if (!_mapAnchorCaptured)
                    {
                        _mapOpenPosX = state.PosX;
                        _mapOpenPosY = state.PosY;
                        _mapAnchorCaptured = true;
                    }
                    else
                    {
                        float mdx = state.PosX - _mapOpenPosX;
                        float mdy = state.PosY - _mapOpenPosY;
                        if ((mdx * mdx + mdy * mdy) > 6.25f)
                            _mapOrMenuOpen = false;
                    }
                }
            }
            if (!fg || (live && (state.IsLoading || state.IsDead))) _mapOrMenuOpen = false;

            bool playable = live && fg && !state.IsLoading && !state.IsDead && !_mapOrMenuOpen;
            if (playable && !_wasPlayable)
            {
                // 切窗口/取消暂停/退出地图恢复游戏：立即重置音频底噪基线、清空喇叭旧帧并开启静默热身，彻底消灭恢复后乱震与喇叭乱响！
                _audio?.ResetAdaptiveBaseline(1600);
                _vehicleHaptics?.NotifyResume(now);
                _audioRouter?.Flush();
                _audioRouterMuteUntilMs = Math.Max(_audioRouterMuteUntilMs, now + 1800);
            }
            _wasPlayable = playable;

            _isLiveInWorld = live;
            _isForegroundNow = fg;
            _isLoadingOrMenu = !live || state.IsLoading || state.IsDead || state.WheelOpen || _mapOrMenuOpen;
            _inVehicleNow = live && state.InVehicle;
            _allowPrediction = live ? playable && !state.InVehicle && !state.MonitorReady && !state.WheelOpen
                                    : fg && !_mapOrMenuOpen;
            string prediction = Interlocked.Exchange(ref _pendingPrediction, null);
            if (_allowPrediction) _ammoId.Predict(prediction, now);
            if (!live || state.IsLoading || state.IsDead || state.InVehicle) _ammoId.ResetSamples();
            // 关键修复：只有准星指向真正的可黑设施/人物才算黑客目标（不再把普通墙壁地面算成黑客目标拦住换弹！）
            var hk = live ? HackHaptics.Classify(state.HackTarget) : HackKind.Unknown;
            _curHackKind = hk;
            _hasHackTargetNow = hk != HackKind.Unknown;
            _inHackingModeNow = live && state.InHackingMode;
            _isWantedNow = live && state.FelonyLevel >= 1;

            // 屏幕左下角 ctOS 黄色扫描条实时探测（零注入、0 token、仅未通缉且在前台时每 120ms 采样 <0.15ms）
            if (playable && state.FelonyLevel == 0 && !state.WheelOpen && _scanBar != null)
            {
                _scanBar.Poll(now);
                if (_scanBar.IsScanning && !state.IsScanning)
                {
                    state.IsScanning = true;
                    state.ScanProgress = _scanBar.Progress;
                }
            }
            else
            {
                _scanBar?.Reset();
            }

            // 灯带：通缉/真实 ctOS 扫描条 0%→100% 优先（不再把普通开枪误算成扫描条）
            var lightState = live ? LightbarController.Derive(state) : LightState.Idle;
            _lights.SetState(lightState);
            _lights.UpdatePlayerLeds(state, live);
            _lights.Tick();

            // 专属手柄喇叭音频路由：
            //   · 若游戏内 zDS5AudioRouter.asi 已上线：直接把 5.1 中的 FC（中置）从电视抽干 0 延迟送手柄喇叭（完全无回声、电视 0 串音！）
            //     - mode=1（通缉警用电台 / 按 □ 窃听路人）：100% 独占手柄喇叭
            //     - mode=2（平时自动电话窄带 EQ 识别）：来电自动独占手柄喇叭，非电话走电视
            //   · 若未加载 .asi：彻底关闭易产生半秒回声的 WASAPI 镜像，只保留零延迟合成提示音
            bool eavesdropActive = playable && now < _eavesdropWindowUntilMs;
            if (_audioRouter != null)
            {
                uint routerMode = 0u;
                if (playable && _voiceRadioFilter && !state.WheelOpen && now >= _audioRouterMuteUntilMs)
                {
                    routerMode = (state.FelonyLevel >= 1 || eavesdropActive) ? 1u : 2u;
                }
                _audioRouter.SetRouteMode(routerMode);
            }

            if (_audio != null)
            {
                bool useFallbackLoopback = (_audioRouter == null || !_audioRouter.IsAsiConnected);
                bool centerVoiceActive = useFallbackLoopback && playable && _voiceRadioFilter && (state.FelonyLevel >= 1 || eavesdropActive);
                _audio.VoicePassthroughEnabled = centerVoiceActive;
                _audio.PoliceRadioBoost = centerVoiceActive;
                _audio.AutoPhoneVoiceDetect = false;
            }

            _mic?.Tick(playable && !state.InVehicle);

            if (playable)
            {
                _events.Update(state, now, _curR2, _curL2, _curSteerNorm);
            }
            else
            {
                _vehicleHaptics.Reset();
                _footstepHaptics.Reset();
            }

            // 音频爆炸探测全时在线；但驾车、步行跑动（防整合包 Loud Footsteps 叠出转子马达感）与刚开枪 280ms 内压制通用低频音频震动
            if (playable && _audioHaptics != null)
            {
                bool onFootMoving = !state.InVehicle && _footstepHaptics != null && _footstepHaptics.CurrentSpeed > 0.75f;
                _audioHaptics.InVehicle = state.InVehicle;
                _audioHaptics.SuppressGeneralTransient = state.InVehicle || onFootMoving || (now - _lastFireTimeMs < 280);
                _audioHaptics.Update(now);
            }

            // ── 近战 / 扑倒 / 处决兜底：原生 <2ms XInput 物理反馈接通后由 XInputHapticBridge 100% 精确负责，
            // 彻底杜绝“跑步按 ○ 贴掩体/翻墙时移速骤降或响亮脚步声误触发乱震”！──
            bool hasNativeRumble = _xinputHaptics != null && _xinputHaptics.HasReceivedGameFeedback;
            if (!hasNativeRumble && playable && !state.InVehicle && now < _meleeWindowUntilMs)
            {
                bool audioImpact = _audio != null
                                   && (_audio.BassSpikeRatio > 3.2f && _audio.CrunchSpikeRatio > 2.8f)
                                   && now - _lastMeleeHitMs > 240;
                if (audioImpact)
                {
                    _lastMeleeHitMs = now;
                    float hitAmp = Math.Min(1.0f, 0.72f + _audio.TransientStrength * 0.45f);
                    _haptics.VibrateSweep(hitAmp * 0.95f, hitAmp, 115, 112f, 32f, 0.32f);
                    _haptics.Vibrate(hitAmp * 0.55f, hitAmp * 0.65f, 32, 270f);
                }
            }

            // ── 任何非游玩状态（进游戏前、加载中、主菜单、切后台、打开轮盘）：
            // 若游戏正在前台运行但 Lua 状态桥未上线（例如原版未安装 NexusTools，或仅有过期旧状态文件），
            // 自动启用独立兜底模式，确保原生震动、基础举枪扳机与音频爆发触觉始终在线！──
            if (!live && fg && !_mapOrMenuOpen)
            {
                _standaloneActivePlay = true;
                RunStandaloneFallbackTick(now);
                return;
            }
            _standaloneActivePlay = false;

            if (!playable || state.WheelOpen)
            {
                if (!_idleReleased)
                {
                    _hid.SetBothTriggers(TriggerEffect.Off(), TriggerEffect.Off());
                    _idleReleased = true;
                }
                return;
            }
            _idleReleased = false;

            // ── 载具模式：全程均匀轻阻 L2/R2 扳机（半程以上变频微震由手柄本体音圈 VehicleHaptics 独立负责）──
            VehicleTriggers.UpdateGear(state.InVehicle, state.Speed, _curR2, _curL2);
            if (state.InVehicle)
            {
                if (now - _lastTriggerUpdateMs > 24)
                {
                    _lastTriggerUpdateMs = now;
                    var vp = VehicleTriggers.For(state.VehicleName);
                    var throttle = VehicleTriggers.Throttle(vp, state.Speed, _curR2);
                    var brake = VehicleTriggers.Brake(vp, _curL2, state.Speed);
                    _hid.SetBothTriggers(throttle, brake);

                    if (_verbose) Console.WriteLine($"  车辆 → {vp.Name}  速度={state.Speed:F1}km/h 倒挡={(VehicleTriggers.IsReversing ? "是" : "否")} 车={state.VehicleName}");
                }
                return;
            }

            // ── 步行射击模式：轮盘槽位零延迟锁定 + 6 类实弹校准 ──
            _ammoId.UpdateWheelPos(state.WheelPos, now);
            _ammoId.Update(state.AmmoTable, now, now - Interlocked.Read(ref _lastR2Input) < 3000);
            string weaponName = _ammoId.LockedWeapon;

            // 关键优化：看门狗1 平时按住 R2 是冲刺跑步！
            // 手指一搭上 L2（>= 8）或状态上报 aiming=1 时立刻武装 R2 枪械扳机，
            // 松开 L2 跑步时 R2 强制全松开，彻底兼顾“跑步零顶手”与“快枪/瞬狙 0 滞后击发墙”！
            bool r2Armed = (_curL2 >= 8) || state.IsAiming;
            bool weaponChanged = (weaponName != _lastWeapon);
            bool armChanged = (r2Armed != _lastR2Armed);

            if (weaponChanged || armChanged || now - _lastTriggerUpdateMs > 60)
            {
                _lastWeapon = weaponName;
                _lastAiming = state.IsAiming;
                _lastR2Armed = r2Armed;

                var prof = WeaponProfiles.For(weaponName);
                _currentProfile = prof;

                // L2 随时待命按武器重量分层（手枪轻、AK47 沉稳）；R2 在举枪瞬间激活，跑步时完全零阻力！
                var r2Effect = r2Armed ? prof.Build() : TriggerEffect.Off();
                var l2Effect = AimTrigger.BuildForWeapon(prof, true);
                _hid.SetBothTriggers(r2Effect, l2Effect);
                _lastTriggerUpdateMs = now;

                if (_verbose && weaponChanged && prof.Archetype != WeaponArchetype.Unarmed)
                {
                    string src = _ammoId.Confidence switch { 1 => "轮盘预测", 3 => "轮盘监听", 5 => "弹药识别", _ => "默认" };
                    Console.WriteLine($"  武器 → {prof.Name} [{src}]  L2举枪={prof.AimForce}  R2=" +
                        (prof.FullAuto ? $"连发 {prof.BuzzFreq}Hz/{prof.FireIntervalMs}ms" : $"扳机墙 {prof.TakeUp}-{prof.Break} 力={prof.Force}"));
                }
            }
        }

        // ── 独立模式（无 mod，持续自动探测 Lua 桥热上线） ────────────────────────
        static void TickStandalone(long now)
        {
            // 每 1 秒探测一次 ds5_state.txt：允许玩家先开本程序再启动游戏，自动热切到完整模式
            if (!_forceStandalone && now - _lastModProbeMs > 1000)
            {
                _lastModProbeMs = now;
                try
                {
                    if (File.Exists(StatePath))
                    {
                        var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(StatePath);
                        if (age.TotalSeconds < 5)
                        {
                            _bridge = new GameStateBridge(StatePath);
                            _events = new EventRouter(_haptics, _lights, _vehicleHaptics, _weaponHaptics, _hackHaptics, _footstepHaptics);
                            _mode = Mode.WithMod;
                            Console.WriteLine("状态源　：检测到游戏 Lua 插件已上线，自动切换为完整模式！");
                            return;
                        }
                    }
                }
                catch { }
            }

            // 独立模式同样维护游戏前台状态，确保不装任何 Lua 插件的纯原版玩家也能使用基础 HD 震动、举枪扳机与体感射击
            IsGameRunning(now);
            if (!_gameRunning)
            {
                _everSawLiveLua = false;
                _standaloneNoticePrinted = false;
                _fallbackWaitStartMs = 0;
            }
            bool fg = _gameRunning && IsGameForeground();
            _isForegroundNow = fg;
            _inVehicleNow = false;
            if (!fg) _mapOrMenuOpen = false;

            _isLiveInWorld = false;
            _isLoadingOrMenu = !fg || _mapOrMenuOpen;
            _standaloneActivePlay = fg && !_mapOrMenuOpen;
            _allowPrediction = _standaloneActivePlay;
            string prediction = Interlocked.Exchange(ref _pendingPrediction, null);
            if (_allowPrediction) _ammoId.Predict(prediction, now);

            _lights.SetState(LightState.Idle);
            _lights.UpdatePlayerLeds(null, false);
            _lights.Tick();

            if (_standaloneActivePlay)
            {
                RunStandaloneFallbackTick(now);
            }
            else if (!_idleReleased)
            {
                _hid.SetBothTriggers(TriggerEffect.Off(), TriggerEffect.Off());
                _idleReleased = true;
            }
        }

        /// <summary>
        /// 独立兜底模式（纯原版未装 NexusTools 或 Lua 状态桥尚未上线时）：
        ///   1. 平时保持双扳机 0 阻力（主菜单/跑步绝不顶手）；
        ///   2. 一旦按住 L2 举枪即激活温和举枪阻尼 + 通用 R2 扳机墙，扣下 R2 触发清脆击发 HD 冲击；
        ///   3. 原生 XInput 震动已在 FeedbackReceived 回调里 <2ms 全量转译为 HD 音圈波形；
        ///   4. 仅在近期检测到游戏震动或举枪/操作活动后才放行音频爆发触觉，避免主菜单音乐误震。
        /// </summary>
        static void RunStandaloneFallbackTick(long now)
        {
            if (_fallbackWaitStartMs == 0) _fallbackWaitStartMs = now;

            // 仅在本次游戏会话从未见过 Lua 状态桥，且（前台等待已超 25 秒避开主菜单/读条，或已收到真实游戏震动/开枪）时才打印兜底提示，
            // 彻底避免装了 NexusTools 的玩家在主菜单/读条的头 15 秒看到误导性的“兜底模式”日志！
            bool waitedPastMenu = (now - _fallbackWaitStartMs) >= 25000;
            bool realInGameFallback = (_lastNativeRumbleMs > _fallbackWaitStartMs) || (_lastFireTimeMs > _fallbackWaitStartMs);
            if (!_standaloneNoticePrinted && !_everSawLiveLua && (waitedPastMenu || realInGameFallback))
            {
                _standaloneNoticePrinted = true;
                Console.WriteLine("兜底模式：游戏已在前台运行，但尚未检测到 Lua 状态桥（纯原版需安装 NexusTools 才会加载 ds5_bridge）。");
                Console.WriteLine("　　　　　已自动启用原生 <2ms HD 音圈震动转译、基础举枪扳机与音频爆发触觉，一旦 Lua 上线将自动无感热切至完整模式。");
            }

            // 音频爆发触觉仅在确认玩家近期有游戏震动或举枪开火活动时放行，避免主菜单背景音乐乱震
            bool activeGameplayHint = (now - _lastNativeRumbleMs < 25000) || (now - _lastFireTimeMs < 25000);
            if (activeGameplayHint && _audioHaptics != null)
            {
                _audioHaptics.InVehicle = false;
                _audioHaptics.SuppressGeneralTransient = (now - _lastFireTimeMs < 280);
                _audioHaptics.Update(now);
            }

            // 兜底举枪扳机：未按 L2 时彻底 0 阻力（主菜单/跑步绝不顶手）；轻搭 L2 即 0 滞后武装清晰击发墙
            bool r2Armed = _curL2 >= 8;
            if (_lastWeapon != _ammoId.LockedWeapon || r2Armed != _lastR2Armed || now - _lastTriggerUpdateMs > 60)
            {
                _lastR2Armed = r2Armed;
                _lastTriggerUpdateMs = now;
                _lastWeapon = _ammoId.LockedWeapon;
                var fallbackProf = WeaponProfiles.For(_lastWeapon);
                _currentProfile = fallbackProf;
                if (r2Armed)
                {
                    var r2Effect = fallbackProf.Build();
                    var l2Effect = AimTrigger.BuildForWeapon(fallbackProf, true);
                    _hid.SetBothTriggers(r2Effect, l2Effect);
                    _idleReleased = false;
                }
                else if (!_idleReleased)
                {
                    _hid.SetBothTriggers(TriggerEffect.Off(), TriggerEffect.Off());
                    _idleReleased = true;
                }
            }
        }

        static void ApplyWeaponProfile(TriggerProfile profile, bool aiming)
        {
            var fireEffect = profile.Build();
            var aimEffect = AimTrigger.BuildForWeapon(profile, aiming);
            _hid.SetBothTriggers(fireEffect, aimEffect);
        }

        static Mode DetectMode()
        {
            if (_forceStandalone) return Mode.Standalone;

            try
            {
                if (!File.Exists(StatePath)) return Mode.Standalone;

                // 文件在 10 秒内被更新过 → 认为是活的
                var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(StatePath);
                if (age.TotalSeconds < 10) return Mode.WithMod;

                // 文件存在但过期：可能游戏没开，仍按完整模式启动，等它活过来
                return Mode.WithMod;
            }
            catch { return Mode.Standalone; }
        }

        static void LogStatus(long now)
        {
            if (_mode == Mode.WithMod)
            {
                var s = _bridge.Current;
                Console.WriteLine($"[{now / 1000.0,5:F0}s] 车={Pad(s.VehicleName),-14} 速={s.Speed,4:F2} 灯={_lights.State} play={(_isForegroundNow && _isLiveInWorld && !_mapOrMenuOpen ? 1 : 0)} fg={(_isForegroundNow ? 1 : 0)} map={(_mapOrMenuOpen ? 1 : 0)}");
            }
            else
            {
                string infer = _inference?.Describe() ?? "-";
                float bass = _audio?.BassEnergy ?? 0f;
                float trans = _audio?.TransientStrength ?? 0f;
                Console.WriteLine($"[{now / 1000.0,5:F0}s] 推枪={infer,-18} 低频={bass,4:F2} 瞬态={trans,4:F2} 灯={_lights.State}");
            }
        }

        static string Pad(string s) => string.IsNullOrEmpty(s) ? "-" : s;

        // ── 输入线程 ──────────────────────────────────
        static void InputLoop()
        {
            var wheel = new WheelPrediction();
            var buf = new byte[64];
            int lastR2 = 0, lastL2 = 0;
            bool lastCircle = false, lastSquare = false, lastR1 = false;
            bool lastMapBtn = false, lastOptions = false;

            while (_running)
            {
                if (!_hid.ReadInput(buf, out int len)) { Thread.Sleep(100); continue; }
                if (len < 39 || buf[0] != 0x01) continue;

                var input = DualSenseInput.Parse(buf, len);
                long now = _appClock.ElapsedMilliseconds;

                _curL2 = input.L2;
                _curR2 = input.R2;
                _curSteerNorm = (input.LeftStickX - 128f) / 127f;

                // 体感射击瞄准（默认关闭，可选）：
                //   · 有 Lua 插件（原版 / Mod 版）：进世界且游戏在前台、非地图/暂停/读条时才启用；
                //   · 独立兜底模式（纯原版未装 NexusTools / Lua 桥未上线）：游戏在前台且未开地图/暂停时启用。
                bool gyroActivePlay = _isLiveInWorld
                    ? (_isForegroundNow && !_isLoadingOrMenu)
                    : _standaloneActivePlay;

                float rsxNorm = (input.RightStickX - 128f) / 127f;
                float rsyNorm = (input.RightStickY - 128f) / 127f;
                float rawRightStickMag = (float)Math.Sqrt(rsxNorm * rsxNorm + rsyNorm * rsyNorm);

                bool canHijack = _vpad != null && _vpad.IsActive;
                _gyro.Process(
                    in input,
                    now,
                    gyroActivePlay,
                    _inVehicleNow,
                    rawRightStickMag,
                    canHijack,
                    out float gyroStickX,
                    out float gyroStickY);

                // 转发给虚拟 Xbox 手柄（带可选体感右摇杆抗死区叠加；原生鼠标模式举枪时静默 L2/R2 改由 RMB/LMB 接管，彻底零卡顿）
                _vpad?.Update(input, gyroStickX, gyroStickY, mouseHijackingTriggers: _gyro.IsMouseHijackingTriggers);

                // 同步 Mute 按钮与橙色静音灯
                _mic?.UpdateMuteButton(input.Mute);

                // 地图 / 暂停菜单按键边沿追踪：
                //   · 触摸板【左半边】按压（X < 960）或 Create = 打开大地图 → 0ms 立刻松开双扳机！
                //   · 触摸板【右半边】按压（X >= 960）= 打开艾登智能手机 → 不切地图态，开车/步行保持操控！
                bool padRightHalf = (input.Touch1.Active && input.Touch1.X >= 960)
                                 || (!input.Touch1.Active && input.Touch2.Active && input.Touch2.X >= 960);
                bool leftPadMapClick = input.TouchpadClick && !padRightHalf;
                bool mapBtnNow = leftPadMapClick || input.Create;

                // 物理按下触摸板时立刻重置滑动追踪，防止按压抬手时误判成点击或滑动
                if (input.TouchpadClick) _touch.Reset();

                bool mapTriggerAllowed = _isForegroundNow;
                if (mapTriggerAllowed)
                {
                    if ((mapBtnNow && !lastMapBtn) || (input.Options && !lastOptions))
                    {
                        _mapOrMenuOpen = !_mapOrMenuOpen;
                        if (_mapOrMenuOpen)
                        {
                            _mapOpenedAtMs = now;
                            _mapAnchorCaptured = false;
                            // 立刻在输入线程原地松开双扳机，0ms 消除地图界面的油门/刹车阻力
                            _hid.SetBothTriggers(TriggerEffect.Off(), TriggerEffect.Off(), force: true);
                        }
                    }
                    else if (_mapOrMenuOpen && input.Circle && !lastCircle)
                    {
                        _mapOrMenuOpen = false;
                    }
                }
                string predicted = wheel.Sample(input, _allowPrediction && !_mapOrMenuOpen, now);
                if (predicted != null) Interlocked.Exchange(ref _pendingPrediction, predicted);
                if (input.R2 >= 24 && _isForegroundNow && !_mapOrMenuOpen && !_inVehicleNow)
                    Interlocked.Exchange(ref _lastR2Input, now);
                lastMapBtn = mapBtnNow;
                lastOptions = input.Options;

                // 以下游戏动作与触控板映射在“完整模式进入世界”或“独立兜底模式游戏前台”时均生效
                bool activePlay = (_isLiveInWorld && _isForegroundNow && !_isLoadingOrMenu) || _standaloneActivePlay;

                if (input.L2 > 20 || input.R2 > 20 || input.Cross || input.Circle || input.Square || input.Triangle)
                    _lastPadInputMs = now;

                var touch = input.Touch1.Active ? input.Touch1 : input.Touch2;
                var g = input.TouchpadClick ? TouchGesture.None : _touch.Update(touch, now);
                if (activePlay && g != TouchGesture.None) OnGesture(g);

                if (activePlay)
                {
                    // ── 0. 600Hz 0ms 瞬时 R2 武装边沿：手指刚碰 L2 (>= 8) 立刻在输入线程把当前武器 R2 效果写进手柄，
                    // 彻底杜绝快枪 / L2+R2 同步按下时手指已越过 TakeUp 导致跳过扳机墙！──
                    if (!_inVehicleNow && _currentProfile != null && _currentProfile.Archetype != WeaponArchetype.Unarmed)
                    {
                        if (lastL2 < 8 && input.L2 >= 8)
                        {
                            _hid.SetBothTriggers(_currentProfile.Build(), AimTrigger.BuildForWeapon(_currentProfile, true));
                        }
                        else if (lastL2 >= 8 && input.L2 < 8)
                        {
                            _hid.SetBothTriggers(TriggerEffect.Off(), AimTrigger.BuildForWeapon(_currentProfile, true));
                        }
                    }

                    // ── 1. R2 射击：仅举枪瞄准（L2 >= 18）时视为开火，平时按住 R2 跑步绝不误触开枪震动！──
                    bool isAimingNow = input.L2 >= 18;
                    if (!_inVehicleNow && isAimingNow && _currentProfile != null && _currentProfile.Archetype != WeaponArchetype.Unarmed)
                    {
                        int breakThr = Math.Max(95, _currentProfile.Break + 6);
                        bool crossed = (lastR2 < breakThr && input.R2 >= breakThr);

                        if (crossed)
                        {
                            _lastFireTimeMs = now;
                            _lastFireMs = now;
                            _lastAutoFireHapticMs = now;
                            if (_events != null) _events.OnFire(_lastWeapon, input.R2, now);
                            else _weaponHaptics?.Fire(_lastWeapon, input.R2, now);
                        }
                        else if (_currentProfile.FullAuto && input.R2 >= breakThr)
                        {
                            int interval = Math.Max(65, _currentProfile.FireIntervalMs);
                            if (now - _lastAutoFireHapticMs >= interval)
                            {
                                _lastAutoFireHapticMs = now;
                                _lastFireTimeMs = now;
                                if (_events != null) _events.OnFire(_lastWeapon, input.R2, now);
                                else _weaponHaptics?.Fire(_lastWeapon, input.R2, now);
                            }
                        }
                    }

                    // ── 2. L2 举枪到位微震（手枪轻巧，步枪/重枪更有分量）──
                    if (!_inVehicleNow && lastL2 < 140 && input.L2 >= 140)
                    {
                        float weight = _currentProfile != null ? Math.Min(1f, _currentProfile.AimForce / 140f) : 0.5f;
                        _haptics.VibrateSweep(0.24f * weight, 0.30f * weight, 42, 160f, 88f, 0.18f);
                    }

                    // ── 3. ○ 键：开启真实扑倒/近战连击检测窗（2.2 秒覆盖完整甩棍连击与处决动画；挥空不震！）──
                    if (!_inVehicleNow && input.Circle && !lastCircle)
                    {
                        _meleeWindowUntilMs = now + 2200;
                    }

                    // ── 4. □ 键：精准区分「举枪/刚开枪后装弹」与「黑入设施/路人手机/红绿灯」──
                    if (input.Square && !lastSquare)
                    {
                        bool likelyReload = !_inVehicleNow && !_hasHackTargetNow && !_inHackingModeNow
                                            && ((now - _lastFireTimeMs) < 12000 || input.L2 >= 24);
                        if (likelyReload)
                        {
                            _squareHeldSinceMs = 0;
                            _events?.OnReload(_lastWeapon);
                            _haptics.PlayEvent(SpeakerEvent.WeaponSwap, 0.90f);
                        }
                        else
                        {
                            // 步行/车内按 □ 黑入（兼容普通视角屏幕边缘蓝线未居中对准准星的场景）：0ms 播放 ctOS 光纤数据包注入音！
                            _squareHeldSinceMs = now;
                            _lastHackPulseMs = now;
                            _haptics.Impulse(0.32f, 0.48f, 22, 240f, 0.80f);
                            _haptics.PlayEvent(SpeakerEvent.HackStart, 1.0f);
                            if (_audioHaptics != null) _audioHaptics.BoostedExplosionWindowUntilMs = now + 4000;
                            if (_curHackKind == HackKind.Human || _curHackKind == HackKind.Camera || _curHackKind == HackKind.Signal)
                            {
                                _eavesdropWindowUntilMs = now + 24000;
                                if (_verbose) Console.WriteLine("  手机窃听 → 已开启 24 秒手柄喇叭中置通话通道");
                            }
                        }
                    }
                    else if (input.Square && _squareHeldSinceMs > 0)
                    {
                        long held = now - _squareHeldSinceMs;
                        if (held > 140 && held < 2600 && now - _lastHackPulseMs >= 135)
                        {
                            _lastHackPulseMs = now;
                            float prog = Math.Min(1f, held / 950f);
                            float amp = 0.22f + 0.30f * prog;
                            _haptics.Impulse(amp * 0.75f, amp, 22, 250f + 140f * prog, 0.82f);
                            _haptics.PlayEvent(SpeakerEvent.HackTick, 0.72f + 0.28f * prog);
                        }
                    }
                    else if (!input.Square && lastSquare && _squareHeldSinceMs > 0)
                    {
                        long held = now - _squareHeldSinceMs;
                        _squareHeldSinceMs = 0;
                        if (held <= 2800)
                        {
                            _haptics.VibrateSweep(0.42f, 0.56f, 75, 280f, 95f, 0.20f);
                            _events?.NotifyHackSuccessSfxPlayed(now);
                            _haptics.PlayEvent(SpeakerEvent.HackSuccess, 1.05f);
                            if (_audioHaptics != null) _audioHaptics.BoostedExplosionWindowUntilMs = now + 4000;
                        }
                    }

                    // ── 5. R1 键：投掷手雷 / IED 出手机械拉环感 + 打开 4.5 秒手雷爆炸增敏窗 ──
                    if (!_inVehicleNow && input.R1 && !lastR1)
                    {
                        _haptics.VibrateSweep(0.36f, 0.58f, 68, 220f, 88f, 0.24f);
                        if (_audioHaptics != null) _audioHaptics.BoostedExplosionWindowUntilMs = now + 4500;
                    }
                }

                lastR2 = input.R2;
                lastL2 = input.L2;
                lastCircle = input.Circle;
                lastSquare = input.Square;
                lastR1 = input.R1;
            }
        }

        static void OnGesture(TouchGesture g)
        {
            if (!_gestures.Enabled || g == TouchGesture.None) return;

            var ctx = _mode == Mode.WithMod
                ? DeriveContext(_bridge.Current)
                : GameContext.OnFoot;

            // 优先通过虚拟 Xbox 360 手柄直接发送原生手柄动作（100% 游戏识别、不闪回键鼠图标、绝不在桌面打字！）
            if (_vpad != null && _vpad.IsActive)
            {
                const ushort PAD_UP    = 0x0001;
                const ushort PAD_LEFT  = 0x0004;
                const ushort PAD_RIGHT = 0x0008;
                const ushort PAD_L3    = 0x0040;
                const ushort PAD_R3    = 0x0080;
                const ushort PAD_X     = 0x4000;
                const ushort PAD_Y     = 0x8000;
                const ushort PAD_B     = 0x2000;

                ushort btn = 0;
                int pulseMs = 100;
                if (ctx == GameContext.InVehicle)
                {
                    // GTA5 PS5 标杆级车内触摸板四向滑动：
                    switch (g)
                    {
                        case TouchGesture.SwipeUp:    btn = PAD_LEFT;  pulseMs = 100; break; // 上滑：切换驾驶视角（方向键左短按）
                        case TouchGesture.SwipeDown:  btn = PAD_L3;    pulseMs = 140; break; // 下滑：鸣笛 / 警笛（L3）
                        case TouchGesture.SwipeRight: btn = PAD_RIGHT; pulseMs = 100; break; // 右滑：下一首车载音乐（方向键右短按）
                        case TouchGesture.SwipeLeft:  btn = PAD_RIGHT; pulseMs = 620; break; // 左滑：开关车载电台音乐（方向键右长按 0.6s）
                    }
                }
                else if (ctx == GameContext.Hacking)
                {
                    switch (g)
                    {
                        case TouchGesture.SwipeUp:    btn = PAD_UP;    break;
                        case TouchGesture.SwipeDown:  btn = PAD_B;     break; // 退出
                        case TouchGesture.SwipeLeft:  btn = PAD_LEFT;  break;
                        case TouchGesture.SwipeRight: btn = PAD_RIGHT; break;
                        case TouchGesture.Tap:        btn = PAD_X;     break; // 黑入 □
                    }
                }
                else // OnFoot（对标《对马岛之魂》四向直觉）
                {
                    switch (g)
                    {
                        case TouchGesture.SwipeUp:    btn = PAD_Y;  pulseMs = 100; break; // 上滑：快速拔枪 / 收枪（△）
                        case TouchGesture.SwipeDown:  btn = PAD_R3; pulseMs = 110; break; // 下滑：一键专注子弹时间（R3，告别硬按摇杆！）
                        case TouchGesture.SwipeLeft:  btn = PAD_B;  pulseMs = 100; break; // 左滑：贴掩体 / 翻越（○）
                        case TouchGesture.SwipeRight: btn = PAD_X;  pulseMs = 100; break; // 右滑：快速黑入 / 互动（□）
                    }
                }

                if (btn != 0)
                {
                    _vpad.PulseButton(btn, pulseMs);
                    // 左右方向微触确认：右滑右手轻弹，左滑左手轻弹，上下双侧轻弹
                    float l = (g == TouchGesture.SwipeRight) ? 0.04f : 0.14f;
                    float r = (g == TouchGesture.SwipeLeft)  ? 0.04f : 0.14f;
                    _haptics?.Impulse(l, r, 10, 220f, 0.90f);
                }
                return;
            }

            _gestures.Context = ctx;
            _gestures.Dispatch(g, Environment.TickCount64);
        }

        static GameContext DeriveContext(GameState s)
        {
            if (s.InHackingMode) return GameContext.Hacking;
            if (s.InVehicle) return GameContext.InVehicle;
            return GameContext.OnFoot;
        }

        // ── 生命周期 ──────────────────────────────────
        /// <summary>
        /// 触觉频率扫描。每个频段 1.4 秒，振幅全部拉满，
        /// 用人耳判断不了，只能靠手，所以直接跑一遍问感受。
        /// </summary>
        static void RunHapticTest(bool preferExclusive = false)
        {
            Console.WriteLine();
            Console.WriteLine("  DualSense 4 声道触觉 + 扬声器分离验证（ch0/ch1=扬声器，ch2/ch3=左右音圈）");
            Console.WriteLine(new string('-', 66));

            _haptics = new HapticEngine();
            if (!_haptics.Open(preferExclusive))
            {
                Console.WriteLine("  打不开：" + _haptics.LastError);
                return;
            }
            Console.WriteLine("  端点：" + _haptics.DeviceName);

            _hid = new DualSenseHid();
            if (_hid.Open())
            {
                Console.WriteLine($"  HID ：{_hid.ProductName} (PID=0x{_hid.ProductId:X4})");
                _haptics.ApplySpeakerConfig(_hid);
                Thread.Sleep(80);
            }
            else
            {
                Console.WriteLine("  HID ：未打开（仅测音频端点）");
            }

            Console.WriteLine();
            Console.WriteLine("  [1/5] 仅左触觉音圈 (ch2)  120Hz  1.2 秒  —— 左握把应明显震动、喇叭静音");
            _haptics.Vibrate(0.95f, 0f, 1200, 120f);
            Thread.Sleep(1500);

            Console.WriteLine("  [2/5] 仅右触觉音圈 (ch3)  120Hz  1.2 秒  —— 右握把应明显震动、喇叭静音");
            _haptics.Vibrate(0f, 0.95f, 1200, 120f);
            Thread.Sleep(1500);

            Console.WriteLine("  [3/5] 细腻 HD 纹理测试 (ch2+ch3)：枪械击发 → 电子黑客颗粒 → 低频雷鸣");
            // 枪械三连发（扫频+高频脆感叠加）
            for (int i = 0; i < 3; i++)
            {
                _haptics.VibrateSweep(0.65f, 0.95f, 95, 160f, 55f, 0.25f);
                _haptics.Vibrate(0.20f, 0.35f, 28, 340f);
                Thread.Sleep(240);
            }
            Thread.Sleep(250);
            // 电子黑客高频细微脉冲
            for (int i = 0; i < 6; i++)
            {
                float l = (i % 2 == 0) ? 0.45f : 0.15f;
                float r = (i % 2 == 0) ? 0.15f : 0.45f;
                _haptics.Vibrate(l, r, 35, 280f + i * 25f);
                Thread.Sleep(85);
            }
            Thread.Sleep(350);
            // 爆炸低频滚雷
            _haptics.VibrateSweep(0.95f, 0.95f, 700, 85f, 32f, 0.20f);
            Thread.Sleep(950);

            Console.WriteLine("  [4/5] 仅手柄扬声器 (ch0+ch1)  清脆双音提示 —— 喇叭发声、握把不震");
            _haptics.Beep(880, 140, 0.50f);
            Thread.Sleep(200);
            _haptics.Beep(1320, 180, 0.50f);
            Thread.Sleep(500);

            Console.WriteLine("  [5/5] 触觉 + 扬声器同时混合测试 —— 边震边响，互不干扰");
            _haptics.VibrateSweep(0.85f, 0.85f, 450, 140f, 50f, 0.2f);
            _haptics.Beep(660, 120, 0.45f);
            Thread.Sleep(160);
            _haptics.Beep(990, 180, 0.45f);
            Thread.Sleep(600);

            Console.WriteLine();
            Console.WriteLine("  验证结束。");
            try { _hid?.Dispose(); } catch { }
            _haptics.Dispose();
        }

        static void RunLedTest()
        {
            Console.WriteLine("  底部白灯（PS5 原厂正中对称 1→5 星）+ 警用无线电喇叭实机演示");
            _hid = new DualSenseHid();
            if (!_hid.Open()) { Console.WriteLine("  未找到 DualSense"); return; }
            _haptics = new HapticEngine();
            if (_haptics.Open()) _haptics.ApplySpeakerConfig(_hid);

            byte[] starMasks = { 0x04, 0x0A, 0x0E, 0x1B, 0x1F };
            _haptics.PlayEvent(SpeakerEvent.RadioChatter, 1.0f);
            for (int i = 0; i < starMasks.Length; i++)
            {
                byte mask = starMasks[i];
                Console.WriteLine($"  [{i + 1} 星通缉] 白灯掩码=0x{mask:X2}  灯带红蓝交替");
                for (int k = 0; k < 4; k++)
                {
                    if (k % 2 == 0) _hid.SetLightbarAndPlayerLeds(255, 0, 0, 0, mask);
                    else _hid.SetLightbarAndPlayerLeds(0, 40, 255, 0, mask);
                    Thread.Sleep(240);
                }
            }
            _hid.SetLightbarAndPlayerLeds(0, 112, 178, 0, 0x00);
            _haptics.Dispose();
            _hid.Dispose();
            Console.WriteLine("  演示结束。");
        }
        static void Banner()
        {
            Console.WriteLine();
            Console.WriteLine($"  看门狗1 × DualSense 支持  v{Version}");
            Console.WriteLine(new string('-', 58));
        }

        static void Fail(string msg)
        {
            Console.WriteLine();
            Console.WriteLine("  " + msg.Replace("\n", "\n  "));
            Console.WriteLine();
        }

        static void Shutdown()
        {
            Console.WriteLine("正在退出...");
            try { _gyro?.ReleaseVirtualMouseButtons(); } catch { }
            try { TelemetryRecorder.Stop(); } catch { }
            try { _audioRouter?.Dispose(); } catch { }
            try { _scanBar?.Dispose(); } catch { }
            try { _mic?.Dispose(); } catch { }
            try { _audioHaptics = null; _audio?.Dispose(); } catch { }
            try { _vpad?.Dispose(); } catch { }
            try { _haptics?.Dispose(); } catch { }
            try { _hid?.Dispose(); } catch { }
            Console.WriteLine("已断开。");
            try { _logTee?.Dispose(); } catch { }
        }

        static void ParseArgs(string[] args)
        {
            string gameDir = @"E:\SteamLibrary\steamapps\common\Watch_Dogs";
            StatePath = Path.Combine(gameDir, "data_win64", "logs", "ds5_state.txt");

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "-v":
                    case "--verbose": _verbose = true; break;
                    case "--standalone": _forceStandalone = true; break;
                    case "--vpad": _enableVirtualPad = true; break;
                    case "--check": _checkOnly = true; break;
                    case "--telemetry": _enableTelemetry = true; break;
                    case "--config": if (i + 1 < args.Length) ConfigPath = args[++i]; break;
                    case "--state": if (i + 1 < args.Length) StatePath = args[++i]; break;
                }
            }
        }

        static void TryHotReloadConfig()
        {
            try
            {
                var cfgPath = ResolveConfigPath();
                if (!File.Exists(cfgPath)) return;
                var wt = File.GetLastWriteTimeUtc(cfgPath);
                if (wt == _lastCfgWriteUtc) return;
                LoadConfig(quiet: true);
            }
            catch { }
        }

        /// <summary>加载 config.ini。找不到就用默认值，不影响运行。</summary>
        static void LoadConfig(bool quiet = false)
        {
            var cfgPath = ResolveConfigPath();
            try
            {
                if (File.Exists(cfgPath))
                    _lastCfgWriteUtc = File.GetLastWriteTimeUtc(cfgPath);
            }
            catch { }
            var cfg = Config.Load(cfgPath);

            if (!_verbose)
                _verbose = cfg.GetBool("General", "Verbose", false);
            if (_footstepHaptics != null) _footstepHaptics.Verbose = _verbose;
            if (_scanBar != null) _scanBar.Verbose = _verbose;

            if (_haptics != null)
            {
                _haptics.SpeakerEnabled = cfg.GetBool("Speaker", "Enabled", true);
                _haptics.SpeakerVolume = (byte)Math.Max(0, Math.Min(255,
                    cfg.GetInt("Speaker", "Volume", 100)));
                _haptics.SpeakerGain = cfg.GetFloat("Speaker", "Gain", 1.0f);
            }

            float intensity = cfg.GetFloat("Haptics", "Intensity", 1.0f);
            if (_weaponHaptics != null) _weaponHaptics.Intensity = intensity;
            if (_vehicleHaptics != null) _vehicleHaptics.Intensity = intensity;
            if (_footstepHaptics != null) _footstepHaptics.Intensity = intensity;
            if (_hackHaptics != null) _hackHaptics.Intensity = intensity;
            if (_audioHaptics != null) _audioHaptics.Intensity = intensity;
            if (_xinputHaptics != null) _xinputHaptics.Intensity = intensity;

            // 扳机力度单独一个参数，默认 1.0
            float trig = cfg.GetFloat("Triggers", "Strength", 1.0f);
            TriggerProfile.Intensity = trig;

            // 灯条（默认同步实测最佳呼吸深度 0.45）
            if (_lights != null)
            {
                _lights.BreathDepth = cfg.GetFloat("Lightbar", "BreathDepth", 0.45f);
                _lights.IdleEffect = cfg.GetString("Lightbar", "IdleEffect", "breath");
                int wi = cfg.GetInt("Lightbar", "WriteIntervalMs", 50);
                _lights.WriteIntervalMs = Math.Max(20, Math.Min(500, wi));
            }
            // L2 瞄准扳机（同步实测“软膜”手感：TakeUp=40, Break=100, Force=85）
            AimTrigger.Force = (byte)Math.Max(10, Math.Min(255,
                cfg.GetInt("Triggers", "AimForce", 85)));
            AimTrigger.TakeUp = (byte)Math.Max(0, Math.Min(238,
                cfg.GetInt("Triggers", "AimTakeUp", 40)));
            AimTrigger.Break = (byte)Math.Max(0, Math.Min(238,
                cfg.GetInt("Triggers", "AimBreak", 100)));
            _hid?.InvalidateTriggerCache();

            // 麦克风、电话/电台带通滤波与 L2 陀螺仪微调
            if (_mic != null)
            {
                _mic.VoiceLureEnabled = cfg.GetBool("Microphone", "VoiceLure", true);
                _mic.TriggerThreshold = cfg.GetFloat("Microphone", "Threshold", 0.24f);
            }
            // 开启智能 Mid/Side 中置警员语音提取（过滤 3D 直升机桨叶与警笛，放行纯居中警用电台人声）
            _voiceRadioFilter = cfg.GetBool("Speaker", "VoiceRadioFilter", true);

            // 体感射击瞄准（默认关闭，完全可选；兼容旧版 [Gyro] Sensitivity 配置键）
            if (_gyro != null)
            {
                bool prevEn = _gyro.Enabled;
                _gyro.Enabled = cfg.GetBool("Gyro", "AimEnabled", false);
                _gyro.OutputMode = GyroAimController.ParseOutputMode(cfg.GetString("Gyro", "OutputMode", "stick"));
                _gyro.ActivationMode = GyroAimController.ParseActivationMode(cfg.GetString("Gyro", "Activation", "l2"));
                _gyro.SpaceMode = GyroAimController.ParseSpaceMode(cfg.GetString("Gyro", "Space", "hybrid"));

                float legacySens = cfg.GetFloat("Gyro", "Sensitivity", 1.0f);
                _gyro.SensitivityX = cfg.GetFloat("Gyro", "SensitivityX", legacySens);
                _gyro.SensitivityY = cfg.GetFloat("Gyro", "SensitivityY", legacySens * 0.85f);
                _gyro.AntiDeadzone = cfg.GetFloat("Gyro", "AntiDeadzone", 0.18f);
                _gyro.Smoothing    = cfg.GetFloat("Gyro", "Smoothing", 0.35f);
                _gyro.InvertX      = cfg.GetBool("Gyro", "InvertX", false);
                _gyro.InvertY      = cfg.GetBool("Gyro", "InvertY", false);
                _gyro.EnableInVehicle = cfg.GetBool("Gyro", "EnableInVehicle", false);
                _gyro.L2Threshold  = Math.Max(15, Math.Min(200, cfg.GetInt("Gyro", "L2Threshold", 55)));

                // 从关切到开时重置一次滤波状态，保证起手干净
                if (!prevEn && _gyro.Enabled) _gyro.ResetBias();
            }

            _gestures.Enabled = cfg.GetBool("Touchpad", "Enabled", true);
            _touch.DeadZonePx = cfg.GetInt("Touchpad", "DeadZone", 140);

            _gestures.KeyProfiler   = Config.ParseKey(cfg.GetString("Touchpad", "KeyProfiler", "Tab"), VK.Tab);
            _gestures.KeyCrouch     = Config.ParseKey(cfg.GetString("Touchpad", "KeyCrouch", "C"), VK.KeyC);
            _gestures.KeyInteract   = Config.ParseKey(cfg.GetString("Touchpad", "KeyInteract", "E"), VK.KeyE);
            _gestures.KeyMap        = Config.ParseKey(cfg.GetString("Touchpad", "KeyMap", "M"), VK.KeyM);
            _gestures.KeyWeaponPrev = Config.ParseKey(cfg.GetString("Touchpad", "KeyWeaponPrev", "1"), VK.Digit1);
            _gestures.KeyWeaponNext = Config.ParseKey(cfg.GetString("Touchpad", "KeyWeaponNext", "2"), VK.Digit2);
            _gestures.KeyCamera     = Config.ParseKey(cfg.GetString("Touchpad", "KeyCamera", "C"), VK.KeyC);
            _gestures.KeyHorn       = Config.ParseKey(cfg.GetString("Touchpad", "KeyHorn", "F"), VK.KeyF);
            _gestures.KeyRadioPrev  = Config.ParseKey(cfg.GetString("Touchpad", "KeyRadioPrev", "1"), VK.Digit1);
            _gestures.KeyRadioNext  = Config.ParseKey(cfg.GetString("Touchpad", "KeyRadioNext", "2"), VK.Digit2);

            if (!quiet)
                Console.WriteLine($"配置文件：{(cfg.Loaded ? "已加载" : "未找到，用默认值")}");
        }
    }
}
