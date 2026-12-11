using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DS5WD
{
    public enum GyroOutputMode
    {
        /// <summary>虚拟右摇杆（带抗死区补偿）：零键鼠 UI 闪烁、保留游戏原生手柄体验（推荐）。</summary>
        Stick = 0,
        /// <summary>原生鼠标相对移动（SendInput 亚像素累计）：1:1 零死区、免 ViGEmBus 也能用。</summary>
        Mouse = 1
    }

    public enum GyroActivationMode
    {
        /// <summary>仅按住 L2 举枪瞄准时启用（默认，最符合第三人称射击直觉）。</summary>
        HoldL2 = 0,
        /// <summary>游戏操控时始终启用（不含地图/暂停/载具）。</summary>
        Always = 1
    }

    public enum GyroSpaceMode
    {
        /// <summary>Yaw + Roll 混合（索尼第一方手感，端平转和自然侧倾都跟手）。</summary>
        Hybrid = 0,
        /// <summary>仅水平平转（Yaw）。</summary>
        YawOnly = 1,
        /// <summary>仅左右侧倾（Roll）。</summary>
        RollOnly = 2
    }

    /// <summary>
    /// 专业级 DualSense / DualSense Edge 体感射击瞄准控制器。
    ///
    /// 核心特性：
    ///   · 普通 DS5 (0x0CE6) 与 DSE (0x0DF2) 统一读取出厂 0x05 IMU 标定表，物理角速度 (deg/s) 100% 一致；
    ///   · 自动静止零偏微调，消除不同手柄温漂与静息漂移；
    ///   · 自适应防抖滤波（慢速压手抖、快速甩枪零延迟）+ 举枪边沿柔滑淡入；
    ///   · 双输出引擎：虚拟右摇杆圆形抗死区补偿（零 HUD 闪烁） / Win32 SendInput 亚像素鼠标；
    ///   · 默认关闭，完全可选；原版、Mod 版（Windy City V3）及纯独立模式全部兼容。
    /// </summary>
    public sealed class GyroAimController
    {
        // ── 用户可配置项（默认关闭，完全可选） ──
        public volatile bool Enabled = false;
        public GyroOutputMode OutputMode = GyroOutputMode.Stick;
        public GyroActivationMode ActivationMode = GyroActivationMode.HoldL2;
        public GyroSpaceMode SpaceMode = GyroSpaceMode.Hybrid;

        public float SensitivityX = 1.00f;
        public float SensitivityY = 0.85f;
        /// <summary>右摇杆模式抗死区比例（0.00 ~ 0.35），补偿《看门狗1》约 18% 的游戏内死区。</summary>
        public float AntiDeadzone = 0.18f;
        /// <summary>防抖平滑强度（0.00 ~ 0.90）。</summary>
        public float Smoothing = 0.35f;
        public bool InvertX = false;
        public bool InvertY = false;
        /// <summary>是否在载具内按 L2 瞄准时也启用体感（默认仅步行启用）。</summary>
        public bool EnableInVehicle = false;
        /// <summary>L2 触发阈值（0-255）。</summary>
        public int L2Threshold = 55;

        // ── 出厂 IMU 校准参数 ──
        DualSenseHid.ImuCalibration _cal = DualSenseHid.ImuCalibration.Default;

        // ── 动态静止零偏微调（deg/s） ──
        float _dynBiasX, _dynBiasY, _dynBiasZ;
        float _prevRawDpsX, _prevRawDpsY, _prevRawDpsZ;
        short _prevAccelX, _prevAccelY, _prevAccelZ;
        bool _hasPrevSample;
        int _stillFrames;

        // ── 滤波与激活状态 ──
        volatile bool _pendingReset;
        float _filtH, _filtV;
        bool _wasActive;
        long _activeSinceMs;
        uint _lastSensorTs;
        bool _hasSensorTs;
        long _lastPerfTicks;

        // ── 鼠标亚像素累计器与纯净键鼠接管态 ──
        float _mouseRemX, _mouseRemY;
        bool _virtualRmbHeld;
        bool _virtualLmbHeld;
        bool _keyWHeld, _keyAHeld, _keySHeld, _keyDHeld;

        public bool CalibrationFromFactory => _cal.FromFactory;
        /// <summary>原生鼠标体感是否正在通过纯键鼠（RMB/LMB/WASD/Mouse）接管举枪射击。</summary>
        public bool IsMouseHijackingTriggers => _virtualRmbHeld;
        public float DynamicBiasX => _dynBiasX;
        public float DynamicBiasY => _dynBiasY;
        public float DynamicBiasZ => _dynBiasZ;

        public void SetCalibration(DualSenseHid.ImuCalibration cal)
        {
            _cal = cal;
            ResetBias();
        }

        /// <summary>请求重置动态零偏并重新触发静止自校准（线程安全，交由输入线程下一帧执行）。</summary>
        public void ResetBias()
        {
            _pendingReset = true;
        }

        void ApplyPendingResetOnInputThread()
        {
            _pendingReset = false;
            _dynBiasX = 0f;
            _dynBiasY = 0f;
            _dynBiasZ = 0f;
            _stillFrames = 0;
            _hasPrevSample = false;
            ResetOutputState();
        }

        void ResetOutputState()
        {
            _filtH = 0f;
            _filtV = 0f;
            _mouseRemX = 0f;
            _mouseRemY = 0f;
            _wasActive = false;
            ReleaseVirtualMouseButtons();
        }

        /// <summary>安全释放由鼠标体感接管按下的右键/左键与 WASD，程序退出/切窗口/松开 L2 时必定调用，绝不卡键。</summary>
        public void ReleaseVirtualMouseButtons()
        {
            if (_virtualLmbHeld)
            {
                SendMouseButton(MOUSEEVENTF_LEFTUP);
                _virtualLmbHeld = false;
            }
            if (_virtualRmbHeld)
            {
                SendMouseButton(MOUSEEVENTF_RIGHTUP);
                _virtualRmbHeld = false;
            }
            SetScanKey(SC_W, ref _keyWHeld, false);
            SetScanKey(SC_A, ref _keyAHeld, false);
            SetScanKey(SC_S, ref _keySHeld, false);
            SetScanKey(SC_D, ref _keyDHeld, false);
        }

        /// <summary>
        /// 处理一帧 USB 输入报告。
        /// canHijackTriggers：当内置 ViGEm 虚拟手柄在线时传 true，鼠标体感按住 L2 举枪期间自动改发原生鼠标右键/左键，
        /// 彻底避免《看门狗1》老引擎因 XInput L2=255 + 鼠标移动同时存在而疯狂切模式导致卡顿！
        /// </summary>
        public void Process(
            in DualSenseInput s,
            long nowMs,
            bool activePlay,
            bool inVehicle,
            float rawRightStickMag,
            bool canHijackTriggers,
            out float outStickX,
            out float outStickY)
        {
            outStickX = 0f;
            outStickY = 0f;
            if (_pendingReset) ApplyPendingResetOnInputThread();

            // 1. 无论是否开启，先换算出物理角速度并持续做后台静止零偏追踪
            //    这样玩家随时在配置里打开或按下 L2 时，零点永远已经校好！
            float pitchDps = (s.GyroX - _cal.GyroPitchBias) * _cal.GyroPitchDegPerLsb;
            float yawDps   = (s.GyroY - _cal.GyroYawBias)   * _cal.GyroYawDegPerLsb;
            float rollDps  = (s.GyroZ - _cal.GyroRollBias)  * _cal.GyroRollDegPerLsb;

            UpdateDynamicBias(pitchDps, yawDps, rollDps, s.AccelX, s.AccelY, s.AccelZ);

            // 高精度时间步长 dt：优先使用手柄硬件 3MHz SensorTimestamp（每 tick = 1/3 µs，彻底消除 USB 调度抖动），
            // 不可用时回退到 Stopwatch 高精度微秒时钟，绝不再用会产生阶梯顿挫的整数毫秒！
            float dt = 0.004f;
            long perfNow = Stopwatch.GetTimestamp();
            bool gotSensorDt = false;
            if (s.SensorTimestamp != 0)
            {
                if (_hasSensorTs)
                {
                    uint diff = unchecked(s.SensorTimestamp - _lastSensorTs);
                    float sdt = diff / 3_000_000f;
                    if (sdt >= 0.0004f && sdt <= 0.05f)
                    {
                        dt = sdt;
                        gotSensorDt = true;
                    }
                }
                _lastSensorTs = s.SensorTimestamp;
                _hasSensorTs = true;
            }
            if (!gotSensorDt && _lastPerfTicks > 0)
            {
                double pdt = (perfNow - _lastPerfTicks) / (double)Stopwatch.Frequency;
                if (pdt >= 0.0003 && pdt <= 0.05)
                    dt = (float)pdt;
            }
            _lastPerfTicks = perfNow;

            // 2. 总开关与上下文门控（默认关闭；地图/暂停/读条/后台/不允许的载具状态全部自动静音）
            if (!Enabled || !activePlay || (inVehicle && !EnableInVehicle))
            {
                if (_wasActive) ResetOutputState();
                return;
            }

            // 3. 激活条件判定
            bool shouldAim = ActivationMode == GyroActivationMode.Always
                ? true
                : (s.L2 >= L2Threshold);

            if (!shouldAim)
            {
                if (_wasActive) ResetOutputState();
                return;
            }

            if (!_wasActive)
            {
                _wasActive = true;
                _activeSinceMs = nowMs;
                _filtH = 0f;
                _filtV = 0f;
                _mouseRemX = 0f;
                _mouseRemY = 0f;
            }

            // 原生鼠标模式 + ViGEm 在线 + 步行按住 L2 举枪时：
            // 用鼠标右键替代 L2、左键替代 R2、WASD 替代左摇杆，并静默虚拟手柄全部摇杆与扳机；
            // 车内 L2 为刹车/倒车，绝不劫持为鼠标右键与 WASD！
            bool wantHijack = OutputMode == GyroOutputMode.Mouse && canHijackTriggers && !inVehicle && (s.L2 >= L2Threshold);
            if (wantHijack)
            {
                if (!_virtualRmbHeld)
                {
                    SendMouseButton(MOUSEEVENTF_RIGHTDOWN);
                    _virtualRmbHeld = true;
                }
                if (!_virtualLmbHeld && s.R2 >= 65)
                {
                    SendMouseButton(MOUSEEVENTF_LEFTDOWN);
                    _virtualLmbHeld = true;
                }
                else if (_virtualLmbHeld && s.R2 < 40)
                {
                    SendMouseButton(MOUSEEVENTF_LEFTUP);
                    _virtualLmbHeld = false;
                }

                // 左摇杆临时映射为 WASD（带滞回防抖，保证横移走位瞄准同样 100% 零切换卡顿）
                float lsx = (s.LeftStickX - 128f) / 127f;
                float lsy = (s.LeftStickY - 128f) / 127f; // 向上为负，向下为正
                SetScanKey(SC_W, ref _keyWHeld, _keyWHeld ? (lsy < -0.22f) : (lsy < -0.32f));
                SetScanKey(SC_S, ref _keySHeld, _keySHeld ? (lsy >  0.22f) : (lsy >  0.32f));
                SetScanKey(SC_A, ref _keyAHeld, _keyAHeld ? (lsx < -0.22f) : (lsx < -0.32f));
                SetScanKey(SC_D, ref _keyDHeld, _keyDHeld ? (lsx >  0.22f) : (lsx >  0.32f));
            }
            else if (_virtualRmbHeld || _virtualLmbHeld || _keyWHeld || _keyAHeld || _keySHeld || _keyDHeld)
            {
                ReleaseVirtualMouseButtons();
            }

            // 4. 扣除动态零偏并映射到屏幕水平/垂直角速度（deg/s）
            float p = pitchDps - _dynBiasX;
            float y = yawDps   - _dynBiasY;
            float r = rollDps  - _dynBiasZ;

            // DualSense 坐标系：
            //   GyroX (Pitch): 抬头为正 (+)，低头为负 (-)
            //   GyroY (Yaw)  : 向左平转为正 (+)，向右平转为负 (-)
            //   GyroZ (Roll) : 向左侧倾为正 (+)，向右侧倾为负 (-)
            // 统一映射为：horizDps > 0 表示准星向右，vertDps > 0 表示准星向上
            float horizDps;
            switch (SpaceMode)
            {
                case GyroSpaceMode.YawOnly:
                    horizDps = -y;
                    break;
                case GyroSpaceMode.RollOnly:
                    horizDps = -r;
                    break;
                default: // Hybrid: 索尼第一方混合手感（端平转 + 自然微倾均顺滑跟手）
                    horizDps = -(y * 0.85f + r * 0.48f);
                    break;
            }
            float vertDps = p;

            if (InvertX) horizDps = -horizDps;
            if (InvertY) vertDps = -vertDps;

            // 5. 举枪前 28ms 柔和淡入，吸收扣下 L2 瞬间的按键指震
            float ramp = 1f;
            long heldMs = nowMs - _activeSinceMs;
            if (heldMs < 28)
                ramp = Math.Max(0f, heldMs / 28f);

            // 6. 自适应防抖滤波（慢速强压手抖、快速甩枪零延迟直通）
            float smooth = Clamp(Smoothing, 0f, 0.90f);
            float speed = (float)Math.Sqrt(horizDps * horizDps + vertDps * vertDps);
            bool isMouse = OutputMode == GyroOutputMode.Mouse;

            if (isMouse)
            {
                // 原生鼠标模式：不做硬死区截断，仅对极微小静息噪声（< 0.14 deg/s）做极柔平方收敛，
                // 避免慢速追枪时出现任何断帧或粘滞台阶。
                const float microNoise = 0.14f;
                if (speed < microNoise)
                {
                    float t = speed / microNoise;
                    horizDps *= t * t;
                    vertDps *= t * t;
                }
            }
            else
            {
                // 右摇杆模式：适度压住极低速噪底以配合圆形抗死区抬升
                float noiseFloor = 0.65f + smooth * 1.15f;
                if (speed <= noiseFloor)
                {
                    horizDps = 0f;
                    vertDps = 0f;
                }
                else if (speed < noiseFloor * 2.0f)
                {
                    float t = (speed - noiseFloor) / noiseFloor;
                    float softScale = t * t * (3f - 2f * t);
                    horizDps *= softScale;
                    vertDps *= softScale;
                }
            }

            // 按 dt 归一化自适应平滑系数（慢速稳准星，快速甩枪零延迟直通）
            float minAlpha = 1f - smooth * (isMouse ? 0.58f : 0.82f);
            float speedBlend = Clamp((speed - 1.2f) / 14.0f, 0f, 1f);
            float alpha = minAlpha + (1f - minAlpha) * speedBlend;
            float alphaDt = 1f - (float)Math.Pow(1f - Clamp(alpha, 0.05f, 0.999f), dt / 0.004f);

            _filtH += (horizDps - _filtH) * alphaDt;
            _filtV += (vertDps  - _filtV) * alphaDt;

            float effH = _filtH * ramp;
            float effV = _filtV * ramp;

            // 7. 双输出引擎分发
            if (isMouse)
            {
                // 举枪接管期间，大拇指推动右摇杆的大幅转向也走同一条原生鼠标流，彻底不触发 XInput 切模式！
                float extraMouseDpsX = 0f, extraMouseDpsY = 0f;
                if (_virtualRmbHeld)
                {
                    float rsx = (s.RightStickX - 128f) / 127f;
                    float rsy = -(s.RightStickY - 128f) / 127f; // 向上为正
                    float rmag = (float)Math.Sqrt(rsx * rsx + rsy * rsy);
                    if (rmag > 0.07f)
                    {
                        float rm = Math.Min(1f, (rmag - 0.07f) / 0.93f);
                        float curved = rm * rm * 135f; // 推满右摇杆 ≈ 135 deg/s 流畅大转身
                        extraMouseDpsX = (rsx / rmag) * curved;
                        extraMouseDpsY = (rsy / rmag) * curved;
                    }
                }
                EmitMouseDelta(effH + extraMouseDpsX, effV + extraMouseDpsY, dt);
            }
            else
            {
                if (Math.Abs(effH) < 0.02f && Math.Abs(effV) < 0.02f) return;
                ComputeStickOutput(effH, effV, rawRightStickMag, out outStickX, out outStickY);
            }
        }

        void UpdateDynamicBias(float px, float py, float pz, short ax, short ay, short az)
        {
            if (!_hasPrevSample)
            {
                _prevRawDpsX = px;
                _prevRawDpsY = py;
                _prevRawDpsZ = pz;
                _prevAccelX = ax;
                _prevAccelY = ay;
                _prevAccelZ = az;
                _hasPrevSample = true;
                return;
            }

            // 仅在“角速度极小 + 帧间抖动极小 + 加速度计稳定”时才认定手柄静止
            bool gyroQuiet = Math.Abs(px) < 3.5f && Math.Abs(py) < 3.5f && Math.Abs(pz) < 3.5f
                          && Math.Abs(px - _prevRawDpsX) < 1.1f
                          && Math.Abs(py - _prevRawDpsY) < 1.1f
                          && Math.Abs(pz - _prevRawDpsZ) < 1.1f;

            bool accelQuiet = Math.Abs(ax - _prevAccelX) < 260
                           && Math.Abs(ay - _prevAccelY) < 260
                           && Math.Abs(az - _prevAccelZ) < 260;

            _prevRawDpsX = px;
            _prevRawDpsY = py;
            _prevRawDpsZ = pz;
            _prevAccelX = ax;
            _prevAccelY = ay;
            _prevAccelZ = az;

            if (gyroQuiet && accelQuiet)
            {
                _stillFrames++;
                // 连续平稳超过 ~350ms（约 85 帧）后温柔收敛动态零偏
                if (_stillFrames >= 85)
                {
                    const float rate = 0.015f;
                    _dynBiasX = Clamp(_dynBiasX + (px - _dynBiasX) * rate, -5.0f, 5.0f);
                    _dynBiasY = Clamp(_dynBiasY + (py - _dynBiasY) * rate, -5.0f, 5.0f);
                    _dynBiasZ = Clamp(_dynBiasZ + (pz - _dynBiasZ) * rate, -5.0f, 5.0f);
                }
            }
            else
            {
                _stillFrames = 0;
            }
        }

        void ComputeStickOutput(float horizDps, float vertDps, float rawRightStickMag, out float ox, out float oy)
        {
            // 105 deg/s @ 1.0x 灵敏度打满虚拟右摇杆，手腕 5~25 deg/s 微调精准跟手
            float sx = Clamp(SensitivityX, 0.2f, 3.0f);
            float sy = Clamp(SensitivityY, 0.2f, 3.0f);

            float nx = (horizDps / 105f) * sx;
            float ny = (vertDps  / 105f) * sy;

            float mag = (float)Math.Sqrt(nx * nx + ny * ny);
            if (mag < 0.002f)
            {
                ox = 0f;
                oy = 0f;
                return;
            }

            float clampedMag = Math.Min(1.0f, mag);
            float dirX = nx / mag;
            float dirY = ny / mag;

            // 圆形抗死区补偿：
            //   · 当物理右摇杆静止时，全额抬升越过《看门狗1》约 18% 的游戏内死区；
            //   · 当玩家正在同步推右摇杆大转身时，抗死区随右摇杆推量柔和淡出至 0，避免重复叠加。
            float adz = Clamp(AntiDeadzone, 0f, 0.35f);
            float stickFade = 1f - Clamp((rawRightStickMag - 0.07f) / 0.18f, 0f, 1f);
            float effAdz = adz * stickFade;

            // 1.15 次微缓曲线：细微压枪更细腻，大幅转头不迟钝
            float curved = (float)Math.Pow(clampedMag, 1.15);
            float outMag = effAdz + (1f - effAdz) * curved;
            if (outMag > 1.0f) outMag = 1.0f;

            ox = dirX * outMag;
            oy = dirY * outMag;
        }

        void EmitMouseDelta(float horizDps, float vertDps, float dt)
        {
            float sx = Clamp(SensitivityX, 0.2f, 3.0f);
            float sy = Clamp(SensitivityY, 0.2f, 3.0f);

            // 600Hz 原生零拍频直发（与高刷电竞鼠标一致），每像素立即推送，彻底消除 4ms 节流与 60/120Hz 画面间的拍频微抖！
            const float CountsPerDeg = 24.0f;
            _mouseRemX += horizDps * dt * CountsPerDeg * sx;
            _mouseRemY += (-vertDps) * dt * CountsPerDeg * sy; // 鼠标 Y 轴向上为负

            int dx = (int)Math.Truncate(_mouseRemX);
            int dy = (int)Math.Truncate(_mouseRemY);

            if (dx == 0 && dy == 0) return;

            _mouseRemX -= dx;
            _mouseRemY -= dy;
            SendMouseMove(dx, dy);
        }

        // ── Win32 SendInput 相对鼠标移动、左右键与键盘扫描码 ──
        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        const uint INPUT_MOUSE    = 0;
        const uint INPUT_KEYBOARD = 1;
        const uint MOUSEEVENTF_MOVE      = 0x0001;
        const uint MOUSEEVENTF_LEFTDOWN  = 0x0002;
        const uint MOUSEEVENTF_LEFTUP    = 0x0004;
        const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        const uint MOUSEEVENTF_RIGHTUP   = 0x0010;
        const uint KEYEVENTF_KEYUP       = 0x0002;
        const uint KEYEVENTF_SCANCODE    = 0x0008;

        const ushort SC_W = 0x11;
        const ushort SC_A = 0x1E;
        const ushort SC_S = 0x1F;
        const ushort SC_D = 0x20;

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        static readonly object _sendLock = new object();
        static readonly INPUT[] _mouseBuf = new INPUT[1];

        static void SendMouseMove(int dx, int dy)
        {
            lock (_sendLock)
            {
                _mouseBuf[0] = new INPUT
                {
                    type = INPUT_MOUSE,
                    u = new InputUnion
                    {
                        mi = new MOUSEINPUT
                        {
                            dx = dx,
                            dy = dy,
                            dwFlags = MOUSEEVENTF_MOVE
                        }
                    }
                };
                SendInput(1, _mouseBuf, Marshal.SizeOf(typeof(INPUT)));
            }
        }

        static void SendMouseButton(uint flag)
        {
            lock (_sendLock)
            {
                _mouseBuf[0] = new INPUT
                {
                    type = INPUT_MOUSE,
                    u = new InputUnion
                    {
                        mi = new MOUSEINPUT
                        {
                            dwFlags = flag
                        }
                    }
                };
                SendInput(1, _mouseBuf, Marshal.SizeOf(typeof(INPUT)));
            }
        }

        static void SetScanKey(ushort scanCode, ref bool held, bool wantDown)
        {
            lock (_sendLock)
            {
                if (held == wantDown) return;
                held = wantDown;
                _mouseBuf[0] = new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new InputUnion
                    {
                        ki = new KEYBDINPUT
                        {
                            wScan = scanCode,
                            dwFlags = wantDown ? KEYEVENTF_SCANCODE : (KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP)
                        }
                    }
                };
                SendInput(1, _mouseBuf, Marshal.SizeOf(typeof(INPUT)));
            }
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        public static GyroOutputMode ParseOutputMode(string v)
            => string.Equals(v, "mouse", StringComparison.OrdinalIgnoreCase)
                ? GyroOutputMode.Mouse
                : GyroOutputMode.Stick;

        public static GyroActivationMode ParseActivationMode(string v)
            => string.Equals(v, "always", StringComparison.OrdinalIgnoreCase)
                ? GyroActivationMode.Always
                : GyroActivationMode.HoldL2;

        public static GyroSpaceMode ParseSpaceMode(string v)
        {
            if (string.Equals(v, "yaw", StringComparison.OrdinalIgnoreCase)) return GyroSpaceMode.YawOnly;
            if (string.Equals(v, "roll", StringComparison.OrdinalIgnoreCase)) return GyroSpaceMode.RollOnly;
            return GyroSpaceMode.Hybrid;
        }
    }
}
