using System;

namespace DS5WD
{
    /// <summary>
    /// 对标 GTA5 次世代版（PS5 Expanded & Enhanced）的自适应驾驶扳机：
    ///   · 油门 R2：从行程前段（~4%）即有真实汽车踏板回位脚感，彻底消除“前半段松垮无阻力”；
    ///              随踩踏深度平滑线性增阻，重卡/肌肉车沉稳、跑车/摩托轻快，高速巡航自动微松不累手；
    ///   · 刹车 / 倒车 L2：内置自动倒挡状态机——停车时按 L2 或刹停后继续按住 L2 自动切为“轻柔倒车油门”，
    ///              彻底消除倒车时 L2 顶手过重的问题；高速前进重刹时才介入线性液压阻力与 ABS 弹脚脉动。
    /// </summary>
    public static class VehicleTriggers
    {
        public struct Profile
        {
            public string Name;
            public byte ThrottleStart;   // 油门起始咬合点（极小空行程，告别松垮）
            public byte ThrottleBase;    // 前段轻踩基准脚感
            public byte ThrottleForce;   // 满油门渐进最大阻力
            public byte BrakeFreeTravel; // 刹车前段轻行程
            public byte BrakeForce;      // 高速刹车液压最大阻力
            public byte ReverseForce;    // 倒车 L2 轻柔油门阻力
            public byte AbsFreq;         // ABS 扳机脉动频率（Hz）
            public byte AbsStrength;     // ABS 扳机脉动强度（1-63）
            public bool WheelspinBuzz;   // 肌肉车/跑车低速地板油后轮打滑微颤
        }

        // ── 自动倒挡状态机（区分“前进急刹”与“原地/刹停后倒车”）──
        static bool _isReversing;

        public static bool IsReversing => _isReversing;

        public static void ResetGear()
        {
            _isReversing = false;
        }

        /// <summary>
        /// 每帧更新倒挡判定：
        ///   · 踩油门 R2 或松开 L2 → 退出倒挡；
        ///   · 车速低于 4.0 km/h 时按住 L2（无论是原地起步倒车，还是刹停后继续按着 L2 切倒挡）→ 锁定倒挡！
        /// </summary>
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
                p.Name = "重车";
                p.ThrottleStart = 8;
                p.ThrottleBase = 88;
                p.ThrottleForce = 185;
                p.BrakeFreeTravel = 24;
                p.BrakeForce = 210;
                p.ReverseForce = 68;
                p.AbsFreq = 26;
                p.AbsStrength = 32;
                p.WheelspinBuzz = false;
                return p;
            }

            if (n.Contains("vehicle_muscle") || n.Contains("muscle"))
            {
                p.Name = "肌肉车";
                p.ThrottleStart = 10;
                p.ThrottleBase = 80;
                p.ThrottleForce = 172;
                p.BrakeFreeTravel = 22;
                p.BrakeForce = 195;
                p.ReverseForce = 62;
                p.AbsFreq = 34;
                p.AbsStrength = 36;
                p.WheelspinBuzz = true;
                return p;
            }

            if (n.Contains("vehicle_speed") || n.Contains("vehicle_sport") || n.Contains("vehicle_super") || n.Contains("vehicle_agile"))
            {
                p.Name = "跑车";
                p.ThrottleStart = 10;
                p.ThrottleBase = 68;
                p.ThrottleForce = 148;
                p.BrakeFreeTravel = 16;
                p.BrakeForce = 215;
                p.ReverseForce = 56;
                p.AbsFreq = 46;
                p.AbsStrength = 40;
                p.WheelspinBuzz = true;
                return p;
            }

            if (n.Contains("vehicle_offroad") || n.Contains("suv") || n.Contains("pickup"))
            {
                p.Name = "越野/SUV";
                p.ThrottleStart = 10;
                p.ThrottleBase = 78;
                p.ThrottleForce = 165;
                p.BrakeFreeTravel = 24;
                p.BrakeForce = 190;
                p.ReverseForce = 64;
                p.AbsFreq = 30;
                p.AbsStrength = 32;
                p.WheelspinBuzz = false;
                return p;
            }

