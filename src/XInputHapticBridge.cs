using System;

namespace DS5WD
{
    /// <summary>
    /// 索尼第一方级 XInput 物理震动 → DualSense HD 线性音圈零延迟转译器（<2ms 内核直达！）。
    ///
    /// 核心价值：
    ///   《看门狗1》游戏物理引擎在压马路牙子、压减速带、撞飞电线杆/垃圾桶、近战甩棍命中敌人、
    ///   重撞车、爆炸等瞬间，会以 <2ms 延迟直接调用 XInputSetState 向虚拟 Xbox 手柄发送精确物理震动。
    ///   本模块拦截该零延迟信号，但绝不粗暴播放廉价的转子马达嗡嗡声，而是按当前游戏场景实时翻译成
    ///   清脆、有层次、零拖尾的 DualSense HD 音圈冲击与微纹理，并自动通知音频通道退让，彻底消灭延迟与重影！
    /// </summary>
    public sealed class XInputHapticBridge
    {
        readonly HapticEngine _haptics;
        readonly object _lock = new object();

        byte _prevLarge;
        byte _prevSmall;
        long _lastPulseMs;
        long _lastTextureMs;
        long _lastCrashMs;
        bool _loggedFirstSignal;
        bool _meleePeakArmed = true;
        long _lastMeleePeakMs;

        public bool Enabled = true;
        public float Intensity = 1.0f;

        /// <summary>收到了至少一次来自游戏的真实 XInput 震动反馈。</summary>
        public bool HasReceivedGameFeedback => _loggedFirstSignal;

        public XInputHapticBridge(HapticEngine haptics)
        {
            _haptics = haptics;
        }

        public void Reset()
        {
            lock (_lock)
            {
                _prevLarge = 0;
                _prevSmall = 0;
                _meleePeakArmed = true;
            }
        }

        public void OnFeedback(
            byte large, byte small, long nowMs,
            bool playable, bool inVehicle, bool isMeleeWindow, bool firedRecently,
            float steerNorm, float speedKmh,
            Action<long> onVehicleCrashHandled = null,
            Action<long> onVehicleBumpHandled = null)
        {
            if (!Enabled || _haptics == null) return;

            lock (_lock)
            {
                if (!_loggedFirstSignal && (large > 0 || small > 0))
                {
                    _loggedFirstSignal = true;
                    Console.WriteLine($"原生震动：已接通游戏 <2ms 零延迟 XInput 物理反馈（首次 L={large} S={small}）");
                }

                if (!playable)
                {
                    _prevLarge = large;
                    _prevSmall = small;
                    return;
                }

                int dLarge = large - _prevLarge;
                int dSmall = small - _prevSmall;
                _prevLarge = large;
                _prevSmall = small;

                if (!isMeleeWindow && large < 12 && small < 12) return;
                if (isMeleeWindow && large < 6 && small < 6)
                {
                    _meleePeakArmed = true;
                    return;
                }

                // 步行开枪期间完全让位给 8 档定制武器 HD 音圈后坐力，绝不叠加成转子马达
                if (!inVehicle && firedRecently) return;

                if (inVehicle)
                {
                    HandleVehicleFeedback(large, small, dLarge, dSmall, nowMs, steerNorm, speedKmh, onVehicleCrashHandled, onVehicleBumpHandled);
                }
                else
                {
                    HandleOnFootFeedback(large, small, dLarge, dSmall, nowMs, isMeleeWindow);
                }
            }
        }

