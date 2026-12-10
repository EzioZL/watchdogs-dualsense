using System;
using System.Diagnostics;

namespace DS5WD
{
    public enum LightState
    {
        Idle,
        Hacking,
        Focus,
        Scanning,
        Evading,
        WantedLow,
        WantedHigh,
        Damaged,
        Critical,
        Dead,
        Combat,
        Vehicle,
        Menu
    }

    /// <summary>灯条状态机。逻辑参照 GTA5 的 DualShock4 灯条行为。</summary>
    public sealed class LightbarController
    {
        readonly DualSenseHid _hid;
        readonly Stopwatch _clock = Stopwatch.StartNew();

        LightState _state = LightState.Idle;
        long _stateEnteredMs;
        long _lastWriteMs;
        long _lastDamagedMs = long.MinValue / 2;

        byte _curR, _curG, _curB, _curBright;
        byte _curPlayerLeds = 0x00;
        byte _desiredPlayerLeds = 0x00;
        float _scanProgress = 0f;
        long _lastLedWriteMs;

        public int WriteIntervalMs = 50;

        /// <summary>
        /// 待机呼吸幅度 0-0.5。
        /// 0.15 太保守，实际看不见；0.40 是能看出明暗但没有闪烁感的档位。
        /// 0.5 封顶，再大就开始像故障灯了。
        /// </summary>
        public double BreathDepth = 0.40;

        /// <summary>待机效果：breath=呼吸 static=静态 off=关闭灯条</summary>
        public string IdleEffect = "breath";

        public LightState State => _state;

        public LightbarController(DualSenseHid hid)
        {
            _hid = hid;
        }

        public void SetState(LightState s)
        {
            if (_state == s) return;
            _state = s;
            _stateEnteredMs = _clock.ElapsedMilliseconds;
        }

        /// <summary>受击时闪白一下。</summary>
        public void PulseDamage()
        {
            _lastDamagedMs = _clock.ElapsedMilliseconds;
        }

        public void Tick()
        {
            long now = _clock.ElapsedMilliseconds;
            if (now - _lastWriteMs < WriteIntervalMs) return;

            byte r = 0, g = 0, b = 0, bright = 0;

            if (now - _lastDamagedMs < 120)
            {
                Apply(255, 255, 255, 0, now);
                return;
            }

            // 待机灯条的特殊处理（可配置）
            if (_state == LightState.Idle)
            {
                if (IdleEffect == "off")
                {
                    Apply(0, 0, 0, 0, now);
                    return;
                }
                if (IdleEffect == "static")
                {
                    Apply(0, 112, 178, 1, now);
                    return;
                }
            }

            switch (_state)
            {
                case LightState.Idle:
                    {
                        // 待机呼吸：4 秒一个周期，高亮度（bright=0），幅度 0.45
                        // 早先用中亮度 + 0.15 幅度，DialSense Edge 的窄灯带根本看不出变化
                        double phase = (now % 4000) / 4000.0;
                        double depth = Math.Max(0.02, Math.Min(0.5, BreathDepth));
                        double wave = (1.0 - depth) + depth * (0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI));
                        r = 0;
                        g = (byte)(112 * wave);
                        b = (byte)(178 * wave);
                        bright = 0;
                    }
                    break;

                case LightState.Hacking:
                    {
                        double phase = (now % 800) / 800.0;
                        double wave = phase < 0.5 ? 1.0 : 0.45;
                        r = 0; g = (byte)(230 * wave); b = (byte)(255 * wave); bright = 0;
                    }
                    break;

                case LightState.Focus:
                    {
                        // 专注模式（子弹时间）：高饱和亮青白光稳态微呼吸
                        double phase = (now % 1600) / 1600.0;
                        double wave = 0.80 + 0.20 * Math.Sin(phase * 2 * Math.PI);
                        r = (byte)(150 * wave); g = (byte)(240 * wave); b = (byte)(255 * wave); bright = 0;
                    }
                    break;

                case LightState.Scanning:
                    {
                        // ctOS 扫描百分比进度条（0%→100%）：
                        // 颜色从警戒琥珀黄 (255,190,0) 平滑滑向刺眼红橙 (255,20,0)，
                        // 心跳脉冲周期从 1050ms 线性加速到 160ms，营造雷达锁定压迫感！
                        float pct = Math.Max(0f, Math.Min(1f, _scanProgress));
                        int periodMs = Math.Max(160, (int)(1050 - 890 * pct));
                        double phase = (now % periodMs) / (double)periodMs;
                        double pulse = 0.25 + 0.75 * Math.Pow(0.5 + 0.5 * Math.Sin(phase * 2 * Math.PI), 1.6);
                        r = (byte)(255 * pulse);
                        g = (byte)((190 * (1f - pct) + 20 * pct) * pulse);
                        b = 0;
                        bright = 0;
                    }
                    break;

                case LightState.Evading:
                    {
                        // 甩掉警察视线进入搜索冷却区：冷蓝灰缓慢呼吸
                        double phase = (now % 2200) / 2200.0;
                        double wave = 0.35 + 0.65 * (0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI));
                        r = (byte)(60 * wave); g = (byte)(120 * wave); b = (byte)(210 * wave); bright = 0;
                    }
                    break;

