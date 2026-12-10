using System;

namespace DS5WD
{
    /// <summary>允许从手柄喇叭发声的事件类型。白名单机制。</summary>
    public enum SpeakerEvent
    {
        None = 0,
        PhoneRing,        // 手机来电
        PhoneAnswer,      // 接听
        PhoneHangup,      // 挂断
        RadioChatter,     // 警察电台
        HackStart,        // ctOS 黑入发起（光纤数据包注入）
        HackTick,         // ctOS 长按破解数字握手滴答
        HackSuccess,      // ctOS 黑入成功（三音阶解锁和弦）
        HackFail,         // 黑入失败
        WantedGained,     // 获得通缉
        WantedLost,       // 脱离通缉
        WeaponSwap,       // 换武器
        Heartbeat,        // 低血量心跳
        BatteryLow,       // 电量低
        FocusEnter,       // 进入专注/profiler
        FocusExit
    }

    /// <summary>
    /// 手柄扬声器声音合成器。
    /// 设计参照 GTA5：只播贴近身体的声音，绝不播全场景混音。
    /// </summary>
    public static class SpeakerSynthesizer
    {
        /// <summary>按事件合成一段单声道波形。采样率固定 48kHz。</summary>
        public static float[] Build(SpeakerEvent evt, float volume = 1.0f)
        {
            switch (evt)
            {
                case SpeakerEvent.PhoneRing:   return Ring(volume);
                case SpeakerEvent.PhoneAnswer: return Blip(1200, 60, volume);
                case SpeakerEvent.PhoneHangup: return Blip(700, 70, volume);
                case SpeakerEvent.RadioChatter: return Radio(volume);
                case SpeakerEvent.HackStart:    return CtosHackStart(volume);
                case SpeakerEvent.HackTick:     return CtosHackTick(volume);
                case SpeakerEvent.HackSuccess:  return CtosHackSuccess(volume);
                case SpeakerEvent.HackFail:     return CtosHackFail(volume);
                case SpeakerEvent.WantedGained: return TwoTone(520, 880, 260, volume);
                case SpeakerEvent.WantedLost:   return TwoTone(880, 480, 280, volume);
                case SpeakerEvent.WeaponSwap:   return Click(volume);
                case SpeakerEvent.Heartbeat:    return Heartbeat(volume);
                case SpeakerEvent.BatteryLow:   return TwoTone(1100, 1100, 320, volume, 90);
                case SpeakerEvent.FocusEnter:   return CtosTerminalChime(1280, 1980, 130, volume);
                case SpeakerEvent.FocusExit:    return CtosTerminalChime(1980, 1240, 120, volume);
                default: return null;
            }
        }

        const int SR = 48000;

        static float[] Buffer(int ms) => new float[Math.Max(1, SR * ms / 1000)];

        /// <summary>短促的正弦点音。</summary>
        static float[] Blip(double freq, int ms, float vol)
        {
            var b = Buffer(ms);
            for (int i = 0; i < b.Length; i++)
            {
                double t = (double)i / SR;
                double p = (double)i / b.Length;
                double env = Math.Min(1, p / 0.05) * (1 - p) * (1 - p);
                b[i] = (float)(Math.Sin(2 * Math.PI * freq * t) * env * vol * 0.7);
            }
            return b;
        }

        /// <summary>频率扫过，用于确认/拒绝音。</summary>
        static float[] Sweep(double f0, double f1, int ms, float vol)
        {
            var b = Buffer(ms);
            double phase = 0;
            for (int i = 0; i < b.Length; i++)
            {
                double p = (double)i / b.Length;
                double f = f0 + (f1 - f0) * p;
                phase += 2 * Math.PI * f / SR;
                double env = Math.Min(1, p / 0.08) * Math.Pow(1 - p, 1.5);
                b[i] = (float)(Math.Sin(phase) * env * vol * 0.65);
            }
            return b;
        }

        /// <summary>两段音，中间留空。</summary>
        static float[] TwoTone(double f0, double f1, int ms, float vol, int gapMs = 60)
        {
            int half = ms / 2;
            var a = Blip(f0, half, vol);
            var c = Blip(f1, half, vol);
            var gap = new float[SR * gapMs / 1000];
            var outb = new float[a.Length + gap.Length + c.Length];
            int o = 0;
            Array.Copy(a, 0, outb, o, a.Length); o += a.Length;
            Array.Copy(gap, 0, outb, o, gap.Length); o += gap.Length;
            Array.Copy(c, 0, outb, o, c.Length);
            return outb;
        }