        void HandleVehicleFeedback(
            byte large, byte small, int dLarge, int dSmall, long nowMs,
            float steerNorm, float speedKmh,
            Action<long> onVehicleCrashHandled,
            Action<long> onVehicleBumpHandled)
        {
            float lBias = steerNorm < -0.22f ? 1.0f : (steerNorm > 0.22f ? 0.72f : 0.96f);
            float rBias = steerNorm > 0.22f ? 1.0f : (steerNorm < -0.22f ? 0.72f : 0.96f);

            // 1. 重撞车 / 高速硬撞 / 飞车着地（Large 突跃至 >=140）
            if (large >= 140 && dLarge >= 32 && nowMs - _lastCrashMs >= 160)
            {
                _lastCrashMs = nowMs;
                _lastPulseMs = nowMs;
                onVehicleCrashHandled?.Invoke(nowMs);

                float sev = Math.Min(1.0f, Math.Max(0.48f, (large - 110f) / 145f));
                float crunchAmp = Math.Min(1.0f, (0.74f + 0.26f * sev) * Intensity);
                float bodyAmp = Math.Min(1.0f, (0.76f + 0.24f * sev) * Intensity);
                int bodyMs = (int)(140 + sev * 165);

                _haptics.DuckEngine(bodyMs + 80);
                _haptics.Impulse(crunchAmp * lBias, crunchAmp * rBias, 32, 144f, 0.86f);
                _haptics.VibrateSweep(bodyAmp * lBias, bodyAmp * rBias, bodyMs, 86f, 24f, 0.28f);
                return;
            }

            // 2. 轻小物体撞击：电线杆 / 垃圾桶 / 消防栓 / 邮筒 / 护栏刮擦（零延迟干脆脆击！）
            bool propHitEdge = (small >= 50 && dSmall >= 22)
                            || (large >= 60 && large < 140 && dLarge >= 24);
            if (propHitEdge && nowMs - _lastPulseMs >= 110)
            {
                _lastPulseMs = nowMs;
                onVehicleBumpHandled?.Invoke(nowMs);

                float sev = Math.Min(1.0f, Math.Max(small / 190f, large / 160f));
                float crispAmp = Math.Min(0.95f, (0.52f + 0.38f * sev) * Intensity);
                float thudAmp = Math.Min(0.82f, (0.42f + 0.34f * sev) * Intensity);

                // 瞬间干脆的撞裂脆响（158Hz, 20ms）+ 极短车头吸收回弹（78Hz→38Hz, 44ms）
                _haptics.Impulse(crispAmp * lBias, crispAmp * rBias, 20, 158f, 0.88f);
                _haptics.VibrateSweep(thudAmp * lBias, thudAmp * rBias, 44, 78f, 38f, 0.20f);
                return;
            }

            // 3. 压马路牙子 / 减速带 / 铁轨 / 井盖（任意轻中度脉冲上升沿 → 零延迟清脆橡胶微敲！）
            bool curbEdge = (large >= 16 && dLarge >= 14) || (small >= 16 && dSmall >= 14);
            if (curbEdge && nowMs - _lastPulseMs >= 85)
            {
                _lastPulseMs = nowMs;
                onVehicleBumpHandled?.Invoke(nowMs);

                float sev = Math.Min(1.0f, Math.Max(large, small) / 115f);
                float amp = Math.Min(0.90f, (0.46f + 0.40f * sev) * Intensity);

                // 零延迟干脆轮胎敲击（132Hz 脆感 + 64Hz 短促橡胶厚实感，零转子尾音！）
                _haptics.Impulse(amp * 0.92f, amp, 15, 132f, 0.86f);
                _haptics.Impulse(amp * 0.72f, amp * 0.76f, 19, 64f, 0.44f);
                return;
            }

            // 4. 持续粗糙路面 / 草地 / 碎石 / 漂移打滑（仅在车轮移动时给极细腻克制的高频微纹理，绝不麻手！）
            if (speedKmh >= 6f && (small >= 32 || large >= 38) && nowMs - _lastTextureMs >= 72)
            {
                _lastTextureMs = nowMs;
                float norm = Math.Min(1.0f, Math.Max(small, large) / 220f);
                float texAmp = Math.Min(0.18f, (0.06f + 0.12f * norm) * Intensity);
                _haptics.Impulse(texAmp * lBias, texAmp * rBias, 14, 178f, 0.88f);
            }
        }

        void HandleOnFootFeedback(byte large, byte small, int dLarge, int dSmall, long nowMs, bool isMeleeWindow)
        {
            if (isMeleeWindow)
            {
                // 实测 Watch Dogs 1 近战原生信号呈斜坡爬升（15/24 -> 54/84 -> 86/136）：
                // 若在 15/24 抢先触发再冷却 90ms，会直接漏掉真正砸实的峰值！
                // 改为两段式：起手碰触轻脆击 + 跨过峰值阈值（L>=52 或 S>=82）无视起手冷却立刻爆发满动态黄金共振重锤！
                if (large < 32 && small < 48)
                    _meleePeakArmed = true;

                bool hitPeak = (large >= 52 || small >= 82)
                            && (_meleePeakArmed || (nowMs - _lastMeleePeakMs >= 260 && (dLarge >= 8 || dSmall >= 10)));
                if (hitPeak && nowMs - _lastMeleePeakMs >= 140)
                {
                    _meleePeakArmed = false;
                    _lastMeleePeakMs = nowMs;
                    _lastPulseMs = nowMs;

                    float sev = Math.Min(1.0f, Math.Max(0.65f, Math.Max(large / 100f, small / 145f)));
                    float crisp = Math.Min(1.0f, (0.85f + 0.15f * sev) * Intensity);
                    float punch = Math.Min(1.0f, (0.92f + 0.08f * sev) * Intensity);
                    int sweepMs = (int)(145 + sev * 65);

                    // 牢牢锁定 DualSense 音圈最有肉感的 88Hz→48Hz 黄金共振区（绝不滑到无力的 30Hz）
                    _haptics.Impulse(crisp * 0.92f, crisp, 34, 122f, 0.84f);
                    _haptics.VibrateSweep(punch, punch, sweepMs, 88f, 48f, 0.36f);
                    return;
                }

                // 起手刚接触瞬间（15/24）：先给一记干脆轻触，不锁住紧随其后的主重锤
                bool touchEdge = (dLarge >= 10 || dSmall >= 14) && nowMs - _lastPulseMs >= 160 && nowMs - _lastMeleePeakMs >= 180;
                if (touchEdge)
                {
                    _lastPulseMs = nowMs;
                    float touchAmp = Math.Min(0.75f, 0.52f * Intensity);
                    _haptics.Impulse(touchAmp * 0.85f, touchAmp, 22, 148f, 0.86f);
                }
                return;
            }

            bool risingEdge = (dLarge >= 20 || dSmall >= 20)
                           || ((large >= 28 || small >= 28) && nowMs - _lastPulseMs >= 260);
            if (!risingEdge || nowMs - _lastPulseMs < 95) return;

            _lastPulseMs = nowMs;
            float ampSev = Math.Min(1.0f, Math.Max(large, small) / 210f);

            // 其他步行原生事件（近距离爆炸、受击、被撞、环境机关、剧情震动）
            float amp = Math.Min(0.95f, (0.48f + 0.47f * ampSev) * Intensity);
            if (large >= small)
            {
                _haptics.Impulse(amp * 0.88f, amp * 0.88f, 26, 128f, 0.82f);
                _haptics.VibrateSweep(amp, amp, (int)(90 + ampSev * 115), 88f, 44f, 0.28f);
            }
            else
            {
                _haptics.Impulse(amp * 0.78f, amp, 18, 178f, 0.86f);
            }
        }
    }
}
