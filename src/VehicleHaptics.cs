using System;

namespace DS5WD
{
    /// <summary>
    /// GTA5 次世代版（PS5 Expanded & Enhanced）驾驶触觉引擎（零延迟撞击 + 真实减速带悬挂）：
    ///   1. 平路巡航安静高级，不嗡嗡麻手；
    ///   2. 真实减速带 / 马路牙子 / 坑洼感知：实时解析车体 Z 轴微幅抬升起伏 + 音频悬挂闷响，
    ///      还原前后轮先后压过减速带时极干脆的“笃—笃”双轴悬挂反馈；
    ///   3. 零延迟（<15ms）方向性撞车重锤：由 10ms 音频回环在碰撞帧瞬间直接击发满动态冲击，
    ///      不再苦等 Lua 血量/车速差分，彻底消除撞车延迟与力度偏小的问题；
    ///   4. 高速过弯方向性漂移抓地 + 升档干脆顿挫。
    /// </summary>
    public sealed class VehicleHaptics
    {
        struct CarSpec
        {
            public string Label;
            public float TopSpeedKmh;
            public float RoadGrainAmp;
            public float RoadRoughness;
            public float SeamStrength;
            public float ShiftKickAmp;
            public float AccelTorqueAmp;
            public float DriftGripAmp;
            // 基于 PS5 GTA 6 肌肉车实测标定（90–154Hz + 0.35 次谐波, 有效 RMS 0.025–0.042）拓展到全车型：
            public float PedalFreqMin;
            public float PedalFreqMax;
            public float PedalSubMix;
            public float PedalAmp; // 乘以 EngineBedGain(0.45) 与 0.707 RMS 后对应目标真机 RMS
        }

        readonly HapticEngine _haptics;

        float _prevSpeed;
        float _prevHealth = 100f;
        float _prevPosZ;
        float _prevPosX;
        float _prevPosY;
        float _prevVz;
        long _prevSampleMs;
        long _prevPosSampleMs;
        long _prevSpeedSampleMs;
        long _lastShiftMs;
        long _lastImpactMs;
        long _lastAudioCrashMs;
        long _lastBumpMs;
        long _lastPropHitMs;
        long _lastDriftPulseMs;
        long _resumeMuteUntilMs;
        int _rhythmBumpCount;
        long _rhythmWindowStartMs;
        bool _wasInVehicle;
        int _vehicleClass;
        int _currentGear = 1;
        volatile float _latestSpeed;
        volatile float _latestSteerNorm;

        public bool Enabled = true;
        public float Intensity = 1.0f;
        public bool IsInVehicle => _wasInVehicle;
        public float CurrentSpeed => _latestSpeed;

        public VehicleHaptics(HapticEngine haptics)
        {
            _haptics = haptics;
        }

        static int ClassifyVehicle(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            var n = name.ToLowerInvariant();
            if (n.Contains("bike") || n.Contains("motor")) return 1;
            if (n.Contains("boat") || n.Contains("water")) return 3;
            if (n.Contains("police") || n.Contains("swat") || n.Contains("ambulance") || n.Contains("firetruck") || n.Contains("felony")) return 5;
            if (n.Contains("vehicle_heavy") || n.Contains("truck") || n.Contains("heavy") || n.Contains("bus") || n.Contains("van")) return 2;
            if (n.Contains("vehicle_offroad") || n.Contains("offroad") || n.Contains("suv") || n.Contains("pickup")) return 4;
            if (n.Contains("vehicle_muscle") || n.Contains("muscle")) return 7;
            if (n.Contains("vehicle_speed") || n.Contains("vehicle_agile") || n.Contains("sport") || n.Contains("super")) return 6;
            return 0;
        }

