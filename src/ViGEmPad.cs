using System;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DS5WD
{
    /// <summary>
    /// 把 DualSense 输入翻译成一个虚拟 Xbox 360 手柄，喂给只认 XInput 的游戏。
    ///
    /// 为什么需要它：看门狗1 是 2014 年的 DX11 游戏，只走 XInput。
    /// 平时靠 Steam Input 把 DualSense 转成 XInput，但那条链路依赖 Steam 启动、
    /// 还要跟 NexusTools 抢注入顺序，一旦绕过 Steam 直启 exe 手柄就彻底失灵。
    /// ViGEm 直接在驱动层造一个真的 Xbox 手柄，游戏看到的就是原生 XInput 设备，
    /// 跟 Steam 在不在、从哪启动都没关系。
    /// </summary>
    public sealed class ViGEmPad : IDisposable
    {
        ViGEmClient _client;
        IXbox360Controller _pad;
        bool _connected;

        // 摇杆死区：按满量程比例，3% 足够压住 DualSense 的静息漂移，
        // 又不会像 10% 那样把微调瞄准的手感吃掉
        const float DeadZone = 0.03f;

        // 上一次提交的完整手柄快照：关闭 AutoSubmitReport 后做全量去重，
        // 一帧从 7 次内核 IOCTL 压成最多 1 次，并且静止/鼠标体感时绝不发多余 XInput 唤醒游戏切换输入源！
        short _lastLx = short.MinValue, _lastLy = short.MinValue;
        short _lastRx = short.MinValue, _lastRy = short.MinValue;
        byte _lastL2 = 0xFF, _lastR2 = 0xFF;
        ushort _lastButtons = 0xFFFF;

        // 触控板手势合成的短按手柄按键（原生 XInput，不触发键盘切模式、绝不在桌面误打字！）
        ushort _pulseMask;
        long _pulseUntilMs;

        /// <summary>向虚拟 Xbox 手柄叠加一个短按按钮脉冲（供触控板滑动手势调用）。</summary>
        public void PulseButton(ushort xboxMask, int durationMs = 95)
        {
            _pulseMask = xboxMask;
            _pulseUntilMs = Environment.TickCount64 + Math.Max(45, durationMs);
        }

        public bool IsActive => _connected;
        public string Error { get; private set; } = "";

        /// <summary>游戏通过 XInputSetState 发给虚拟手柄的 <2ms 零延迟原生震动回调 (LargeMotor, SmallMotor)。</summary>
        public event Action<byte, byte> FeedbackReceived;

        public bool Start()
        {
            try
            {
                _client = new ViGEmClient();
                _pad = _client.CreateXbox360Controller();
                _pad.AutoSubmitReport = false;
                _pad.FeedbackReceived += OnPadFeedback;
                _pad.Connect();
                _connected = true;
                return true;
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                _connected = false;
                try { _pad?.Disconnect(); } catch { }
                try { _client?.Dispose(); } catch { }
                _client = null;
                _pad = null;
                return false;
            }
        }

        void OnPadFeedback(object sender, Xbox360FeedbackReceivedEventArgs e)
        {
            try { FeedbackReceived?.Invoke(e.LargeMotor, e.SmallMotor); } catch { }
        }

        /// <summary>
        /// 把一帧手柄状态推给虚拟手柄。
        /// gyroStickX/Y 为来自 GyroAimController 的可选右摇杆归一化偏移 ∈ [-1, 1]；
        /// mouseHijackingTriggers 为 true 时，静默虚拟手柄的 L2/R2（改由原生鼠标右键/左键接管举枪开火），
        /// 彻底避免《看门狗1》每帧读到 XInput L2=255 强行把输入源从鼠标拉回手柄导致卡顿！
        /// </summary>
        public void Update(DualSenseInput s, float gyroStickX = 0f, float gyroStickY = 0f, bool mouseHijackingTriggers = false)
        {
            if (!_connected) return;

            try
            {
                short lx = Stick(s.LeftStickX);
                short ly = StickInv(s.LeftStickY);

                int rx = Stick(s.RightStickX);
                int ry = StickInv(s.RightStickY);

                // 可选：将 GyroAimController 经过出厂校准、自适应防抖与抗死区补偿后的偏移柔和叠加到右摇杆
                if (gyroStickX != 0f || gyroStickY != 0f)
                {
                    rx = ClampShort(rx + (int)(gyroStickX * 32767f));
                    ry = ClampShort(ry + (int)(gyroStickY * 32767f));
                }

                byte l2 = s.L2;
                byte r2 = s.R2;
                if (mouseHijackingTriggers)
                {
                    // 原生鼠标举枪接管期间彻底静默虚拟手柄全部摇杆与扳机（走位/大转身/开火均由纯键鼠流承载），
                    // 让《看门狗1》100% 锁在键鼠管线，实现与物理电竞鼠标完全一致的丝滑度！
                    l2 = 0;
                    r2 = 0;
                    lx = 0;
                    ly = 0;
                    rx = 0;
                    ry = 0;
                }

                ushort b = 0;
                if (s.Cross) b |= Xbox360Button.A.Value;
                if (s.Circle) b |= Xbox360Button.B.Value;
                if (s.Square) b |= Xbox360Button.X.Value;
                if (s.Triangle) b |= Xbox360Button.Y.Value;
                if (s.L1) b |= Xbox360Button.LeftShoulder.Value;
                if (s.R1) b |= Xbox360Button.RightShoulder.Value;
                if (s.L3) b |= Xbox360Button.LeftThumb.Value;
                if (s.R3) b |= Xbox360Button.RightThumb.Value;
                if (s.Options) b |= Xbox360Button.Start.Value;
                if (s.Create) b |= Xbox360Button.Back.Value;
                if (s.PsHome) b |= Xbox360Button.Guide.Value;
                // 触摸板物理左右分半按压（对标《往日不再》/《赛博朋克2077》）：
                //   · 左半边按压（X < 960 或无触点兜底）→ Back（打开/关闭芝加哥大地图）
                //   · 右半边按压（X >= 960）→ 方向键上（打开/关闭艾登智能手机）
                if (s.TouchpadClick)
                {
                    bool rightHalf = (s.Touch1.Active && s.Touch1.X >= 960)
                                  || (!s.Touch1.Active && s.Touch2.Active && s.Touch2.X >= 960);
                    if (rightHalf) b |= Xbox360Button.Up.Value;
                    else b |= Xbox360Button.Back.Value;
                }

                switch (s.Dpad)
                {
                    case 0: b |= Xbox360Button.Up.Value; break;
                    case 1: b |= (ushort)(Xbox360Button.Up.Value | Xbox360Button.Right.Value); break;
                    case 2: b |= Xbox360Button.Right.Value; break;
                    case 3: b |= (ushort)(Xbox360Button.Right.Value | Xbox360Button.Down.Value); break;
                    case 4: b |= Xbox360Button.Down.Value; break;
                    case 5: b |= (ushort)(Xbox360Button.Down.Value | Xbox360Button.Left.Value); break;
                    case 6: b |= Xbox360Button.Left.Value; break;
                    case 7: b |= (ushort)(Xbox360Button.Left.Value | Xbox360Button.Up.Value); break;
                }

                if (_pulseMask != 0)
                {
                    if (Environment.TickCount64 < _pulseUntilMs)
                        b |= _pulseMask;
                    else
                        _pulseMask = 0;
                }

                short srx = (short)rx;
                short sry = (short)ry;

                // 全量变化检测：仅当本帧确实有任何轴/扳机/按键变动时，才批量提交 1 次内核报告
                if (lx == _lastLx && ly == _lastLy
                    && srx == _lastRx && sry == _lastRy
                    && l2 == _lastL2 && r2 == _lastR2
                    && b == _lastButtons)
                    return;

                _pad.SetAxisValue(Xbox360Axis.LeftThumbX, lx);
                _pad.SetAxisValue(Xbox360Axis.LeftThumbY, ly);
                _pad.SetAxisValue(Xbox360Axis.RightThumbX, srx);
                _pad.SetAxisValue(Xbox360Axis.RightThumbY, sry);
                _pad.SetSliderValue(Xbox360Slider.LeftTrigger, l2);
                _pad.SetSliderValue(Xbox360Slider.RightTrigger, r2);
                _pad.SetButtonsFull(b);
                _pad.SubmitReport();

                _lastLx = lx; _lastLy = ly;
                _lastRx = srx; _lastRy = sry;
                _lastL2 = l2; _lastR2 = r2;
                _lastButtons = b;
            }
            catch
            {
                // 设备被拔或驱动重启，标记失效，外层会尝试重连
                _connected = false;
            }
        }

        /// <summary>DualSense 的 0-255 转 XInput 的 -32768..32767，带死区。Y 轴正向定义相反。</summary>
        static short Stick(byte v)
        {
            float f = (v - 128f) / 127f;
            if (Math.Abs(f) < DeadZone) return 0;
            // 死区外的部分重新映射到满量程，避免从 0 直接跳到 3%
            float sign = f > 0 ? 1f : -1f;
            float mag = (Math.Abs(f) - DeadZone) / (1f - DeadZone);
            int val = (int)(sign * mag * 32767f);
            if (val > 32767) val = 32767;
            if (val < -32768) val = -32768;
            return (short)val;
        }

        static short StickInv(byte v) => Stick((byte)(255 - v));

        static int ClampShort(int v) => v > 32767 ? 32767 : (v < -32768 ? -32768 : v);

        /// <summary>断线后重连。返回是否可用。</summary>
        public bool TryRecover()
        {
            Dispose();
            return Start();
        }

        public void Dispose()
        {
            _connected = false;
            try { if (_pad != null) _pad.FeedbackReceived -= OnPadFeedback; } catch { }
            try { _pad?.Disconnect(); } catch { }
            try { _client?.Dispose(); } catch { }
            _pad = null;
            _client = null;
        }
    }
}
