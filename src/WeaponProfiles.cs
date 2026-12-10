using System;
using System.Collections.Generic;

namespace DS5WD
{
    /// <summary>
    /// 8 档清晰可辨的武器击发原型（索尼第一方手感分层 + 天然兼容整合包新武器）。
    /// </summary>
    public enum WeaponArchetype
    {
        Unarmed = 0,
        LightPistol,      // 1. 轻型 / 消音手枪（P9mm, PX4, 1911, M8-M）
        HeavyPistol,      // 2. 重手枪 / 左轮（沙鹰 D50, R33, .357）
        Smg,              // 3. 高速冲锋枪（Vector, SMG-11, MP5, M1SMG, R2000）
        AssaultRifle,     // 4. 全自动突击步枪（AK-47, 416, 417, ACR, Goblin, OCP-11）
        Lmg,              // 5. 轻机枪 / 重火力连发（U100）
        Shotgun,          // 6. 霰弹枪（M1014, SG-590, D12, RSG-12, ACS-12）
        PrecisionSniper,  // 7. 精准狙击步枪（SVD, SR-25, ACE）
        HeavyOrdnance     // 8. 重型反器材 / 榴弹（M107 巴雷特, G106, GL-94）
    }

    public static class WeaponArchetypes
    {
        public static WeaponArchetype Classify(string weaponName)
        {
            if (string.IsNullOrWhiteSpace(weaponName)) return WeaponArchetype.Unarmed;
            var n = weaponName.ToLowerInvariant();

            // 8. 重型反器材 / 榴弹（优先匹配，防止被 sniper/rifle 抢先截胡）
            if (n.Contains("grenade") || n.Contains("launcher") || n.Contains("g106") || n.Contains("gl94")
                || n.Contains("m107") || n.Contains("destroyer") || n.Contains("barrett") || n.Contains("rpg"))
                return WeaponArchetype.HeavyOrdnance;

            // 7. 精准狙击步枪
            if (n.Contains("sniper") || n.Contains("svd") || n.Contains("sr25") || n.Contains("sr-25") || n.Contains(".ace"))
                return WeaponArchetype.PrecisionSniper;

            // 6. 霰弹枪（含整合包 M590 / SG90 等）
            if (n.Contains("shotgun") || n.Contains("m1014") || n.Contains("sg590") || n.Contains("m590")
                || n.Contains("sg90") || n.Contains("d12") || n.Contains("rsg12") || n.Contains("acs12")
                || n.Contains("spas") || n.Contains("piledriver"))
                return WeaponArchetype.Shotgun;

            // 5. 轻机枪 / 重火力连发
            if (n.Contains("u100") || n.Contains("lmg") || n.Contains("machinegun") || n.Contains("minigun") || n.Contains("gatling"))
                return WeaponArchetype.Lmg;

            // 3. 高速冲锋枪
            if (n.Contains("smg") || n.Contains("mp5") || n.Contains("mp7") || n.Contains("ump")
                || n.Contains("p90") || n.Contains("vector") || n.Contains("r2000") || n.Contains("pdw"))
                return WeaponArchetype.Smg;

            // 4. 全自动突击步枪（含整合包 HK416SpecOps / ACR2010 等）
            if (n.Contains("assault") || n.Contains("rifle") || n.Contains("ak47") || n.Contains("416")
                || n.Contains("417") || n.Contains("acr") || n.Contains("goblin") || n.Contains("ocp11")
                || n.Contains("scar") || n.Contains("m4a1"))
                return WeaponArchetype.AssaultRifle;

            // 2. 重手枪 / 左轮（含整合包 ULC Gold D50 / MP-412 REX / R-33B）
            if (n.Contains("d50") || n.Contains("deagle") || n.Contains("r33") || n.Contains("r-33")
                || n.Contains("357") || n.Contains("mp412") || n.Contains("mp-412") || n.Contains("rex")
                || n.Contains("revolver") || n.Contains("magnum"))
                return WeaponArchetype.HeavyPistol;

            // 1. 轻型 / 消音手枪
            if (n.Contains("pistol") || n.Contains("1911") || n.Contains("p9mm") || n.Contains("px4")
                || n.Contains("m8m") || n.Contains("glock") || n.Contains("g17") || n.Contains("handgun"))
                return WeaponArchetype.LightPistol;

            return WeaponArchetype.AssaultRifle;
        }
    }