        /// <summary>机械咔哒声，换枪用。</summary>
        static float[] Click(float vol)
        {
            var b = Buffer(55);
            var rnd = new Random(12345);
            for (int i = 0; i < b.Length; i++)
            {
                double p = (double)i / b.Length;
                // 短噪声爆发 + 低频撞击
                double noise = (rnd.NextDouble() * 2 - 1) * Math.Pow(1 - p, 6) * 0.55;
                double thud = Math.Sin(2 * Math.PI * 120 * (double)i / SR) * Math.Pow(1 - p, 9) * 0.45;
                b[i] = (float)((noise + thud) * vol);
            }
            return b;
        }

        /// <summary>心跳：两下，像真实的 lub-dub。</summary>
        static float[] Heartbeat(float vol)
        {
            int ms = 420;
            var b = Buffer(ms);
            AddThump(b, 0, vol);
            AddThump(b, SR * 150 / 1000, vol * 0.75f);
            return b;
        }

        static void AddThump(float[] b, int offset, float vol)
        {
            int n = SR * 120 / 1000;
            for (int i = 0; i < n && offset + i < b.Length; i++)
            {
                double p = (double)i / n;
                double env = Math.Min(1, p / 0.03) * Math.Pow(1 - p, 3.2);
                double f = 62 - 18 * p;   // 频率下坠更像心跳
                b[offset + i] += (float)(Math.Sin(2 * Math.PI * f * (double)i / SR) * env * vol * 0.9);
            }
        }

        /// <summary>GTA5 风格警用无线电：清脆对讲机静噪咔哒 "Chhht!" + 警用调度双音提示，清晰响亮。</summary>
        static float[] Radio(float vol)
        {
            int ms = 360;
            var b = Buffer(ms);
            var rnd = new Random(777);
            double prev = 0, hp = 0, prevIn = 0;
            for (int i = 0; i < b.Length; i++)
            {
                double t = (double)i / SR;
                double p = (double)i / b.Length;

                // 窄带对讲机白噪静噪（Chhht!）
                double white = rnd.NextDouble() * 2 - 1;
                double lp = prev * 0.65 + white * 0.35;
                prev = lp;
                hp = 0.85 * (hp + lp - prevIn);
                prevIn = lp;

                double squelchEnv = p < 0.22 ? Math.Sin(p / 0.22 * Math.PI) : (p > 0.80 ? Math.Sin((p - 0.80) / 0.20 * Math.PI) * 0.7 : 0.18);
                double tone = 0;
                // 中段加入标志性警用摩托罗拉对讲机双音 "Beep-Bop"
                if (p >= 0.24 && p <= 0.42)
                    tone = Math.Sin(2 * Math.PI * 1480 * t) * 0.55;
                else if (p >= 0.46 && p <= 0.64)
                    tone = Math.Sin(2 * Math.PI * 1120 * t) * 0.50;

                b[i] = (float)Math.Tanh((hp * squelchEnv * 1.4 + tone) * vol * 1.25);
            }
            return b;
        }

        /// <summary>手机铃：两遍短促双音。</summary>
        static float[] Ring(float vol)
        {
            var one = TwoTone(1046, 1318, 220, vol, 40);
            var gap = new float[SR * 180 / 1000];
            var outb = new float[one.Length * 2 + gap.Length];
            int o = 0;
            Array.Copy(one, 0, outb, o, one.Length); o += one.Length;
            Array.Copy(gap, 0, outb, o, gap.Length); o += gap.Length;
            Array.Copy(one, 0, outb, o, one.Length);
            return outb;
        }

        /// <summary>
        /// ctOS 黑入发起（0ms 按下 □）：清脆高频光纤脉冲 + 短促数字比特电流 "滴-兹！"，
        /// 精准落在 DualSense 1W 微扬声器最通透的 2.2–4.6kHz 甜点频段。
        /// </summary>
        static float[] CtosHackStart(float vol)
        {
            var b = Buffer(68);
            var rnd = new Random(2014);
            double phase = 0;
            double heldNoise = 0;
            for (int i = 0; i < b.Length; i++)
            {
                double p = (double)i / b.Length;
                // 前 32ms：2100→3100Hz 极速数字起跳；后半段叠一点 8kHz 量化比特电流感
                double freq = 2100.0 + 1050.0 * Math.Min(1.0, p * 2.2);
                phase += 2 * Math.PI * freq / SR;
                double env = Math.Min(1.0, p / 0.06) * Math.Pow(1.0 - p, 1.9);
                double tone = (Math.Sin(phase) * 0.72 + Math.Sin(phase * 2.0) * 0.16);

                if (i % 6 == 0) heldNoise = rnd.NextDouble() * 2.0 - 1.0; // 模拟数字量化颗粒
                double glitch = (p > 0.18 && p < 0.72) ? heldNoise * 0.24 * (1.0 - p) : 0.0;

                b[i] = (float)Math.Tanh((tone + glitch) * env * vol * 1.15);
            }
            return b;
        }

