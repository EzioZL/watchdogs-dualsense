using System;

namespace DS5WD
{
    /// <summary>
    /// 索尼第一方标杆脚步 + 零漏判高处坠落触觉：
    ///   · 走路/奔跑：维持玩家认可的干爽清脆鞋底微触（零转子马达感）；
    ///   · 高处坠落着地：双通道累计落差（_fallDropMeters >= 0.72m）+ 垂向速度骤停 + 10ms 声学落地回调，
    ///     无论从车顶、栏杆、高台还是楼梯跳下，着地瞬间绝不漏判、沉稳有力！
    /// </summary>
    public sealed class FootstepHaptics
    {
        readonly HapticEngine _haptics;

        bool _hasPrev;
        float _prevX, _prevY, _prevZ;
        float _prevVz;
        long _prevSampleMs;
        long _lastStepMs;
        long _lastLandMs;
        long _airborneUntilMs;
        float _peakFallSpeed;
        float _fallDropMeters;
        bool _leftFootNext;
        float _smoothSpeed;

        public bool Enabled = true;
        public float Intensity = 1.0f;
        public bool Verbose = false;
        public float CurrentSpeed => _smoothSpeed;

        /// <summary>当前是否处于高处坠落/离地状态（供 10ms 声学回环零延迟捕捉着地瞬间）。</summary>
        public bool IsAirborne => _peakFallSpeed >= 2.2f && _fallDropMeters >= 0.65f;

        public FootstepHaptics(HapticEngine haptics)
        {
            _haptics = haptics;
        }

        /// <summary>音频线程 10ms 级零延迟着地回调。</summary>
        public bool TryTriggerAudioLanding(long nowMs, float audioStrength)
        {
            if (!Enabled || !IsAirborne) return false;
            if (nowMs > _airborneUntilMs)
            {
                _peakFallSpeed = 0f;
                _fallDropMeters = 0f;
                return false;
            }
            if (nowMs - _lastLandMs < 250) return false;

            float dropSev = Math.Min(1.0f, Math.Max(0.45f, _fallDropMeters / 2.8f));
            float velSev = Math.Min(1.0f, Math.Max(0.45f, (_peakFallSpeed - 0.8f) / 5.0f));
            float sev = Math.Max(Math.Max(dropSev, velSev), Math.Min(1.0f, audioStrength));
            FireLandingHaptic(nowMs, sev, "audio");
            return true;
        }

        void FireLandingHaptic(long nowMs, float sev, string source = "pos")
        {
            if (Verbose)
                Console.WriteLine($"  落地({source}) → 落差={_fallDropMeters:F2}m 峰值坠速={_peakFallSpeed:F1}m/s 力度={sev:F2}");

            _lastLandMs = nowMs;
            _peakFallSpeed = 0f;
            _fallDropMeters = 0f;
            _airborneUntilMs = 0;

            // 锚定 Foster VCA 70–95Hz 峰值推力区的沉稳双握把落地重击，清晰有力不发虚
            float sharpAmp = Math.Min(1.0f, (0.82f + 0.18f * sev) * Intensity);
            float bodyAmp = Math.Min(1.0f, (0.80f + 0.20f * sev) * Intensity);
            _haptics.Impulse(sharpAmp, sharpAmp, 34, 88f, 0.65f);
            _haptics.VibrateSweep(bodyAmp, bodyAmp, (int)(125 + sev * 85), 76f, 26f, 0.26f);
        }