    /// <summary>
    /// 扳机手感模型：
    ///   0 ──── TakeUp ──── Break ──── 238
    ///   │ 自由行程 │  阻力区  │ 释放后 │
    /// </summary>
    public sealed class TriggerProfile
    {
        public string Name = "";
        public WeaponArchetype Archetype = WeaponArchetype.Unarmed;

        /// <summary>自由行程结束位置 0-238。扣到这儿开始有阻力。</summary>
        public byte TakeUp = 40;

        /// <summary>断点位置 0-238。扣到这儿阻力消失 = 击发。</summary>
        public byte Break = 70;

        /// <summary>阻力区力度 0-255。</summary>
        public byte Force = 170;

        /// <summary>连发震动频率（仅全自动）。0 表示用阻力墙模式。</summary>
        public byte BuzzFreq = 0;

        /// <summary>连发震动强度 0-63。</summary>
        public byte BuzzStrength = 0;

        /// <summary>全自动持续连发时的单发射击间隔（毫秒）。0 表示半自动。</summary>
        public int FireIntervalMs = 0;

        // ── L2 瞄准扳机按武器重量独立分层（手枪极轻顺滑 vs 步枪扎实 vs 狙击/重武器沉稳）──
        public byte AimTakeUp = 36;
        public byte AimBreak = 92;
        public byte AimForce = 85;

        public bool FullAuto => BuzzFreq > 0;

        /// <summary>整体力度倍率，由 config.ini 控制。</summary>
        public static float Intensity = 1.0f;

        public TriggerEffect Build()
        {
            if (BuzzFreq == 0 && Force == 0) return TriggerEffect.Off();

            if (FullAuto)
            {
                // 对标《使命召唤 COD》：全自动武器拉满真实机械连发反推力，手指能摸到清晰的枪机撞击节奏
                float boost = 2.15f;
                byte strength = (byte)Math.Max(22, Math.Min(63, (int)(BuzzStrength * Intensity * boost)));
                byte freq = (byte)Math.Max(14, Math.Min(110, (int)BuzzFreq));
                return TriggerEffect.VibrationAfterResistance(freq, strength, TakeUp);
            }

            byte force = (byte)Math.Max(40, Math.Min(255, (int)(Force * Intensity)));
            return TriggerEffect.ResistanceSection(TakeUp, Break, force);
        }
    }

    /// <summary>
    /// 8 档武器原型的自适应扳机档案（兼容所有原版武器及后续扩展武器包）。
    /// </summary>
    public static class WeaponProfiles
    {
        static TriggerProfile P(WeaponArchetype arch, string name,
                                byte takeUp, byte breakPoint, byte force,
                                byte aimTakeUp, byte aimBreak, byte aimForce,
                                byte buzzFreq = 0, byte buzzStrength = 0, int fireIntervalMs = 0)
        {
            return new TriggerProfile
            {
                Archetype = arch,
                Name = name,
                TakeUp = takeUp,
                Break = breakPoint,
                Force = force,
                AimTakeUp = aimTakeUp,
                AimBreak = aimBreak,
                AimForce = aimForce,
                BuzzFreq = buzzFreq,
                BuzzStrength = buzzStrength,
                FireIntervalMs = fireIntervalMs
            };
        }

        static readonly TriggerProfile _unarmed = P(WeaponArchetype.Unarmed, "空手", 0, 0, 0, 0, 0, 0);