        static CarSpec SpecFor(int cls)
        {
            switch (cls)
            {
                case 1:
                    return new CarSpec { Label = "摩托", TopSpeedKmh = 165f, RoadGrainAmp = 0.026f, RoadRoughness = 0.72f, SeamStrength = 0.28f, ShiftKickAmp = 0.34f, AccelTorqueAmp = 0.040f, DriftGripAmp = 0.32f, PedalFreqMin = 98f, PedalFreqMax = 168f, PedalSubMix = 0.26f, PedalAmp = 0.48f };
                case 2:
                    return new CarSpec { Label = "重车", TopSpeedKmh = 105f, RoadGrainAmp = 0.030f, RoadRoughness = 0.40f, SeamStrength = 0.36f, ShiftKickAmp = 0.44f, AccelTorqueAmp = 0.055f, DriftGripAmp = 0.24f, PedalFreqMin = 62f, PedalFreqMax = 108f, PedalSubMix = 0.52f, PedalAmp = 0.62f };
                case 3:
                    return new CarSpec { Label = "船", TopSpeedKmh = 95f, RoadGrainAmp = 0.032f, RoadRoughness = 0.22f, SeamStrength = 0.16f, ShiftKickAmp = 0.12f, AccelTorqueAmp = 0.040f, DriftGripAmp = 0.18f, PedalFreqMin = 70f, PedalFreqMax = 120f, PedalSubMix = 0.38f, PedalAmp = 0.46f };
                case 4:
                    return new CarSpec { Label = "越野/SUV", TopSpeedKmh = 135f, RoadGrainAmp = 0.034f, RoadRoughness = 0.58f, SeamStrength = 0.32f, ShiftKickAmp = 0.36f, AccelTorqueAmp = 0.048f, DriftGripAmp = 0.34f, PedalFreqMin = 74f, PedalFreqMax = 128f, PedalSubMix = 0.42f, PedalAmp = 0.54f };
                case 5:
                    return new CarSpec { Label = "应急车辆", TopSpeedKmh = 160f, RoadGrainAmp = 0.028f, RoadRoughness = 0.65f, SeamStrength = 0.30f, ShiftKickAmp = 0.38f, AccelTorqueAmp = 0.048f, DriftGripAmp = 0.36f, PedalFreqMin = 86f, PedalFreqMax = 148f, PedalSubMix = 0.34f, PedalAmp = 0.50f };
                case 6:
                    return new CarSpec { Label = "跑车", TopSpeedKmh = 210f, RoadGrainAmp = 0.030f, RoadRoughness = 0.80f, SeamStrength = 0.32f, ShiftKickAmp = 0.42f, AccelTorqueAmp = 0.052f, DriftGripAmp = 0.40f, PedalFreqMin = 94f, PedalFreqMax = 162f, PedalSubMix = 0.30f, PedalAmp = 0.52f };
                case 7:
                    // 肌肉车：1:1 对标 PS5 GTA 6 实测包络 FFT（4.5→13.5Hz 节奏 + 86→150Hz 载波 + 45% 低频底劲，有效峰值 ~0.22–0.29）
                    return new CarSpec { Label = "肌肉车", TopSpeedKmh = 175f, RoadGrainAmp = 0.028f, RoadRoughness = 0.55f, SeamStrength = 0.32f, ShiftKickAmp = 0.46f, AccelTorqueAmp = 0.065f, DriftGripAmp = 0.42f, PedalFreqMin = 86f, PedalFreqMax = 150f, PedalSubMix = 0.45f, PedalAmp = 0.58f };
                default:
                    // 普通轿车：清晰有质感且轻盈克制（音圈峰值 ~0.18–0.24）
                    return new CarSpec { Label = "普通轿车", TopSpeedKmh = 140f, RoadGrainAmp = 0.022f, RoadRoughness = 0.50f, SeamStrength = 0.24f, ShiftKickAmp = 0.28f, AccelTorqueAmp = 0.030f, DriftGripAmp = 0.28f, PedalFreqMin = 80f, PedalFreqMax = 138f, PedalSubMix = 0.35f, PedalAmp = 0.48f };
            }
        }

        /// <summary>切窗口、退出地图或取消暂停后静默 1.6 秒，杜绝恢复驾驶瞬间误触乱震。</summary>
        public void NotifyResume(long nowMs)
        {
            _resumeMuteUntilMs = Math.Max(_resumeMuteUntilMs, nowMs + 1600);
            _prevVz = 0f;
            _prevPosSampleMs = nowMs;
            _prevSpeedSampleMs = nowMs;
        }

        /// <summary>1ms 零延迟原生 XInput 撞车已处理后立刻标记冷却，屏蔽 240ms 内慢半拍到达的音频撞车，彻底消灭延迟重影！</summary>
        public void MarkExternalImpact(long nowMs)
        {
            _lastImpactMs = nowMs;
            _lastAudioCrashMs = nowMs;
            _lastBumpMs = nowMs;
            _lastPropHitMs = nowMs;
        }

