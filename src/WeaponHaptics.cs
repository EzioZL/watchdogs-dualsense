using System;
using System.Threading.Tasks;

namespace DS5WD
{
    /// <summary>
    /// 索尼第一方 / COD MW / Returnal 风格细腻枪械 HD 触觉：
    ///   绝不靠超量低频方波硬堆“轰隆感”，而是用未削波的 3 层物理微结构让手掌摸清枪械机械动作：
    ///     1. 0–14ms  击针/火药膛口爆裂微瞬态（185–265Hz 高脆冲击，干净利落）；
    ///     2. 4–55ms  紧致短促的推掌后坐扫频（左手护木承托 + 右手握把主后坐，不糊不闷）；
    ///     3. 45–210ms 清晰的金属套筒/枪机复进“咔哒”（传统转子马达根本做不出来的细腻机械感）。
    /// </summary>
    public sealed class WeaponHaptics
    {
        readonly HapticEngine _haptics;

        /// <summary>整体强度倍率。</summary>
        public float Intensity = 1.0f;

        long _lastFireMs = long.MinValue / 2;
        string _lastWeapon = "";

        public WeaponHaptics(HapticEngine haptics)
        {
            _haptics = haptics;
        }

        /// <summary>开火：按 8 档武器原型输出细腻不削波的 3 层物理机械触觉。</summary>
        public void Fire(string weaponKey, byte r2Pressure, long nowMs)
        {
            var fp = FireProfiles.For(weaponKey);
            if (fp == null) return;

            float scale = Intensity;
            bool rapid = (nowMs - _lastFireMs) < 130 && _lastWeapon == weaponKey;

            // 连发时略微收紧时长，确保每一发颗粒清清楚楚、绝不糊成一团转子嗡嗡声！
            float rapidDurScale = rapid ? 0.78f : 1.0f;
            float rapidAmpScale = rapid ? 0.88f : 1.0f;

            // ── 第 1 层：锚定 Foster 音圈 78–120Hz 物理峰值区的满幅瞬间击发冲击（有劲且干脆！）──
            float crackR = Math.Min(1.0f, fp.CrackAmp * scale);
            float crackL = crackR * 0.76f;
            _haptics.Impulse(crackL, crackR, fp.CrackMs, fp.CrackHz, 0.72f);

            // ── 第 2 层：紧致饱满的推掌后坐扫频（急起急停、零转子马达拖尾）──
            float l = Math.Min(0.95f, fp.RecoilL * scale * rapidAmpScale);
            float r = Math.Min(1.0f, fp.RecoilR * scale * rapidAmpScale);
            int dur = Math.Max(32, (int)(fp.RecoilMs * rapidDurScale));
            _haptics.VibrateSweep(l, r, dur, fp.RecoilHz, fp.RecoilEndHz, fp.Harmonic2);

            // ── 第 3 层：大口径/霰弹/重狙专属的短沉低频尾震（仅单发重武器）──
            if (fp.LowTail && !rapid)
            {
                int tailDelay = Math.Max(18, dur / 2);
                Task.Delay(tailDelay).ContinueWith(_ =>
                {
                    try
                    {
                        _haptics.VibrateSweep(l * 0.42f, r * 0.50f, 72,
                                              Math.Max(42f, fp.RecoilEndHz), Math.Max(28f, fp.RecoilEndHz * 0.65f), 0.14f);
                    }
                    catch { }
                });
            }

            // ── 第 4 层：细腻的金属套筒/枪机复进“咔哒”（高频微弹，PS5 细腻感核心）──
            if (!rapid || !fp.SustainedOverlap)
            {
                ScheduleRearm(fp, scale);
            }

            _lastFireMs = nowMs;
            _lastWeapon = weaponKey;
        }

        void ScheduleRearm(FireProfile fp, float scale)
        {
            int delay = fp.RearmDelayMs;
            float amp = Math.Min(0.56f, fp.RearmAmp * scale);
            float hz = fp.RearmHz;

            Task.Delay(delay).ContinueWith(_ =>
            {
                try
                {
                    // 用 15ms 干脆高频物理冲击模拟套筒/枪机金属碰撞，手掌清晰摸到机械回弹
                    _haptics.Impulse(amp * 0.40f, amp, 15, hz, 0.90f);
                }
                catch { }
            });
        }

        /// <summary>空仓：极短干涩的金属空击“咔”。</summary>
        public void DryFire()
        {
            _haptics.Impulse(0.10f, 0.26f, 10, 340f, 0.95f);
        }

        /// <summary>换弹（对标 COD / TLOU）：三段清脆金属物理机械冲击（退匣 → 拍入锁紧 → 拉栓上膛）。</summary>
        public void Reload(string weaponKey)
        {
            var fp = FireProfiles.For(weaponKey);
            float scale = Intensity;

            // 1. 弹匣滑出（左手干脆机械轻扣）
            _haptics.Impulse(0.42f * scale, 0.18f * scale, 16, 230f, 0.88f);

            // 2. 新弹匣拍入（双手清脆结实“咔哒”锁紧）
            Task.Delay(330).ContinueWith(_ =>
            {
                try { _haptics.Impulse(0.56f * scale, 0.64f * scale, 22, 165f, 0.86f); } catch { }
            });

            // 3. 拉枪机上膛（右手清脆金属复位撞击）
            int boltDelay = fp != null && fp.RearmDelayMs > 140 ? 960 : 720;
            float boltAmp = fp != null && fp.RearmDelayMs > 140 ? 0.68f : 0.52f;

            Task.Delay(boltDelay).ContinueWith(_ =>
            {
                try
                {
                    _haptics.Impulse(boltAmp * 0.45f * scale, boltAmp * scale, 18, 255f, 0.92f);
                }
                catch { }
            });
        }
    }
}