                case LightState.WantedLow:
                    {
                        bool red = (now / 600) % 2 == 0;
                        if (red) { r = 255; g = 0; b = 0; }
                        else { r = 0; g = 30; b = 255; }
                        bright = 0;
                    }
                    break;

                case LightState.WantedHigh:
                    {
                        bool red = (now / 150) % 2 == 0;
                        if (red) { r = 255; g = 0; b = 0; }
                        else { r = 0; g = 40; b = 255; }
                        bright = 0;
                    }
                    break;

                case LightState.Critical:
                    {
                        double phase = (now % 830) / 830.0;
                        double wave = 0.2 + 0.8 * Math.Pow(Math.Max(0, 1 - phase * 1.4), 2);
                        r = (byte)(255 * wave); g = 0; b = 0; bright = 0;
                    }
                    break;

                case LightState.Dead:
                    r = 200; g = 0; b = 0; bright = 1;
                    break;

                case LightState.Combat:
                    {
                        double phase = (now % 300) / 300.0;
                        double wave = 0.55 + 0.45 * (phase < 0.4 ? 1 : 0.3);
                        r = (byte)(255 * wave); g = (byte)(110 * wave); b = 0; bright = 0;
                    }
                    break;

                case LightState.Vehicle:
                    r = 10; g = 40; b = 110; bright = 2;
                    break;

                case LightState.Menu:
                    r = 180; g = 180; b = 180; bright = 2;
                    break;
            }

            Apply(r, g, b, bright, now);
        }

        void Apply(byte r, byte g, byte b, byte bright, long now)
        {
            bool changed = (r != _curR || g != _curG || b != _curB || bright != _curBright || _desiredPlayerLeds != _curPlayerLeds);
            if (!changed && now - _lastLedWriteMs < 1000) return;

            _curR = r; _curG = g; _curB = b; _curBright = bright;
            _curPlayerLeds = _desiredPlayerLeds;
            _lastWriteMs = now;
            _lastLedWriteMs = now;
            _hid.SetLightbarAndPlayerLeds(r, g, b, bright, _curPlayerLeds);
        }

        /// <summary>
        /// 克制精准的底部 5 颗白色 Player LEDs 逻辑：
        ///   · 平时（0 星未通缉）：熄灭，不喧宾夺主；
        ///   · ctOS 扫描进度条期间：单颗雷达光点从左到右来回扫动（随扫描进度越扫越快），不与星级混淆；
        ///   · 正式通缉（1–5 星）：严格 1 星亮 1 颗、2 星亮 2 颗……5 星全亮 5 颗（绝不 1 星全闪）！
        /// </summary>
        public void UpdatePlayerLeds(GameState s, bool live)
        {
            byte mask = 0x00;
            if (!live || s == null || s.IsLoading || s.IsDead)
            {
                mask = 0x00;
                _scanProgress = 0f;
            }
            else if (s.IsScanning && s.FelonyLevel == 0)
            {
                _scanProgress = s.ScanProgress;
                // 单颗白点左右来回扫动（0→1→2→3→4→3→2→1），扫描越接近 100% 扫得越快
                int stepMs = Math.Max(75, (int)(220 - 145 * _scanProgress));
                int idx = (int)((_clock.ElapsedMilliseconds / stepMs) % 8);
                int pos = idx < 5 ? idx : (8 - idx);
                mask = (byte)(1 << pos);
            }
            else if (s.FelonyLevel >= 1)
            {
                _scanProgress = 0f;
                int stars = Math.Max(1, Math.Min(5, s.FelonyLevel));
                // 使用 PS5 原厂正中对称布局，肉眼正对视线清晰可见，严格对应 1–5 星：
                // 1星=..*..(0x04) 2星=.*.*.(0x0A) 3星=.***.(0x0E) 4星=**.**(0x1B) 5星=*****(0x1F)
                switch (stars)
                {
                    case 1: mask = 0x04; break;
                    case 2: mask = 0x0A; break;
                    case 3: mask = 0x0E; break;
                    case 4: mask = 0x1B; break;
                    default: mask = 0x1F; break;
                }
            }
            else
            {
                _scanProgress = 0f;
                mask = 0x00;
            }

            _desiredPlayerLeds = mask;
        }

        public static LightState Derive(GameState s)
        {
            if (s.IsDead) return LightState.Dead;

            // 通缉红蓝灯最高优先
            if (s.FelonyLevel >= 3) return LightState.WantedHigh;
            if (s.FelonyLevel >= 1) return s.IsEvading ? LightState.Evading : LightState.WantedLow;

            // ctOS 扫描进度条（0%→100%）次优先
            if (s.IsScanning) return LightState.Scanning;

            if (s.InFocusMode) return LightState.Focus;
            if (s.HealthPercent < 25) return LightState.Critical;
            if (s.InHackingMode) return LightState.Hacking;
            if (s.InCombat) return LightState.Combat;
            if (s.InVehicle) return LightState.Vehicle;
            return LightState.Idle;
        }
    }
}