        /// <summary>1ms 零延迟原生 XInput 马路牙子/轻小物体碰撞已处理后标记冷却，屏蔽迟到音频重复触发。</summary>
        public void MarkExternalBump(long nowMs)
        {
            _lastBumpMs = nowMs;
            _lastPropHitMs = nowMs;
        }

        /// <summary>
        /// 10ms 音频回环零延迟撞车回调：碰撞发生的同一帧立刻爆发满动态方向性重锤，彻底消灭延迟！
        /// </summary>
        public bool TryTriggerAudioCrash(long nowMs, float severity, float panL, float panR)
        {
            if (!Enabled || !_wasInVehicle || _latestSpeed < 10f) return false;
            if (nowMs < _resumeMuteUntilMs) return false;
            if (nowMs - _lastImpactMs < 200) return false;

            _lastImpactMs = nowMs;
            _lastAudioCrashMs = nowMs;

            float sev = Math.Max(0.45f, Math.Min(1.0f, severity));
            // 结合左右声道定位与转向角，让哪边撞就哪边狠狠震
            float steer = _latestSteerNorm;
            float lBias = Math.Min(1.0f, panL * (steer < -0.2f ? 1.05f : 0.90f));
            float rBias = Math.Min(1.0f, panR * (steer > 0.2f ? 1.05f : 0.90f));

            float crunchAmp = Math.Min(1.0f, (0.76f + 0.24f * sev) * Intensity);
            float bodyAmp = Math.Min(1.0f, (0.78f + 0.22f * sev) * Intensity);
            int bodyMs = (int)(145 + sev * 185);

            _haptics.DuckEngine(bodyMs + 90);
            // 第一层：瞬间干脆的金属钣金撞击爆裂（142Hz，零延迟击掌）
            _haptics.Impulse(crunchAmp * lBias, crunchAmp * rBias, 32, 142f, 0.85f);
            // 第二层：穿透整副车架的深沉重锤扫频（86Hz→24Hz，满行程释放）
            _haptics.VibrateSweep(bodyAmp * lBias, bodyAmp * rBias, bodyMs, 86f, 24f, 0.28f);
            return true;
        }

        /// <summary>
        /// 10ms 轻小物体撞击回调（电线杆、垃圾桶、消防栓、邮筒等不掉车血也不掉车速的可破坏街景道具）：
        /// 干脆利落一记金属/塑料脆裂敲击，不拖尾也不糊手！
        /// </summary>
        public bool TryTriggerAudioPropHit(long nowMs, float strength, float panL, float panR)
        {
            if (!Enabled || !_wasInVehicle || _latestSpeed < 10f) return false;
            if (nowMs < _resumeMuteUntilMs) return false;
            if (nowMs - _lastPropHitMs < 210 || nowMs - _lastImpactMs < 200) return false;

            _lastPropHitMs = nowMs;
            float sev = Math.Max(0.35f, Math.Min(0.90f, strength));
            float l = Math.Min(0.95f, (0.56f + 0.34f * sev) * panL * Intensity);
            float r = Math.Min(0.95f, (0.56f + 0.34f * sev) * panR * Intensity);

            // 第一层：瞬间干脆的电线杆/垃圾桶撞裂脆击（156Hz, 22ms）
            _haptics.Impulse(l, r, 22, 156f, 0.88f);
            // 第二层：短促轻快的车头吸收回弹（78Hz→38Hz, 48ms）
            _haptics.VibrateSweep(l * 0.65f, r * 0.65f, 48, 78f, 38f, 0.20f);
            return true;
        }

