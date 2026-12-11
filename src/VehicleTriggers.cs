using System;

namespace DS5WD
{
    /// <summary>
    /// 基于 PS5《GTA 6》真机 USB 抓包（肌肉车基准）1:1 标定并拓展全车型的自适应驾驶扳机：
    ///   · 实测 PS5 真机全程使用 DualSense 原生 0x21 十段分区阻力，零扳机自震、零重刹硬顶手墙：
    ///       - 肌肉车 R2 油门实测字节：21 80 00 00 00 00 00 00 00 00 00 → Zones {0,0,0,0,0,0,0, 1, 0, 0}
    ///       - 肌肉车 L2 前进刹车实测：21 80 03 00 00 20 00 00 00 00 00 → Zones {0,0,0,0,0,0,0, 2, 1, 1}
    ///       - 肌肉车 L2 静止 / 倒车实测：05 (Off，彻底零阻力)
    ///   · 以肌肉车实测值为锚点，按车重与操控定位细微分化轿车、跑车、越野/SUV、重车、摩托与快艇，
    ///     全部保持极度克制的 1–2 级轻盈阻力，绝不顶手、绝不累手。
    /// </summary>
    public static class VehicleTriggers
    {
        public struct Profile
        {
            public string Name;
            public byte[] ThrottleZones; // 10 个行程区间阻力等级（0–3）
            public byte[] BrakeZones;    // 前进刹车 10 个行程区间阻力等级（0–3）
        }

        // ── 自动倒挡状态机（区分“前进刹车”与“静止/倒车 Off”）──
        static bool _isReversing;

        public static bool IsReversing => _isReversing;

        public static void ResetGear()
        {
            _isReversing = false;
        }

        public static void UpdateGear(bool inVehicle, float speedKmh, byte r2Depth, byte l2Depth)
        {
            if (!inVehicle || r2Depth > 22 || l2Depth < 14)
            {
                _isReversing = false;
                return;
            }
            if (speedKmh < 4.0f && l2Depth >= 18)
            {
                _isReversing = true;
            }
        }

        public static Profile For(string vehicleName)
        {
            var p = Default();
            if (string.IsNullOrEmpty(vehicleName)) return p;
            var n = vehicleName.ToLowerInvariant();

            if (n.Contains("vehicle_heavy") || n.Contains("truck") || n.Contains("bus") || n.Contains("large") || n.Contains("van"))
            {
                // 重车 / 卡车：略宽一点的 1–2 级稳重踏板脚感，依然克制不顶手
                return new Profile
                {
                    Name = "重车",
                    ThrottleZones = new byte[] { 0, 0, 0, 0, 0, 0, 1, 2, 1, 0 },
                    BrakeZones    = new byte[] { 0, 0, 0, 0, 0, 0, 1, 2, 2, 2 }
                };
            }

            if (n.Contains("vehicle_muscle") || n.Contains("muscle"))
            {
                // 肌肉车：1:1 PS5 GTA 6 真机实测字节锚点
                return new Profile
                {
                    Name = "肌肉车",
                    ThrottleZones = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 0, 0 },
                    BrakeZones    = new byte[] { 0, 0, 0, 0, 0, 0, 0, 2, 1, 1 }
                };
            }

            if (n.Contains("vehicle_speed") || n.Contains("vehicle_sport") || n.Contains("vehicle_super") || n.Contains("vehicle_agile"))
            {
                // 跑车：油门轻快，刹车前咬合提前半格（Zone 6 起柔和 1→2→1→1）
                return new Profile
                {
                    Name = "跑车",
                    ThrottleZones = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 0, 0 },
                    BrakeZones    = new byte[] { 0, 0, 0, 0, 0, 0, 1, 2, 1, 1 }
                };
            }

            if (n.Contains("vehicle_offroad") || n.Contains("suv") || n.Contains("pickup"))
            {
                // 越野 / SUV：比肌肉车略沉半档，柔和厚实
                return new Profile
                {
                    Name = "越野/SUV",
                    ThrottleZones = new byte[] { 0, 0, 0, 0, 0, 0, 1, 1, 0, 0 },
                    BrakeZones    = new byte[] { 0, 0, 0, 0, 0, 0, 0, 2, 2, 1 }
                };
            }

            if (n.Contains("bike") || n.Contains("moto") || n.Contains("vespa") || n.Contains("scooter"))
            {
                // 摩托：极轻快顺滑，几乎零阻挡
                return new Profile
                {
                    Name = "摩托",
                    ThrottleZones = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 0, 0 },
                    BrakeZones    = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 1, 0 }
                };
            }

            if (n.Contains("boat") || n.Contains("yacht") || n.Contains("jetski"))
            {
                // 快艇：柔和线性水阻微提示
                return new Profile
                {
                    Name = "快艇",
                    ThrottleZones = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 1, 0 },
                    BrakeZones    = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 1, 0 }
                };
            }

            return p;
        }

        public static Profile Default() => new Profile
        {
            Name = "轿车",
            ThrottleZones = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 0, 0 },
            BrakeZones    = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1, 1, 1 }
        };

        /// <summary>
        /// R2 油门：遵循真机 0x21 极轻分区阻力（70% 处 1 级轻柔巡航微提示，全程顺滑不顶手）。
        /// </summary>
        public static TriggerEffect Throttle(Profile p, float speedKmh, byte r2Depth)
            => BuildScaledZones(p.ThrottleZones);

        /// <summary>
        /// L2 刹车 / 倒车：完全复刻真机逻辑——静止或倒车时严格返回 0x05 Off，前进中仅给 70%–100% 柔和 1–2 级刹车脚感。
        /// </summary>
        public static TriggerEffect Brake(Profile p, byte l2Depth, float speedKmh)
        {
            if (_isReversing || speedKmh < 4.0f)
                return TriggerEffect.Off();

            return BuildScaledZones(p.BrakeZones);
        }

        static TriggerEffect BuildScaledZones(byte[] baseZones)
        {
            float scale = TriggerProfile.Intensity;
            if (scale <= 0.05f || baseZones == null || baseZones.Length < 10)
                return TriggerEffect.Off();

            var scaled = new byte[10];
            bool any = false;
            for (int i = 0; i < 10; i++)
            {
                if (baseZones[i] == 0) continue;
                int v = (int)Math.Round(baseZones[i] * scale);
                // 保持真机克制感：至少 1 级，最高不超过 3 级，绝不退化成硬顶手墙
                if (v < 1) v = 1;
                if (v > 3) v = 3;
                scaled[i] = (byte)v;
                any = true;
            }
            return any ? TriggerEffect.FeedbackZones(scaled) : TriggerEffect.Off();
        }

        public static void TickAbs(HapticEngine haptics, Profile p, byte depth, float speed, long now, ref long lastMs)
        {
        }
    }
}
