using System;
using System.Collections.Generic;

namespace DS5WD
{
    /// <summary>
    /// 8 档武器原型的 HD 触觉击发档案（严格按索尼 DualSense Foster 线性音圈 70–120Hz 物理 G 力峰值区调校）：
    ///   · 为什么之前 230Hz 感觉不到劲？因为线性音圈位移随频率平方衰减，230Hz 物理推力只有 85Hz 的几分之一！
    ///   · 对标《使命召唤》《最后生还者》PS5：主击发精准打在 75–118Hz 峰值推力区 + 瞬间起峰 + 急停阻尼，
    ///     既有实打实的劲道，又彻底避免 130ms 拖尾转子马达感，最后补一记 260–320Hz 高频金属枪机复位！
    /// </summary>
    public sealed class FireProfile
    {
        public string Name = "";
        public WeaponArchetype Archetype = WeaponArchetype.Unarmed;

        // ── 第 1 层：主击发峰值推力瞬态（精准锚定 Foster VCA 78–120Hz 黄金 G 力区）──
        public float CrackAmp = 0.92f;
        public float CrackHz = 102f;
        public int CrackMs = 26;

        // ── 第 2 层：紧致强力的推掌后坐（不拖尾、满动态）──
        public float RecoilL = 0.62f;
        public float RecoilR = 0.92f;
        public int RecoilMs = 52;
        public float RecoilHz = 112f;
        public float RecoilEndHz = 56f;
        public float Harmonic2 = 0.22f;

        // ── 第 3 层：高频金属套筒/枪机复进“咔哒”（PS5 细腻机械质感）──
        public int RearmDelayMs = 66;
        public float RearmAmp = 0.44f;
        public float RearmHz = 285f;

        public bool MetallicClick = false;
        public bool LowTail = false;
        public bool SustainedOverlap = false;
        public float Charge = 1.0f;

        public static FireProfile Of(WeaponArchetype arch, string name, float charge,
                                     float crackAmp, float crackHz, int crackMs,
                                     float startHz, float endHz, int recoilMs,
                                     float rearmAmp, int rearmDelay, float rearmHz,
                                     bool metallic = false, bool lowTail = false,
                                     bool overlap = false, float harmonic2 = 0.22f)
        {
            float r = Math.Min(1.0f, 0.72f + charge * 0.18f);
            float l = r * 0.72f;

            return new FireProfile
            {
                Archetype = arch,
                Name = name,
                Charge = charge,
                CrackAmp = crackAmp,
                CrackHz = crackHz,
                CrackMs = crackMs,
                RecoilL = l,
                RecoilR = r,
                RecoilMs = recoilMs,
                RecoilHz = startHz,
                RecoilEndHz = endHz,
                Harmonic2 = harmonic2,
                RearmAmp = rearmAmp,
                RearmDelayMs = rearmDelay,
                RearmHz = rearmHz,
                MetallicClick = metallic,
                LowTail = lowTail,
                SustainedOverlap = overlap
            };
        }
    }