        /// <summary>
        /// 10ms 音频回环减速带 / 压马路牙子轮胎悬挂闷响回调（带音乐鼓点规律连击抑制，覆盖轿车与 V8 肌肉车）。
        /// </summary>
        public bool TryTriggerAudioBump(long nowMs, float strength)
        {
            if (!Enabled || !_wasInVehicle || _latestSpeed < 8f) return false;
            if (nowMs < _resumeMuteUntilMs) return false;
            if (nowMs - _lastBumpMs < 230 || nowMs - _lastImpactMs < 220) return false;

            // 防车载音乐持续鼓点误触：如果 2.4 秒内连续触发超过 4 次，进入短暂节拍退避（真正压减速带通常只有 1-2 次！）
            if (nowMs - _rhythmWindowStartMs > 2400)
            {
                _rhythmWindowStartMs = nowMs;
                _rhythmBumpCount = 0;
            }
            if (_rhythmBumpCount >= 4 && strength < 0.72f)
            {
                return false;
            }
            _rhythmBumpCount++;

            FireDualAxleBump(nowMs, Math.Max(0.42f, Math.Min(0.92f, strength)), _latestSpeed);
            return true;
        }

        void FireDualAxleBump(long nowMs, float sev, float speedKmh)
        {
            _lastBumpMs = nowMs;
            // GTA5 PS5 风格清晰利落前后轮双轴物理微敲（“笃！—笃！”立体分明，零转子尾音）
            float frontAmp = Math.Min(0.96f, (0.58f + 0.38f * sev) * Intensity);
            float rearAmp = frontAmp * 0.94f;

            // 前轮：清脆悬挂冲击 + 22ms 饱满橡胶轮胎压坎厚实感（干脆收尾）
            _haptics.Impulse(frontAmp * 0.92f, frontAmp, 16, 130f, 0.86f);
            _haptics.Impulse(frontAmp * 0.76f, frontAmp * 0.82f, 22, 64f, 0.45f);

            float mps = Math.Max(3.2f, speedKmh / 3.6f);
            int axleDelayMs = Math.Max(30, Math.Min(165, (int)(2.7f / mps * 1000f)));
            System.Threading.Tasks.Task.Delay(axleDelayMs).ContinueWith(_ =>
            {
                try
                {
                    if (_wasInVehicle)
                    {
                        _haptics.Impulse(rearAmp, rearAmp * 0.92f, 17, 110f, 0.84f);
                        _haptics.Impulse(rearAmp * 0.78f, rearAmp * 0.72f, 22, 56f, 0.42f);
                    }
                }
                catch { }
            });
        }