        // 8 个标杆级物理扳机原型（对标 COD + 最后生还者 Part I/II：L2 重量差与 R2 机械击发拉到极致）
        static readonly Dictionary<WeaponArchetype, TriggerProfile> _archetypes = new Dictionary<WeaponArchetype, TriggerProfile>
        {
            // 1. 轻型/消音手枪（TLOU 风格）：L2 极轻顺滑，R2 干脆清脆二道火扳机墙
            [WeaponArchetype.LightPistol]     = P(WeaponArchetype.LightPistol,     "轻型手枪",       22, 54, 198,  20, 62,  48),
            // 2. 重手枪/左轮（TLOU 风格）：L2 扎实偏沉，R2 极硬重扳机墙+长行程
            [WeaponArchetype.HeavyPistol]     = P(WeaponArchetype.HeavyPistol,     "重型手枪/左轮",  18, 90, 245,  28, 86,  98),
            // 3. 高速冲锋枪（COD 风格）：L2 轻快灵巧，R2 高频极速反推（~830 RPM）
            [WeaponArchetype.Smg]             = P(WeaponArchetype.Smg,             "高速冲锋枪",     26, 48, 0,    24, 74,  76,  46, 24, 72),
            // 4. 全自动突击步枪（COD 风格 AK47等）：L2 沉稳厚重明显区别于手枪，R2 强劲中频机械连发顶手（~600 RPM）
            [WeaponArchetype.AssaultRifle]    = P(WeaponArchetype.AssaultRifle,    "突击步枪",       30, 56, 0,    34, 102, 134, 28, 29, 100),
            // 5. 轻机枪（COD 风格）：L2 沉重托举，R2 低频暴力持续震颤（~520 RPM）
            [WeaponArchetype.Lmg]             = P(WeaponArchetype.Lmg,             "轻机枪",         34, 62, 0,    40, 118, 165, 22, 31, 115),
            // 6. 霰弹枪（TLOU 风格）：L2 厚重稳枪，R2 满级深重扳机墙
            [WeaponArchetype.Shotgun]         = P(WeaponArchetype.Shotgun,         "霰弹枪",         42, 104, 250, 36, 110, 150),
            // 7. 精准狙击步枪（TLOU 风格）：L2 屏息稳枪厚实阻力，R2 清晰比赛级“一点即发”断点
            [WeaponArchetype.PrecisionSniper] = P(WeaponArchetype.PrecisionSniper, "精准狙击枪",     30, 66, 178,  42, 124, 168),
            // 8. 重型反器材/榴弹：L2 极沉，R2 满级长行程重击发墙
            [WeaponArchetype.HeavyOrdnance]   = P(WeaponArchetype.HeavyOrdnance,   "重型狙击/榴弹",  46, 114, 255, 46, 132, 188),
        };

        // 保留已知原版武器键名与中英文显示名（供配置器与日志展示）
        static readonly Dictionary<string, (string Zh, string En)> _names =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Pistols.P9mm"] = ("P9mm [轻型手枪]", "P9mm [Light Pistol]"),
                ["Pistols.PX4"] = ("PX4 [轻型手枪]", "PX4 Storm [Light Pistol]"),
                ["Pistols.1911"] = ("M1911 [轻型手枪]", "M1911 [Light Pistol]"),
                ["Pistols.1911.SpecOps"] = ("消音 1911 [轻型手枪]", "M1911 Spec Ops [Light Pistol]"),
                ["Pistols.M8M"] = ("M8-M [轻型手枪]", "M8-M [Light Pistol]"),
                ["Pistols.M8M.Sig_Chrome"] = ("M8-M 铬 [轻型手枪]", "M8-M Chrome [Light Pistol]"),
                ["Pistols.R33"] = ("R33 左轮 [重型手枪]", "R33 Revolver [Heavy Pistol]"),
                ["Pistols.357REX"] = (".357 左轮 [重型手枪]", ".357 REX [Heavy Pistol]"),
                ["Pistols.D50"] = ("沙漠之鹰 [重型手枪]", "D-50 Desert Eagle [Heavy Pistol]"),
                ["ARPistol"] = ("AP 手枪 [轻型手枪]", "AP Pistol [Light Pistol]"),
                ["SMGs.M1SMG"] = ("M1 SMG [冲锋枪]", "M1 SMG [SMG]"),
                ["SMGs.SMG11"] = ("SMG-11 [冲锋枪]", "SMG-11 [SMG]"),
                ["SMGs.MP5"] = ("MP5 [冲锋枪]", "MP5 [SMG]"),
                ["SMGs.Vector45ACP"] = ("Vector .45 [冲锋枪]", "Vector .45 [SMG]"),
                ["SMGs.R2000"] = ("R2000 [冲锋枪]", "R2000 [SMG]"),
                ["AssaultRifles.AK47"] = ("AK-47 [突击步枪]", "AK-47 [Assault Rifle]"),
                ["AssaultRifles.416"] = ("416 [突击步枪]", "416 [Assault Rifle]"),
                ["AssaultRifles.417"] = ("417 [突击步枪]", "417 [Assault Rifle]"),
                ["AssaultRifles.ACR"] = ("ACR [突击步枪]", "ACR [Assault Rifle]"),
                ["AssaultRifles.Goblin"] = ("Goblin [突击步枪]", "Goblin [Assault Rifle]"),
                ["AssaultRifles.OCP11"] = ("OCP-11 [突击步枪]", "OCP-11 [Assault Rifle]"),
                ["AssaultRifles.U100"] = ("U100 [轻机枪]", "U100 [LMG]"),
                ["Shotguns.M1014"] = ("M1014 [霰弹枪]", "M1014 [Shotgun]"),
                ["Shotguns.SG590"] = ("SG-590 [霰弹枪]", "SG-590 [Shotgun]"),
                ["Shotguns.D12"] = ("D12 [霰弹枪]", "D12 [Shotgun]"),
                ["Shotguns.RSG12"] = ("RSG-12 [霰弹枪]", "RSG-12 [Shotgun]"),
                ["Shotguns.ACS12"] = ("ACS-12 [霰弹枪]", "ACS-12 [Shotgun]"),
                ["SniperRifles.SVD"] = ("SVD [精准狙击]", "SVD [Precision Sniper]"),
                ["SniperRifles.SR25"] = ("SR-25 [精准狙击]", "SR-25 [Precision Sniper]"),
                ["SniperRifles.SR25.JordiSniper"] = ("约尔迪狙击 [精准狙击]", "Jordi Sniper [Precision Sniper]"),
                ["SniperRifles.ACE"] = ("ACE [精准狙击]", "ACE [Precision Sniper]"),
                ["SniperRifles.M107"] = ("M107 巴雷特 [重型反器材]", "M107 Barrett [Heavy Ordnance]"),
                ["GrenadeLauncher.G106"] = ("G106 榴弹 [重型榴弹]", "G106 Launcher [Heavy Ordnance]"),
                ["GrenadeLauncher.GL94"] = ("GL-94 榴弹 [重型榴弹]", "GL-94 Launcher [Heavy Ordnance]"),
            };