    public static class FireProfiles
    {
        static readonly Dictionary<WeaponArchetype, FireProfile> _archetypes = new Dictionary<WeaponArchetype, FireProfile>
        {
            // 1. 轻型 / 消音手枪：清脆利落有打手感，套筒回弹清晰
            [WeaponArchetype.LightPistol] = FireProfile.Of(
                WeaponArchetype.LightPistol, "轻型手枪", 0.90f,
                crackAmp: 0.92f, crackHz: 118f, crackMs: 22,
                startHz: 122f, endHz: 68f, recoilMs: 46,
                rearmAmp: 0.48f, rearmDelay: 60, rearmHz: 295f,
                metallic: true, harmonic2: 0.20f),

            // 2. 重手枪 / 左轮：凶猛厚重击掌 + 金属回响
            [WeaponArchetype.HeavyPistol] = FireProfile.Of(
                WeaponArchetype.HeavyPistol, "重型手枪/左轮", 1.40f,
                crackAmp: 1.00f, crackHz: 94f, crackMs: 30,
                startHz: 102f, endHz: 46f, recoilMs: 68,
                rearmAmp: 0.56f, rearmDelay: 96, rearmHz: 320f,
                metallic: true, lowTail: true, harmonic2: 0.24f),

            // 3. 高速冲锋枪：紧凑强力连拍，颗粒干爽不发闷
            [WeaponArchetype.Smg] = FireProfile.Of(
                WeaponArchetype.Smg, "高速冲锋枪", 0.88f,
                crackAmp: 0.88f, crackHz: 124f, crackMs: 18,
                startHz: 128f, endHz: 74f, recoilMs: 34,
                rearmAmp: 0.34f, rearmDelay: 42, rearmHz: 305f,
                overlap: true, harmonic2: 0.18f),

            // 4. 全自动突击步枪（AK-47 / 416 / ACR）：扎实硬朗后坐 + 清晰机械连发节奏
            [WeaponArchetype.AssaultRifle] = FireProfile.Of(
                WeaponArchetype.AssaultRifle, "突击步枪", 1.28f,
                crackAmp: 0.98f, crackHz: 102f, crackMs: 25,
                startHz: 108f, endHz: 52f, recoilMs: 56,
                rearmAmp: 0.46f, rearmDelay: 70, rearmHz: 280f,
                metallic: true, overlap: true, harmonic2: 0.22f),

            // 5. 轻机枪：沉重强悍连拍，不糊手
            [WeaponArchetype.Lmg] = FireProfile.Of(
                WeaponArchetype.Lmg, "轻机枪", 1.45f,
                crackAmp: 1.00f, crackHz: 88f, crackMs: 28,
                startHz: 96f, endHz: 44f, recoilMs: 66,
                rearmAmp: 0.48f, rearmDelay: 82, rearmHz: 260f,
                lowTail: true, overlap: true, harmonic2: 0.24f),

            // 6. 霰弹枪：满级双掌猛推 + 清晰泵动金属上膛
            [WeaponArchetype.Shotgun] = FireProfile.Of(
                WeaponArchetype.Shotgun, "霰弹枪", 1.72f,
                crackAmp: 1.00f, crackHz: 82f, crackMs: 34,
                startHz: 90f, endHz: 34f, recoilMs: 92,
                rearmAmp: 0.56f, rearmDelay: 175, rearmHz: 270f,
                metallic: true, lowTail: true, harmonic2: 0.26f),

            // 7. 精准狙击步枪：极强干脆猛击 + 清晰拉栓回弹
            [WeaponArchetype.PrecisionSniper] = FireProfile.Of(
                WeaponArchetype.PrecisionSniper, "精准狙击枪", 1.60f,
                crackAmp: 1.00f, crackHz: 88f, crackMs: 32,
                startHz: 98f, endHz: 38f, recoilMs: 82,
                rearmAmp: 0.52f, rearmDelay: 215, rearmHz: 315f,
                metallic: true, lowTail: true, harmonic2: 0.24f),

            // 8. 重型反器材 / 榴弹：穿透全掌的最高规格冲击
            [WeaponArchetype.HeavyOrdnance] = FireProfile.Of(
                WeaponArchetype.HeavyOrdnance, "重型狙击/榴弹", 1.92f,
                crackAmp: 1.00f, crackHz: 72f, crackMs: 38,
                startHz: 82f, endHz: 28f, recoilMs: 112,
                rearmAmp: 0.58f, rearmDelay: 265, rearmHz: 280f,
                metallic: true, lowTail: true, harmonic2: 0.28f),
        };

        static readonly FireProfile _default = _archetypes[WeaponArchetype.AssaultRifle];

        public static FireProfile For(string weaponName)
        {
            var arch = WeaponArchetypes.Classify(weaponName);
            if (arch == WeaponArchetype.Unarmed) return _default;
            return _archetypes.TryGetValue(arch, out var fp) ? fp : _default;
        }

        public static FireProfile ForArchetype(WeaponArchetype arch)
            => _archetypes.TryGetValue(arch, out var fp) ? fp : _default;

        public static int Count => _archetypes.Count;
    }
}