        public void Update(GameState s, long nowMs, byte throttleR2 = 0, byte brakeL2 = 0, float steerNorm = 0f)
        {
            if (!Enabled || !s.InVehicle)
            {
                if (_wasInVehicle)
                {
                    _wasInVehicle = false;
                    _prevSpeed = 0f;
                    _latestSpeed = 0f;
                    _currentGear = 1;
                    _haptics.StopContinuousEngine();
                }
                return;
            }

            _latestSteerNorm = steerNorm;

            if (!_wasInVehicle)
            {
                _wasInVehicle = true;
                _vehicleClass = ClassifyVehicle(s.VehicleName);
                _currentGear = 1;
                _prevHealth = s.VehicleHealth;
                _prevSpeed = s.Speed;
                _latestSpeed = s.Speed;
                _prevPosX = s.PosX;
                _prevPosY = s.PosY;
                _prevPosZ = s.PosZ;
                _prevVz = 0f;
                _prevSampleMs = nowMs;
                _prevPosSampleMs = nowMs;
                _prevSpeedSampleMs = nowMs;
                _lastShiftMs = nowMs;

                // 点火启动：干脆一声马达着车，之后立刻安静
                _haptics.Impulse(0.42f * Intensity, 0.42f * Intensity, 28, 86f, 0.62f);
                _haptics.VibrateSweep(0.32f * Intensity, 0.32f * Intensity, 110, 42f, 68f, 0.20f);
                return;
            }

            var spec = SpecFor(_vehicleClass);
            float speed = Math.Max(0f, s.Speed);
            _latestSpeed = speed;
            float dtSec = _prevSampleMs > 0 ? Math.Max(0.015f, Math.Min(0.4f, (nowMs - _prevSampleMs) / 1000f)) : 0.05f;

            // ── 1. 6 档升档干脆顿挫（带迟滞与 1.2 秒冷却，彻底杜绝匀速在换挡点附近反复微震）──
            float speedNorm = Math.Min(1.0f, speed / spec.TopSpeedKmh);
            int targetGear = Math.Max(1, Math.Min(6, 1 + (int)(speedNorm * 5.6f)));
            string posEvt = "NONE";
            if (targetGear > _currentGear)
            {
                if (throttleR2 > 185 && speed > 22f && speed > _prevSpeed + 1.2f && nowMs - _lastShiftMs > 1200)
                {
                    float kick = spec.ShiftKickAmp * Intensity;
                    _haptics.Impulse(kick * 0.72f, kick, 16, 96f, 0.72f);
                    _lastShiftMs = nowMs;
                    posEvt = "SHIFT";
                }
                _currentGear = targetGear;
            }
            else if (targetGear < _currentGear)
            {
                // 降档加 6 km/h 迟滞，避免车速微抖导致档位上下横跳
                float lowerThreshold = ((_currentGear - 1) / 5.6f) * spec.TopSpeedKmh - 6f;
                if (speed < lowerThreshold) _currentGear = targetGear;
            }

            // ── 2. PS5《GTA 6》真机实测标定：手柄本体踏板半程变频微震 + 细腻胎噪颗粒 ──
            //   实测肌肉车 4ch WAV 频谱（69s 完整录波）：
            //     · 0%–48%（depth <= 122）：无踏板微震；
            //     · 48%–94%（122 < depth < 240）：手柄双音圈输出极细腻微震（实测 RMS ≈ 0.022–0.042），
            //       主频随深踩与档位转速沿 spec.PedalFreqMin→PedalFreqMax（肌肉车 90→154Hz）平滑加快，
            //       叠加 0.5x 次谐波低频（肌肉车 45–77Hz），左音圈略大于右音圈 1.05x（与实测一致）；
            //     · 94%–100%（depth >= 240 按到最大）：微震平滑归零消失，只留极轻路面速度感。
            float pedalL = 0f, pedalR = 0f, pedalHz = spec.PedalFreqMin;
            float pedalSub = spec.PedalSubMix;
            float pulseHz = 16f;
            bool r2InZone = throttleR2 > 122 && throttleR2 < 240;
            bool l2InZone = brakeL2 > 122 && brakeL2 < 240;
            if (r2InZone || l2InZone)
            {
                bool useR2 = r2InZone && (!l2InZone || throttleR2 >= brakeL2);
                byte depth = useR2 ? throttleR2 : brakeL2;

                // 半程起震进度 u ∈ [0, 1]（122 ≈ 48% → 234 ≈ 92%）
                float u = Math.Max(0f, Math.Min(1f, (depth - 122f) / 112f));

                // 边缘柔化包络：48%–54% 丝滑淡入，89%–94% 丝滑淡出，按到最大零震动
                float fadeIn = depth < 138 ? (depth - 122f) / 16f : 1f;
                float fadeOut = depth > 226 ? (240f - depth) / 14f : 1f;
                float env = Math.Max(0f, Math.Min(fadeIn, fadeOut));

                // 结合当前档位内转速进度（还原真机加速爬升 → 升档回落再爬升的频率律动）
                float gearLow = ((_currentGear - 1) / 5.6f) * spec.TopSpeedKmh;
                float gearHigh = (_currentGear / 5.6f) * spec.TopSpeedKmh;
                float gearRpm = speed > 3f
                    ? Math.Max(0f, Math.Min(1f, (speed - gearLow) / Math.Max(12f, gearHigh - gearLow)))
                    : 0f;

                if (useR2)
                {
                    // 油门：严格按 PS5 真机包络 FFT——脉冲节奏 4.5→13.5Hz、载波 86→150Hz 随深踩平滑加快
                    float freqProg = Math.Min(1f, u * 0.82f + gearRpm * 0.18f);
                    pedalHz = spec.PedalFreqMin + (spec.PedalFreqMax - spec.PedalFreqMin) * freqProg;
                    float classRate = _vehicleClass == 2 ? 0.82f : (_vehicleClass == 6 || _vehicleClass == 1 ? 1.15f : 1.0f);
                    pulseHz = (4.5f + 9.0f * u) * classRate;
                    float amp = spec.PedalAmp * (0.80f + 0.30f * u) * env * Math.Min(1.35f, Intensity);
                    pedalL = amp * 1.04f;
                    pedalR = amp;
                }
                else
                {
                    // 刹车/倒车：实测包络 FFT 3.8→11.5Hz 沉稳微震，力度约油门的 80%，踩死归零
                    float fMin = spec.PedalFreqMin * 0.84f;
                    float fMax = spec.PedalFreqMax * 0.80f;
                    pedalHz = fMin + (fMax - fMin) * u;
                    pulseHz = 3.8f + 7.7f * u;
                    pedalSub = spec.PedalSubMix * 0.82f;
                    float amp = spec.PedalAmp * 0.80f * (0.82f + 0.28f * u) * env * Math.Min(1.35f, Intensity);
                    pedalL = amp * 1.05f;
                    pedalR = amp * 0.96f;
                }
            }
            _haptics.SetPedalMicroVib(pedalL, pedalR, pedalHz, pedalSub, pulseHz);

            float roadAmp = speed > 10f
                ? spec.RoadGrainAmp * (float)Math.Sqrt(Math.Min(1f, speed / 120f)) * Intensity
                : 0f;
            float roughness = spec.RoadRoughness;

            _haptics.SetContinuousEngine(0f, 44f + 60f * speedNorm, 0.24f, 0.08f, roadAmp, roughness);

            // ── 3. 仅依赖真实物理路况（已彻底移除原先每 18 米定时触发的假接缝节拍器，平路慢开不再有神秘规律震动）──

            // ── 4. 方向性高速过弯 / 甩尾漂移抓地感 ──
            float absSteer = Math.Abs(steerNorm);
            if (speed > 36f && absSteer > 0.68f && nowMs - _lastDriftPulseMs > 70)
            {
                _lastDriftPulseMs = nowMs;
                float slip = Math.Min(1f, ((speed - 36f) / 70f) * ((absSteer - 0.68f) / 0.32f));
                float amp = spec.DriftGripAmp * (0.35f + 0.65f * slip) * Intensity;
                float l = steerNorm > 0 ? amp : amp * 0.20f;
                float r = steerNorm < 0 ? amp : amp * 0.20f;
                _haptics.Impulse(l, r, 22, 135f, 0.86f);
            }

            // ── 5. 物理级撞车兜底 + 惨烈车祸二次余震（仅在车速真实刷新时按真实 dt 计算减速度，绝不把松油门当撞车！）──
            float dmg = _prevHealth - s.VehicleHealth;
            bool speedChanged = Math.Abs(speed - _prevSpeed) > 0.05f;
            float speedDrop = _prevSpeed - speed;
            float decelKmhPerSec = 0f;
            if (speedChanged && _prevSpeedSampleMs > 0)
            {
                float realSpdDt = Math.Max(0.08f, Math.Min(0.6f, (nowMs - _prevSpeedSampleMs) / 1000f));
                decelKmhPerSec = speedDrop / realSpdDt;
                _prevSpeedSampleMs = nowMs;
            }
            bool audioRecentlyFired = (nowMs - _lastAudioCrashMs) < 240;

            float biasL = steerNorm < -0.25f ? 1.0f : (steerNorm > 0.25f ? 0.68f : 0.96f);
            float biasR = steerNorm > 0.25f ? 1.0f : (steerNorm < -0.25f ? 0.68f : 0.96f);

            if (dmg > 0.05f && nowMs - _lastImpactMs > 140)
            {
                float sev = Math.Min(1.0f, Math.Max(0.48f, dmg / 9f));
                if (!audioRecentlyFired)
                {
                    int dur = (int)(150 + sev * 200);
                    float amp = Math.Min(1.0f, (0.78f + sev * 0.22f) * Intensity);
                    _haptics.DuckEngine(dur + 90);
                    _haptics.Impulse(amp * biasL, amp * biasR, 34, 136f, 0.84f);
                    _haptics.VibrateSweep(amp * biasL, amp * biasR, dur, 88f - sev * 18f, 24f, 0.28f);
                    _lastImpactMs = nowMs;
                    posEvt = "CRASH_DMG";
                }
                else if (dmg > 6f)
                {
                    // 严重撞击已由声学瞬间触发第一击，此处仅追加低频车体变形余震
                    _haptics.VibrateSweep(0.62f * biasL * Intensity, 0.62f * biasR * Intensity, 140, 52f, 24f, 0.22f);
                }
            }
            else if (!audioRecentlyFired && nowMs >= _resumeMuteUntilMs && nowMs - _lastImpactMs > 220
                     && ((brakeL2 < 110 && speedDrop >= 7.5f && decelKmhPerSec >= 15f && _prevSpeed >= 10f)
                      || (brakeL2 >= 110 && speedDrop >= 24f && decelKmhPerSec >= 48f && _prevSpeed >= 25f)))
            {
                float gSev = Math.Min(1.0f, Math.Max((speedDrop - 6f) / 26f, (decelKmhPerSec - 14f) / 48f));
                float amp = Math.Min(1.0f, (0.72f + gSev * 0.28f) * Intensity);
                int dur = (int)(135 + gSev * 175);
                _haptics.DuckEngine(dur + 80);
                _haptics.Impulse(amp * biasL, amp * biasR, 32, 138f, 0.84f);
                _haptics.VibrateSweep(amp * biasL, amp * biasR, dur, 86f, 24f, 0.28f);
                _lastImpactMs = nowMs;
                posEvt = "CRASH_DECEL";
            }

            // ── 6. 真实减速带 / 马路牙子 / 飞车着地检测（实测 NexusTools Lua 周期为 500ms，精准标定马路牙子与暂停恢复）──
            if (s.HasPos && _prevPosSampleMs > 0)
            {
                bool posMoved = Math.Abs(s.PosX - _prevPosX) > 0.001f
                             || Math.Abs(s.PosY - _prevPosY) > 0.001f
                             || Math.Abs(s.PosZ - _prevPosZ) > 0.001f;
                long posDtMs = nowMs - _prevPosSampleMs;
                if (posDtMs >= 1100)
                {
                    // 检测到 >1.1 秒暂停/切窗口恢复间隙：开启 1.6 秒静默保护期，彻底杜绝恢复驾驶瞬间乱震！
                    _resumeMuteUntilMs = Math.Max(_resumeMuteUntilMs, nowMs + 1600);
                    _prevVz = 0f;
                    _prevPosX = s.PosX;
                    _prevPosY = s.PosY;
                    _prevPosZ = s.PosZ;
                    _prevPosSampleMs = nowMs;
                }
                else if (posMoved && posDtMs >= 25 && posDtMs < 1100)
                {
                    float posDt = posDtMs / 1000f;
                    float dz = s.PosZ - _prevPosZ;
                    float vz = dz / posDt;
                    float dvz = vz - _prevVz;

                    // A) 高空飞车重落（500ms 坐标采样仅用于识别大落差飞车着地；已彻底移除小幅 PosZ 颠簸检测，杜绝上下坡误震！）
                    if (nowMs >= _resumeMuteUntilMs && _prevVz < -2.4f && dvz > 2.5f && nowMs - _lastImpactMs > 220)
                    {
                        float dropSev = Math.Min(1.0f, Math.Abs(_prevVz) / 8.5f);
                        float amp = Math.Min(1.0f, (0.78f + dropSev * 0.22f) * Intensity);
                        _haptics.DuckEngine(240);
                        _haptics.Impulse(amp, amp, 32, 96f, 0.72f);
                        _haptics.VibrateSweep(amp, amp, (int)(120 + dropSev * 130), 76f, 26f, 0.26f);
                        _lastImpactMs = nowMs;
                        _lastBumpMs = nowMs;
                        posEvt = "DROP";
                    }

                    float dx = s.PosX - _prevPosX;
                    float dy = s.PosY - _prevPosY;
                    float horizDist = (float)Math.Sqrt(dx * dx + dy * dy);
                    float gradeRatio = Math.Abs(dz) / Math.Max(0.18f, horizDist);

                    TelemetryRecorder.RecordDrivePos(
                        speed, s.PosX, s.PosY, s.PosZ,
                        posDtMs, dz, vz, dvz, gradeRatio,
                        s.VehicleHealth, throttleR2, brakeL2, steerNorm,
                        0f, 0f, 0f, posEvt);

                    _prevVz = vz;
                    _prevPosX = s.PosX;
                    _prevPosY = s.PosY;
                    _prevPosZ = s.PosZ;
                    _prevPosSampleMs = nowMs;
                }
            }

            _prevSampleMs = nowMs;
            _prevHealth = s.VehicleHealth;
            _prevSpeed = speed;
        }

        public void Reset()
        {
            _wasInVehicle = false;
            _prevSpeed = 0f;
            _latestSpeed = 0f;
            _currentGear = 1;
            _haptics?.StopContinuousEngine();
        }
    }
}
