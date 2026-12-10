using System;

namespace DS5WD
{
    /// <summary>
    /// 无 mod 模式下的情境推断：只靠声音和操作猜"现在发生了什么"。
    ///
    /// 灯条状态直接受这个影响。
    /// 诚实地说：这是猜的，不如读取游戏状态准，
    /// 但比什么都不做强得多。
    /// </summary>
    public sealed class ContextInference
    {
        readonly AudioLoopback _audio;

        // 平滑后的各项指标
        float _sustainedLoud;   // 持续大音量（枪战/爆炸）
        float _quietRun;        // 长时间安静

        public LightState Suggested { get; private set; } = LightState.Idle;

        /// <summary>是否处于交火中（推断）。</summary>
        public bool InCombat { get; private set; }

        /// <summary>最近一次开火时间。</summary>
        public long LastFireMs { get; private set; } = long.MinValue / 2;

        public ContextInference(AudioLoopback audio)
        {
            _audio = audio;
        }

        public void OnFire(long nowMs)
        {
            LastFireMs = nowMs;
        }

        public void Update(long nowMs)
        {
            if (_audio == null || !_audio.IsRunning) return;

            float bass = _audio.BassEnergy;
            float trans = _audio.TransientStrength;

            // 持续大低频 = 爆炸/枪战环境
            _sustainedLoud = _sustainedLoud * 0.9f + bass * 0.1f;

            // 最近 3 秒内有开火，或持续大低频 → 交火
            bool recentFire = nowMs - LastFireMs < 3000;
            bool loudCombat = _sustainedLoud > 0.35f && trans > 0.2f;

            InCombat = recentFire || loudCombat;

            // 长期安静 → 回到待机
            if (!InCombat)
            {
                _quietRun += 1;
                if (_quietRun > 90) { }
            }
            else
            {
                _quietRun = 0;
            }

            Suggested = InCombat ? LightState.Combat : LightState.Idle;
        }
    }
}
