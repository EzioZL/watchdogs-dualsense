using System;

namespace DS5WD
{
    /// <summary>
    /// 音频驱动触觉：把游戏声音的低频能量变成手柄振动。
    ///
    /// 这是"完全不需要 mod"路线的引擎。
    /// 原理：索尼自己就是用音频生成触觉的——
    ///   撞击在音频里是低频瞬态，
    ///   引擎在音频里是持续低频，
    ///   脚步是短促中低频。
    /// 所以不需要知道游戏内部状态，听声音就够了。
    /// </summary>
    public sealed class AudioHaptics
    {
        readonly HapticEngine _haptics;
        readonly AudioLoopback _audio;

        // 平滑与限幅
        float _level;
        long _lastBigPulseMs;
        long _lastExplosionMs;
        readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>总强度倍率。用户可调。</summary>
        public float Intensity = 1.0f;

        /// <summary>最小振动间隔，防止糊成一片。</summary>
        public int MinPulseGapMs = 40;

        /// <summary>低于这个能量就完全不震（过滤底噪）。</summary>
        public float NoiseFloor = 0.06f;

        /// <summary>低频转触觉的频率映射（低频声 → 触觉频率）。</summary>
        public float HapticBaseHz = 110f;

        public AudioHaptics(HapticEngine haptics, AudioLoopback audio)
        {
            _haptics = haptics;
            _audio = audio;
        }

        public bool Enabled = true;

        /// <summary>开枪或驾车期间压制通用音频瞬态，避免把枪声/车载音乐叠成震动（真爆炸仍生效）。</summary>
        public volatile bool SuppressGeneralTransient = false;

        /// <summary>当前在车内时提高爆炸探测门槛，彻底防止车载音乐低音鼓点误触发震动。</summary>
        public volatile bool InVehicle = false;

        /// <summary>刚扔出手雷或刚黑入路障/蒸汽管的增敏截止时间（毫秒）。</summary>
        public long BoostedExplosionWindowUntilMs;

        public void Update(long nowMs)
        {
            if (!Enabled || _audio == null || !_audio.IsRunning) return;

            float bass = _audio.BassEnergy;
            float trans = _audio.TransientStrength;
            float spike = _audio.BassSpikeRatio;

            // ── 0. 相对突增爆炸探测器（车内与步行均校验绝对低频/瞬态能量，彻底杜绝响亮脚步或车载音乐误触发 520ms 爆炸扫频！）──
            bool inBoostWindow = nowMs < BoostedExplosionWindowUntilMs;
            float spikeThreshold = inBoostWindow ? 2.6f : (InVehicle ? 7.8f : 4.2f);
            bool trueBoomEnergy = inBoostWindow || (InVehicle ? (bass > 0.42f && trans > 0.40f) : (bass > 0.30f && trans > 0.28f));
            bool absoluteBoom = !InVehicle && bass > 0.58f && trans > 0.38f;

            if (((spike >= spikeThreshold && trueBoomEnergy) || absoluteBoom) && nowMs - _lastExplosionMs > 380)
            {
                _lastExplosionMs = nowMs;
                _lastBigPulseMs = nowMs;

                float sev = Math.Min(1.0f, Math.Max(0.68f, (spike / 5.5f)) * Intensity);
                float panL = 0.65f + 0.35f * _audio.LeftEnergy;
                float panR = 0.65f + 0.35f * _audio.RightEnergy;

                // 爆炸瞬间压低背景引擎，爆发脆裂冲击 + 520ms 震撼立体声深低频滚雷（线性满动态输出！）
                _haptics.DuckEngine(380);
                _haptics.Impulse(Math.Min(1f, sev * panL), Math.Min(1f, sev * panR), 36, 155f, 0.86f);
                _haptics.VibrateSweep(Math.Min(1f, sev * panL), Math.Min(1f, sev * panR),
                                      (int)(360 + sev * 180), 86f, 24f, 0.28f);
                return;
            }

            // 底噪门限（只处理日常低频瞬态，绝不产生吵手的持续底噪）
            if (bass < NoiseFloor)
            {
                _level *= 0.85f;
                return;
            }

            float norm = (bass - NoiseFloor) / (1f - NoiseFloor);
            if (norm < 0) norm = 0;
            if (norm > 1) norm = 1;
            _level = _level * 0.55f + norm * 0.45f;

            // ── 1. 普通瞬态：近距离碰撞/砸击 → 干脆不发闷的微扫频脉冲（车内与刚开枪时避让，防止叠成转子马达）──
            if (!SuppressGeneralTransient && trans > 0.32f && nowMs - _lastBigPulseMs > 130)
            {
                _lastBigPulseMs = nowMs;

                float amp = Math.Min(0.62f, trans * Intensity * 0.65f);
                float freq = Math.Max(48f, HapticBaseHz * (1.25f - trans * 0.6f));
                float l = amp * (0.65f + 0.35f * _audio.LeftEnergy);
                float r = amp * (0.65f + 0.35f * _audio.RightEnergy);

                _haptics.Impulse(l * 0.85f, r * 0.90f, 24, freq * 1.3f, 0.72f);
                _haptics.VibrateSweep(l * 0.72f, r * 0.78f, (int)(45 + trans * 55), freq, Math.Max(34f, freq * 0.55f), 0.16f);
            }
        }
    }
}