        public static TriggerProfile ForArchetype(WeaponArchetype arch)
            => _archetypes.TryGetValue(arch, out var p) ? p : _unarmed;

        public static TriggerProfile For(string itemName)
        {
            var arch = WeaponArchetypes.Classify(itemName);
            return ForArchetype(arch);
        }

        public static int Count => _archetypes.Count;
        public static IEnumerable<string> KnownKeys => _names.Keys;
        public static TriggerProfile Unarmed => _unarmed;

        public static string DisplayName(string key, bool english)
        {
            if (string.IsNullOrEmpty(key)) return english ? "Unarmed" : "空手";
            if (_names.TryGetValue(key, out var pair)) return english ? pair.En : pair.Zh;
            var p = For(key);
            return p?.Name ?? key;
        }
    }

    /// <summary>
    /// 瞄准扳机（L2）：随 8 档武器重量自动分化（手枪轻巧顺滑 vs 步枪扎实 vs 狙击/重武器沉稳）。
    /// </summary>
    public static class AimTrigger
    {
        public static byte TakeUp = 40;
        public static byte Break = 100;
        public static byte Force = 85;

        public static TriggerEffect Build(bool aiming)
        {
            if (!aiming) return TriggerEffect.Off();
            byte f = (byte)Math.Max(15, Math.Min(255, Force * TriggerProfile.Intensity));
            return TriggerEffect.ResistanceSection(TakeUp, Break, f);
        }

        public static TriggerEffect BuildForWeapon(TriggerProfile profile, bool aiming)
        {
            if (!aiming || profile == null || profile.Archetype == WeaponArchetype.Unarmed)
                return TriggerEffect.Off();

            // 将配置里的 AimForce / 85f 作为用户偏好倍率，叠加到武器原型自身重量上
            float userScale = Math.Max(0.4f, Math.Min(2.0f, Force / 85f)) * TriggerProfile.Intensity;
            byte f = (byte)Math.Max(20, Math.Min(245, profile.AimForce * userScale));
            return TriggerEffect.ResistanceSection(profile.AimTakeUp, profile.AimBreak, f);
        }
    }
}
