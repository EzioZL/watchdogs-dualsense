using System;
using System.Collections.Generic;

namespace DS5WD
{
    // Main-thread state. A controller prediction is provisional until the bridge updates.
    public sealed class AmmoWeaponIdentifier
    {
        Dictionary<string, int> _lastSample;
        Dictionary<string, int> _prev = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string _lastWheelPos = "";

        public string LockedWeapon { get; private set; } = "Pistols.1911";
        public long LockedAtMs { get; private set; }
        public int Confidence { get; private set; }

        public void Predict(string key, long nowMs)
        {
            if (string.IsNullOrEmpty(key)) return;
            LockedWeapon = key;
            LockedAtMs = nowMs;
            Confidence = 1;
            _lastWheelPos = "";
        }

        public void ResetSamples()
        {
            _lastSample = null;
            _prev.Clear();
            _lastWheelPos = "";
        }

        public static int ChannelCount(Dictionary<string, int> table)
        {
            int n = 0;
            if (table != null)
                foreach (var k in table.Keys)
                    if (k is "pistol" or "smg" or "ar" or "shotgun" or "sniper" or "gl") n++;
            return n;
        }

        /// <summary>
        /// 将轮盘槽位映射为对应的武器原型代表名。
        /// 《看门狗 1》真实武器轮盘 4 个主方向为枪械槽，4 个斜向为道具/黑客槽：
        ///   Top=手枪 · Right=突击步枪/冲锋枪 · Bottom=狙击枪/榴弹 · Left=霰弹枪
        /// </summary>
        public static string WeaponFromWheelPos(string wheelPos)
        {
            if (string.IsNullOrWhiteSpace(wheelPos)) return "";
            switch (wheelPos.Trim().ToLowerInvariant())
            {
                case "top":         return "Pistols.1911";
                case "right":       return "AssaultRifles.AK47";
                case "bottom":      return "SniperRifles.SVD";
                case "left":        return "Shotguns.M1014";
                case "topright":    return ""; // 道具/投掷物槽位
                case "bottomright": return ""; // 道具/投掷物槽位
                case "bottomleft":  return ""; // 道具/投掷物槽位
                case "topleft":     return ""; // 黑客技能槽位
                default:            return "";
            }
        }

        /// <summary>将 6 类弹药键（pistol/smg/ar/shotgun/sniper/gl）映射为武器原型代表名。</summary>
        static string WeaponFromAmmoKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            switch (key.ToLowerInvariant())
            {
                case "pistol":  return "Pistols.1911";
                case "smg":     return "SMGs.MP5";
                case "ar":      return "AssaultRifles.AK47";
                case "shotgun": return "Shotguns.M1014";
                case "sniper":  return "SniperRifles.SVD";
                case "gl":      return "GrenadeLauncher.G106";
                default:        return WeaponIds.NameOf(key);
            }
        }

        /// <summary>同步轮盘实时选枪状态（零延迟切枪）。</summary>
        public void UpdateWheelPos(string wheelPos, long nowMs)
        {
            if (string.IsNullOrWhiteSpace(wheelPos) || wheelPos == "Invalid") return;
            if (string.Equals(wheelPos, _lastWheelPos, StringComparison.OrdinalIgnoreCase)) return;

            _lastWheelPos = wheelPos;
            string mapped = WeaponFromWheelPos(wheelPos);
            if (!string.IsNullOrEmpty(mapped))
            {
                LockedWeapon = mapped;
                LockedAtMs = nowMs;
                Confidence = 3;
            }
        }

        /// <summary>只采用近期游戏输入后单个类别的变化，忽略换档或读档时的批量变化。</summary>
        public void Update(Dictionary<string, int> current, long nowMs, bool firedRecently)
        {
            if (current == null || current.Count == 0 || ReferenceEquals(current, _lastSample)) return;
            _lastSample = current;

            if (_prev.Count == 0)
            {
                _prev = new Dictionary<string, int>(current, StringComparer.OrdinalIgnoreCase);
                return;
            }

            string hitKey = null;
            int drops = 0;

            foreach (var kv in current)
            {
                if (kv.Key.Equals("battery", StringComparison.OrdinalIgnoreCase)
                    || kv.Key.Equals("frag", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!_prev.TryGetValue(kv.Key, out int old)) continue;
                int drop = old - kv.Value;
                if (drop > 0 && WeaponFromAmmoKey(kv.Key).Length > 0)
                {
                    drops++;
                    hitKey = kv.Key;
                }
            }

            if (drops == 1 && firedRecently && !(Confidence == 3 && nowMs == LockedAtMs))
            {
                string name = WeaponFromAmmoKey(hitKey);
                if (!string.IsNullOrEmpty(name))
                {
                    LockedWeapon = name;
                    LockedAtMs = nowMs;
                    Confidence = 5;
                }
            }

            _prev = new Dictionary<string, int>(current, StringComparer.OrdinalIgnoreCase);
        }

        public TriggerProfile Profile
            => string.IsNullOrEmpty(LockedWeapon)
               ? WeaponProfiles.Unarmed
               : WeaponProfiles.For(LockedWeapon);

        public string Describe()
            => string.IsNullOrEmpty(LockedWeapon) ? "空手" : $"{WeaponProfiles.For(LockedWeapon).Name} (置信 {Confidence})";
    }

    public static class WeaponIds
    {
        static readonly Dictionary<string, string> _map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["pistol"] = "Pistols.1911",
            ["smg"] = "SMGs.MP5",
            ["ar"] = "AssaultRifles.AK47",
            ["shotgun"] = "Shotguns.M1014",
            ["sniper"] = "SniperRifles.SVD",
            ["gl"] = "GrenadeLauncher.G106",
            ["2269372494"] = "Pistols.P9mm",
            ["879325179"]  = "Pistols.PX4",
            ["3058031154"] = "Pistols.1911",
            ["1317933865"] = "Pistols.1911.SpecOps",
            ["4108766496"] = "Pistols.M8M",
            ["3084233886"] = "Pistols.R33",
            ["700442068"]  = "Pistols.357REX",
            ["1152216775"] = "Pistols.D50",
            ["1236846365"] = "AssaultRifles.AK47",
            ["633170941"]  = "AssaultRifles.416",
            ["3514256628"] = "Shotguns.M1014",
            ["56535471"]   = "SniperRifles.SVD",
            ["3745523832"] = "SniperRifles.M107",
            ["2234429577"] = "GrenadeLauncher.G106",
        };

        public static string NameOf(string id) => _map.TryGetValue(id, out var n) ? n : "";
        public static int Count => _map.Count;
    }
}