        /// <summary>ctOS 长按破解数字握手滴答（清脆短促 26ms 高频数据节拍）。</summary>
        static float[] CtosHackTick(float vol)
        {
            var b = Buffer(28);
            double phase = 0;
            for (int i = 0; i < b.Length; i++)
            {
                double p = (double)i / b.Length;
                double freq = 2650.0 + 550.0 * p;
                phase += 2 * Math.PI * freq / SR;
                double env = Math.Min(1.0, p / 0.08) * Math.Pow(1.0 - p, 2.6);
                double sig = Math.Sin(phase) * 0.78 + Math.Sin(phase * 1.5) * 0.14;
                b[i] = (float)(sig * env * vol * 0.72);
            }
            return b;
        }

        /// <summary>
        /// 《看门狗》标志性 ctOS 黑入成功解锁和弦：
        /// 极速三音阶数字琶音 G6(1568Hz) → C7(2093Hz) → F7(2794Hz) + 柔和光纤高频微闪烁，
        /// 辨识度极高、清亮通透、绝不刺耳。
        /// </summary>
        static float[] CtosHackSuccess(float vol)
        {
            int totalMs = 175;
            var b = Buffer(totalMs);
            var rnd = new Random(404);
            double[] freqs = { 1568.0, 2093.0, 2794.0 };
            int[] startsMs = { 0, 42, 84 };
            int[] dursMs   = { 54, 58, 90 };

            for (int n = 0; n < freqs.Length; n++)
            {
                int off = SR * startsMs[n] / 1000;
                int len = SR * dursMs[n] / 1000;
                double f = freqs[n];
                double phase = 0;
                for (int i = 0; i < len && off + i < b.Length; i++)
                {
                    double p = (double)i / len;
                    phase += 2 * Math.PI * f / SR;
                    double env = Math.Min(1.0, p / 0.06) * Math.Pow(1.0 - p, n == 2 ? 1.85 : 2.2);
                    // 主晶振正弦 + 清澈高次泛音，营造科技玻璃音色
                    double s = Math.Sin(phase) * 0.76 + Math.Sin(phase * 2.0) * 0.14;
                    b[off + i] += (float)(s * env * vol * (n == 2 ? 0.92 : 0.76));
                }
            }

            // 起头 24ms 加一丝极轻的光纤接入数字电流质感
            double held = 0;
            int glLen = SR * 24 / 1000;
            for (int i = 0; i < glLen && i < b.Length; i++)
            {
                if (i % 5 == 0) held = rnd.NextDouble() * 2.0 - 1.0;
                double p = (double)i / glLen;
                b[i] += (float)(held * 0.14 * (1.0 - p) * vol);
            }

            for (int i = 0; i < b.Length; i++)
                b[i] = (float)Math.Tanh(b[i] * 1.15);
            return b;
        }

        /// <summary>ctOS 权限拒绝双低音（干脆电子错误提示）。</summary>
        static float[] CtosHackFail(float vol)
        {
            return TwoTone(920, 560, 160, vol * 0.95f, 35);
        }

        /// <summary>ctOS 手机分析器 / 终端唤醒清脆滑音（落在 1.2–2.0kHz 手柄扬声器清晰区间）。</summary>
        static float[] CtosTerminalChime(double f0, double f1, int ms, float vol)
        {
            var b = Buffer(ms);
            double phase = 0;
            for (int i = 0; i < b.Length; i++)
            {
                double p = (double)i / b.Length;
                double f = f0 + (f1 - f0) * p;
                phase += 2 * Math.PI * f / SR;
                double env = Math.Min(1.0, p / 0.08) * Math.Pow(1.0 - p, 1.7);
                double s = Math.Sin(phase) * 0.80 + Math.Sin(phase * 1.5) * 0.12;
                b[i] = (float)(s * env * vol * 0.72);
            }
            return b;
        }
    }
}