            if (n.Contains("bike") || n.Contains("motor"))
            {
                p.Name = "摩托";
                p.ThrottleStart = 12;
                p.ThrottleBase = 52;
                p.ThrottleForce = 112;
                p.BrakeFreeTravel = 16;
                p.BrakeForce = 148;
                p.ReverseForce = 44;
                p.AbsFreq = 54;
                p.AbsStrength = 26;
                p.WheelspinBuzz = false;
                return p;
            }

            if (n.Contains("police") || n.Contains("ambulance") || n.Contains("fire") || n.Contains("emergency"))
            {
                p.Name = "应急车辆";
                p.ThrottleStart = 10;
                p.ThrottleBase = 74;
                p.ThrottleForce = 160;
                p.BrakeFreeTravel = 18;
                p.BrakeForce = 205;
                p.ReverseForce = 58;
                p.AbsFreq = 42;
                p.AbsStrength = 36;
                p.WheelspinBuzz = true;
                return p;
            }

            return p;
        }

        static Profile Default()
        {
            return new Profile
            {
                Name = "普通轿车",
                ThrottleStart = 10,
                ThrottleBase = 66,
                ThrottleForce = 142,
                BrakeFreeTravel = 20,
                BrakeForce = 178,
                ReverseForce = 54,
                AbsFreq = 36,
                AbsStrength = 30,
                WheelspinBuzz = false,
            };
        }

        /// <summary>
        /// GTA6 风格硬件级两段式油门 R2（使用 DualSense 原生 0x21 十段式分区反馈，零延迟）：
        ///   · 第一段（0%–50% 行程，区间 0–4）：稳健顺滑的城市巡航踏板脚感（绝不松垮，久按不累）；
        ///   · 分段台阶（50% 位置，区间 5）：清晰的二段增阻台阶，手指能明确摸出“巡航 → 地板油加速”的界线；
        ///   · 第二段（50%–100% 行程，区间 5–9）：扎实渐进的急加速推力（随车型分化，重车/肌肉车更沉，摩托更轻快）；
        ///   · 大马力肌肉车/跑车低速地板油起步，叠加轻微轮胎失抓打滑微颤。
        /// </summary>
        public static TriggerEffect Throttle(Profile p, float speedKmh, byte r2Depth)
        {
            float scale = TriggerProfile.Intensity;

            if (p.WheelspinBuzz && speedKmh > 4f && speedKmh < 36f && r2Depth > 232)
            {
                byte buzzStr = (byte)Math.Max(14, Math.Min(30, (int)(20 * scale)));
                return TriggerEffect.VibrationAfterResistance(28, buzzStr, 190);
            }

            // 按车型打造 GTA6 风格清晰可辨的“两段式物理卡口油门”（0x21 硬件十区零延迟）：
            //   · [0..3] 第一段巡航区（0%–40% 行程）：丝滑稳健的轻阻巡航脚感（1→2），轻松控速不累手；
            //   · [4]    二段门槛台阶墙（~45% 行程）：突然跃升 +5 个硬件力级（6→8），手指稳稳顶在巡航上限处，清晰可摸；
            //   · [5]    突破回落槽（~55% 行程）：踩穿门槛后瞬降回落，带来明确“咯噔越过卡口”的机械突破感；
            //   · [6..9] 第二段地板油加速区（60%–100% 行程）：扎实渐进增阻（5→8），越踩推背感越强！
            float speedFactor = speedKmh < 25f ? 1.0f : (speedKmh > 155f ? 0.88f : 1.0f - 0.12f * ((speedKmh - 25f) / 130f));
            float mult = scale * speedFactor;

            bool isHeavy = p.ThrottleBase >= 80;
            bool isLight = p.ThrottleBase <= 55;

            byte c1 = ClampZone((int)Math.Round((isHeavy ? 2.0f : 1.0f) * mult), 1, 3);
            byte c2 = ClampZone((int)Math.Round((isHeavy ? 2.6f : (isLight ? 1.4f : 2.0f)) * mult), c1, 3);
            // 清晰高对比二段台阶墙：比一段巡航高出 4–5 档硬件力级，手指绝不会错过！
            byte wall = ClampZone((int)Math.Round((isHeavy ? 8.0f : (isLight ? 6.2f : 7.4f)) * mult), (byte)Math.Min(8, c2 + 4), 8);
            // 踩穿门槛后的轻微泄力槽（制造真实两段式“咯噔突破”段落感）
            byte notch = ClampZone((int)Math.Round((wall - 2.6f)), (byte)(c2 + 1), (byte)Math.Max(c2 + 1, wall - 2));
            byte s2a = ClampZone((int)Math.Round((isHeavy ? 6.0f : (isLight ? 4.2f : 5.2f)) * mult), notch, 7);
            byte s2b = ClampZone((int)Math.Round((isHeavy ? 7.0f : (isLight ? 5.2f : 6.2f)) * mult), s2a, 8);
            byte s2c = ClampZone((int)Math.Round((isHeavy ? 8.0f : (isLight ? 6.0f : 7.2f)) * mult), s2b, 8);
            byte s2d = ClampZone((int)Math.Round((isHeavy ? 8.0f : (isLight ? 6.8f : 8.0f)) * mult), s2c, 8);

            var zones = new byte[] { c1, c1, c2, c2, wall, notch, s2a, s2b, s2c, s2d };
            return TriggerEffect.FeedbackZones(zones);
        }

        static byte ClampZone(int v, int min, int max)
            => (byte)(v < min ? min : (v > max ? max : v));

        /// <summary>
        /// 智能区分刹车与倒车的 L2 扳机：
        ///   · 倒车态（IsReversing=true）：切换为轻柔舒适的倒车油门（45–68 轻阻，绝不触发重刹或 ABS）；
        ///   · 前进刹车态：阻力随当前车速与踩踏深度双因子渐变（低速轻柔、高速扎实），急刹高速时介入 ABS 弹脚脉动。
        /// </summary>
        public static TriggerEffect Brake(Profile p, byte depth, float speedKmh)
        {
            float scale = TriggerProfile.Intensity;

            if (_isReversing)
            {
                float revCurve = 0.78f + 0.22f * (depth / 255f);
                byte revForce = (byte)Math.Max(34, Math.Min(82, (int)(p.ReverseForce * revCurve * scale)));
                return TriggerEffect.ContinuousResistance(12, revForce);
            }

            // 仅在高速前进急刹时触发 ABS 弹脚脉动
            if (depth > 182 && speedKmh > 26f)
            {
                byte absStr = (byte)Math.Max(24, Math.Min(48, (int)(p.AbsStrength * 1.15f * scale)));
                byte absStart = (byte)Math.Max(18, (int)p.BrakeFreeTravel);
                return TriggerEffect.VibrationAfterResistance(p.AbsFreq, absStr, absStart);
            }

            // 前进刹车力度随车速动态缩放：极低速轻柔不顶手，中高速提供清晰液压制动力
            float speedScale = speedKmh < 6f ? 0.36f
                             : (speedKmh < 35f ? 0.36f + 0.44f * ((speedKmh - 6f) / 29f)
                             : 0.80f + 0.20f * Math.Min(1f, (speedKmh - 35f) / 95f));

            float t = depth <= p.BrakeFreeTravel
                ? 0f
                : (depth - p.BrakeFreeTravel) / (float)(255 - p.BrakeFreeTravel);
            byte force = (byte)Math.Max(44, Math.Min(210, (int)(p.BrakeForce * speedScale * (0.58f + 0.42f * t) * scale)));
            byte startPos = (byte)Math.Max(14, (int)p.BrakeFreeTravel);
            return TriggerEffect.ContinuousResistance(startPos, force);
        }

        public static void TickAbs(HapticEngine haptics, Profile p, byte depth, float speed, long now, ref long lastMs)
        {
        }
    }
}
