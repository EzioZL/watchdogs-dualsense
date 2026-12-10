using System;

namespace DS5WD
{
    /// <summary>
    /// 无 mod 模式下的扳机推断。
    ///
    /// 没有游戏数据，但手柄自己会告诉我们玩家怎么扣扳机。
    /// 从扣压节奏反推武器类别，再套用对应的扳机指纹。
    ///
    /// 这是"测谎"而不是"读心"：不读游戏，只读玩家的手。
    /// </summary>
    public sealed class TriggerInference
    {
        // 扣压记录
        readonly System.Collections.Generic.List<float> _intervals =
            new System.Collections.Generic.List<float>();

        long _lastFireMs = long.MinValue / 2;
        long _lastLongPullMs = long.MinValue / 2;
        bool _wasPressed;

        /// <summary>推断出的武器类别。</summary>
        public InferredWeapon Current { get; private set; } = InferredWeapon.Unknown;

        /// <summary>推断置信度 0-1。低于 0.4 时用通用手感。</summary>
        public float Confidence { get; private set; }

        /// <summary>最近一次推断变化的时间。</summary>
        public long LastChangeMs { get; private set; }

        public enum InferredWeapon
        {
            Unknown,
            Pistol,      // 单发慢扣
            Rifle,       // 单发中速、扣得深
            SMG,         // 连发快扣
            Shotgun,     // 沉重长扣
            Sniper,      // 极慢、极长、极深
            LMG          // 持续长连发
        }

        /// <summary>每次 R2 扣到底时调用。</summary>
        public void OnFire(long nowMs, byte pressure)
        {
            float interval = (nowMs - _lastFireMs) / 1000f;
            _lastFireMs = nowMs;

            if (interval > 0.02f && interval < 3.0f)
            {
                _intervals.Add(interval);
                if (_intervals.Count > 12) _intervals.RemoveAt(0);
            }

            Reclassify(nowMs, pressure);
        }

        /// <summary>每帧喂入扳机压力，用于检测"长按扣压"（狙击/霰弹的慢扣）。</summary>
        public void OnPressure(byte r2, long nowMs)
        {
            bool pressed = r2 > 180;

            if (pressed && !_wasPressed)
            {
                _lastLongPullMs = nowMs;
            }
            _wasPressed = pressed;
        }

        void Reclassify(long nowMs, byte pressure)
        {
            if (_intervals.Count < 3)
            {
                Confidence = 0.2f;
                return;
            }

            // 最近几发的平均间隔
            int n = Math.Min(6, _intervals.Count);
            float sum = 0;
            for (int i = _intervals.Count - n; i < _intervals.Count; i++) sum += _intervals[i];
            float avg = sum / n;

            // 最短间隔（判断是否连发）
            float min = float.MaxValue;
            for (int i = _intervals.Count - n; i < _intervals.Count; i++)
                if (_intervals[i] < min) min = _intervals[i];

            var w = InferredWeapon.Unknown;
            float conf = 0.5f;

            if (min < 0.12f)
            {
                // 极快连发
                w = avg < 0.10f ? InferredWeapon.LMG : InferredWeapon.SMG;
                conf = Math.Min(0.9f, 0.6f + (0.12f - min) * 3f);
            }
            else if (avg < 0.22f)
            {
                w = InferredWeapon.SMG;
                conf = 0.7f;
            }
            else if (avg < 0.65f)
            {
                // 中速：步枪或手枪，看扣压深度
                w = pressure > 240 ? InferredWeapon.Rifle : InferredWeapon.Pistol;
                conf = 0.6f;
            }
            else if (avg < 1.4f)
            {
                w = InferredWeapon.Rifle;
                conf = 0.6f;
            }
            else
            {
                // 很慢：狙击或霰弹
                w = pressure > 240 ? InferredWeapon.Sniper : InferredWeapon.Shotgun;
                conf = 0.55f;
            }

            if (w != Current)
            {
                Current = w;
                LastChangeMs = nowMs;
                Confidence = conf;
            }
            else
            {
                // 同类反复触发，置信度爬升
                Confidence = Math.Min(0.95f, Confidence + 0.08f);
            }
        }

        /// <summary>把推断结果映射到扳机指纹。</summary>
        public TriggerProfile ToProfile()
        {
            if (Confidence < 0.4f) return WeaponProfiles.For("");

            switch (Current)
            {
                case InferredWeapon.Pistol: return WeaponProfiles.For("Pistols.P9mm");
                case InferredWeapon.Rifle: return WeaponProfiles.For("AssaultRifles.AK47");
                case InferredWeapon.SMG: return WeaponProfiles.For("SMGs.MP5");
                case InferredWeapon.Shotgun: return WeaponProfiles.For("Shotguns.M1014");
                case InferredWeapon.Sniper: return WeaponProfiles.For("SniperRifles.M107");
                case InferredWeapon.LMG: return WeaponProfiles.For("LMGs.M249");
                default: return WeaponProfiles.For("");
            }
        }

        /// <summary>长时间不开火后衰减回未知。</summary>
        public void Decay(long nowMs)
        {
            if (nowMs - _lastFireMs > 12000)
            {
                _intervals.Clear();
                Current = InferredWeapon.Unknown;
                Confidence = 0;
            }
        }

        public string Describe()
        {
            if (Current == InferredWeapon.Unknown) return "未推断";
            return $"{Current} ({Confidence:P0})";
        }
    }
}