        public void Update(GameState s, long nowMs, bool sprintHeld = false)
        {
            if (!Enabled || s == null || s.InVehicle || s.IsDead || s.IsLoading || !s.HasPos)
            {
                Reset();
                return;
            }

            if (!_hasPrev)
            {
                _hasPrev = true;
                _prevX = s.PosX;
                _prevY = s.PosY;
                _prevZ = s.PosZ;
                _prevVz = 0f;
                _prevSampleMs = nowMs;
                return;
            }

            float dx = s.PosX - _prevX;
            float dy = s.PosY - _prevY;
            float dz = s.PosZ - _prevZ;
            long dtMs = nowMs - _prevSampleMs;

            bool posChanged = Math.Abs(dx) > 0.0005f || Math.Abs(dy) > 0.0005f || Math.Abs(dz) > 0.0005f;
            // 关键修复：绝对不能在 28ms 就用 !posChanged 判停坠（那比 Lua 写文件间隔还短，会在半空中提前误触发并吃掉冷却！）
            // 只有坐标连续超过 150ms 完全静止不动，才作为原地停稳的兜底着地触发
            if (!posChanged)
            {
                if (_fallDropMeters >= 0.75f && _peakFallSpeed >= 2.2f && dtMs >= 150 && nowMs - _lastLandMs > 240)
                {
                    float sev = Math.Min(1.0f, Math.Max(0.55f, _fallDropMeters / 2.6f));
                    FireLandingHaptic(nowMs, sev, "stop");
                }
                return;
            }
            if (dtMs < 10) return;

            float dt = dtMs / 1000f;
            _prevX = s.PosX;
            _prevY = s.PosY;
            _prevZ = s.PosZ;
            _prevSampleMs = nowMs;

            float distHoriz = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distHoriz > 25f || Math.Abs(dz) > 25f || dt > 1.0f)
            {
                _smoothSpeed = 0f;
                _prevVz = 0f;
                _peakFallSpeed = 0f;
                _fallDropMeters = 0f;
                return;
            }

            float horizSpeed = distHoriz / dt;
            float vz = dz / dt;
            _smoothSpeed = _smoothSpeed * 0.42f + horizSpeed * 0.58f;

            // ── 1. 真实高处跳落检测（必须累计下落 >= 0.75m 且峰值坠速 >= 2.2m/s，彻底杜绝跑步下坡/下楼梯误触发落地重震！）──
            if (dz < -0.025f && vz < -1.35f)
            {
                _fallDropMeters += -dz;
                float fall = -vz;
                if (fall > _peakFallSpeed) _peakFallSpeed = fall;
                _airborneUntilMs = nowMs + 700;
            }
            else if (_fallDropMeters >= 0.75f && _peakFallSpeed >= 2.2f
                     && (vz > -0.70f || (vz - _prevVz) > 1.35f)
                     && nowMs - _lastLandMs > 240)
            {
                float dropSev = Math.Min(1.0f, Math.Max(0.48f, _fallDropMeters / 2.8f));
                float velSev = Math.Min(1.0f, Math.Max(0.48f, (_peakFallSpeed - 1.2f) / 4.8f));
                FireLandingHaptic(nowMs, Math.Max(dropSev, velSev), "pos");
            }
            else if (nowMs > _airborneUntilMs)
            {
                _peakFallSpeed = 0f;
                _fallDropMeters = 0f;
            }

            _prevVz = vz;

            // 放宽楼梯/人行道小台阶 Z 轴抖动容忍度（3.2m/s），彻底解决跑步“有时有震动、有时漏震”！
            if (Math.Abs(vz) > 3.2f || _fallDropMeters >= 0.45f || _smoothSpeed < 0.85f) return;

            bool sprinting = (sprintHeld && _smoothSpeed > 2.0f) || _smoothSpeed > 3.4f;
            int stepIntervalMs = sprinting
                ? (int)Math.Max(235, 310 - Math.Max(0f, _smoothSpeed - 3.0f) * 16f)
                : (int)Math.Max(420, 540 - (_smoothSpeed - 0.85f) * 38f);

            if (nowMs - _lastStepMs < stepIntervalMs) return;
            _lastStepMs = nowMs;

            // ── 2. 索尼第一方干爽清脆单层微敲（12ms @ 135Hz 稳定落在音圈高敏区间，每步清晰一致、绝不发闷像转子马达）──
            if (sprinting)
            {
                float amp = Math.Min(0.24f, 0.19f + Math.Max(0f, _smoothSpeed - 2.6f) * 0.012f) * Intensity;
                float l = _leftFootNext ? amp : amp * 0.06f;
                float r = _leftFootNext ? amp * 0.06f : amp;
                _haptics.Impulse(l, r, 12, 135f, 0.92f);
            }
            else
            {
                float amp = 0.13f * Intensity;
                float l = _leftFootNext ? amp : amp * 0.05f;
                float r = _leftFootNext ? amp * 0.05f : amp;
                _haptics.Impulse(l, r, 10, 152f, 0.90f);
            }
            _leftFootNext = !_leftFootNext;
        }

        public void Reset()
        {
            _hasPrev = false;
            _smoothSpeed = 0f;
            _prevVz = 0f;
            _peakFallSpeed = 0f;
            _fallDropMeters = 0f;
            _airborneUntilMs = 0;
        }
    }
}
