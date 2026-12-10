using System;
using System.Collections.Generic;

namespace DS5WD
{
    /// <summary>
    /// 把游戏状态变化翻译成扬声器、触觉、灯条事件。
    /// 这里是"什么该响、什么不该响"的唯一守门人。
    ///
    /// 扬声器原则（参照 GTA5）：
    ///   只有贴近身体的声音才走手柄喇叭。
    ///   枪声、爆炸、环境音、音乐、对话一律不上。
    /// </summary>
    public sealed class EventRouter
    {
        readonly HapticEngine _haptics;
        readonly LightbarController _lights;
        readonly VehicleHaptics _vehicle;
        readonly WeaponHaptics _weapons;
        readonly HackHaptics _hack;
        readonly FootstepHaptics _footsteps;

        // 边沿检测
        bool _prevHacking;
        bool _prevVehicle;
        bool _prevDead;
        string _prevWheelPos = "";
        float _prevVHealth = 100f;
        float _prevHealth = 100f;
        int _prevDamageSeq = 0;
        int _prevFelony;
        long _lastRadioMs = long.MinValue / 2;
        long _lastHeartbeatMs = long.MinValue / 2;
        long _lastHackSuccessSfxMs = long.MinValue / 2;

        /// <summary>记录刚由 □ 键零延迟播过黑入成功音效，避免 500ms 内迟到的 Lua 电池事件重复双响。</summary>
        public void NotifyHackSuccessSfxPlayed(long nowMs) => _lastHackSuccessSfxMs = nowMs;

        public EventRouter(HapticEngine haptics, LightbarController lights, VehicleHaptics vehicle,
                           WeaponHaptics weapons, HackHaptics hack, FootstepHaptics footsteps = null)
        {
            _haptics = haptics;
            _lights = lights;
            _vehicle = vehicle;
            _weapons = weapons;
            _hack = hack;
            _footsteps = footsteps;
        }

        public void Update(GameState s, long nowMs, byte r2 = 0, byte l2 = 0, float steerNorm = 0f)
        {
            // ── 黑客目标跟踪（三个阶段的触觉）──
            UpdateHackTarget(s, nowMs);

            // ── 消费游戏侧事件 ──
            foreach (var e in s.Events)
            {
                switch (e)
                {
                    case "hack_enter":
                        _haptics.PlayEvent(SpeakerEvent.FocusEnter, 0.8f);
                        _haptics.Vibrate(0.22f, 0.22f, 50, 210f);
                        break;
                    case "hack_exit":
                        _haptics.PlayEvent(SpeakerEvent.FocusExit, 0.8f);
                        break;
                    case "weapon_swap":
                        _haptics.PlayEvent(SpeakerEvent.WeaponSwap, 0.55f);
                        _haptics.Vibrate(0.18f, 0.18f, 38, 185f);
                        break;
                    case "enter_vehicle":
                        _haptics.Vibrate(0.15f, 0.15f, 40, 120f);
                        break;
                    case "seat_change":
                        _haptics.Vibrate(0.12f, 0.12f, 30, 160f);
                        break;
                    case "wanted_gained":
                        _haptics.PlayEvent(SpeakerEvent.WantedGained, 0.9f);
                        _haptics.Vibrate(0.5f, 0.5f, 110, 140f);
                        break;
                    case "wanted_lost":
                        _haptics.PlayEvent(SpeakerEvent.WantedLost, 0.85f);
                        break;
                    case "focus_enter":
                        _haptics.PlayEvent(SpeakerEvent.FocusEnter, 0.65f);
                        _haptics.VibrateSweep(0.45f, 0.45f, 240, 140f, 45f, 0.15f);
                        break;
                    case "focus_exit":
                        _haptics.PlayEvent(SpeakerEvent.FocusExit, 0.55f);
                        _haptics.VibrateSweep(0.28f, 0.28f, 140, 55f, 125f, 0.12f);
                        break;
                    case "damaged":
                        _lights.PulseDamage();
                        _haptics.VibrateSweep(0.65f, 0.65f, 120, 110f, 42f, 0.28f);
                        break;
                    case "hack_used":
                        // 手机电池消耗 = 100% 实锤黑入设施/NPC 成功！（若 550ms 内刚由 □ 键零延迟播过则不重复双响）
                        if (nowMs - _lastHackSuccessSfxMs > 550)
                        {
                            _lastHackSuccessSfxMs = nowMs;
                            _haptics.PlayEvent(SpeakerEvent.HackSuccess, 0.92f);
                        }
                        _haptics.VibrateSweep(0.32f, 0.52f, 95, 340f, 110f, 0.25f);
                        break;
                    case "grenade_throw":
                        // 确认手雷扔出：机械拉环+脱手短促感
                        _haptics.Vibrate(0.22f, 0.42f, 45, 220f);
                        break;
                    case "dead":
                        _haptics.VibrateSweep(0.95f, 0.95f, 360, 72f, 28f, 0.25f);
                        break;
                }
            }
            s.Events.Clear();

            // ── GTA5 次世代式连续载具触觉（含桥缝与方向性漂移）+ 物理冲击脚步触觉 ──
            _vehicle.Update(s, nowMs, r2, l2, steerNorm);
            bool sprintHeld = !s.InVehicle && l2 < 28 && r2 > 100;
            _footsteps?.Update(s, nowMs, sprintHeld);

            // ── 通缉中：GTA5 风格警用无线电调度静噪提示音 ──
            if (s.FelonyLevel >= 1 && !s.IsDead)
            {
                if (nowMs - _lastRadioMs > 5200)
                {
                    _lastRadioMs = nowMs;
                    _haptics.PlayEvent(SpeakerEvent.RadioChatter, 0.95f);
                }
            }

            // ── 濒死心跳 ──
            if (s.HealthPercent < 25f && !s.IsDead)
            {
                if (nowMs - _lastHeartbeatMs > 830)
                {
                    _lastHeartbeatMs = nowMs;
                    _haptics.PlayEvent(SpeakerEvent.Heartbeat, 0.65f);
                    _haptics.Vibrate(0.28f, 0.16f, 65, 52f);
                }
            }

            // ── 受击闪白：仅在真正发生扣血或收到新受击序号时触发（修复残血每帧狂闪白灯的 Bug）──
            if ((s.DamageSeq > _prevDamageSeq) || (s.HealthPercent < _prevHealth - 1.5f && !s.IsDead))
            {
                _lights.PulseDamage();
                if (s.DamageSeq == _prevDamageSeq)
                    _haptics.VibrateSweep(0.55f, 0.55f, 100, 100f, 42f, 0.25f);
            }

            _prevHacking = s.InHackingMode;
            _prevVehicle = s.InVehicle;
            _prevDead = s.IsDead;
            _prevWheelPos = s.WheelPos;
            _prevVHealth = s.VehicleHealth;
            _prevHealth = s.HealthPercent;
            _prevDamageSeq = s.DamageSeq;
            _prevFelony = s.FelonyLevel;
        }

        /// <summary>
        /// 黑客目标跟踪（仅在步行且真正开启手机分析器锁定真实可黑目标时给一声极轻提示；
        /// 彻底禁用开车或平时准星扫过前车/路灯/路人时的假进度脉冲与假完成震动！真正的按住黑入由 □ 键与电池消耗负责）。
        /// </summary>
        void UpdateHackTarget(GameState s, long nowMs)
        {
            if (_hack == null) return;

            if (s.InVehicle || !s.InHackingMode)
            {
                _lastHackTarget = "";
                return;
            }

            string target = s.HackTarget ?? "";
            if (target.Length == 0 || HackHaptics.Classify(target) == HackKind.Unknown)
            {
                _lastHackTarget = "";
                return;
            }

            if (!string.Equals(target, _lastHackTarget, StringComparison.OrdinalIgnoreCase))
            {
                _lastHackTarget = target;
                _hack.OnTargetAcquired(target, nowMs);
            }
        }

        string _lastHackTarget = "";

        public void OnFire(string weaponKey, byte r2, long nowMs)
        {
            _weapons.Fire(weaponKey, r2, nowMs);
        }

        public void OnReload(string weaponKey) => _weapons.Reload(weaponKey);
        public void OnDryFire() => _weapons.DryFire();

        public void OnHackResult(bool success)
        {
            _haptics.PlayEvent(success ? SpeakerEvent.HackSuccess : SpeakerEvent.HackFail, 0.85f);
            if (success) _hack?.PlayConfirmed(_hack.CurrentKind);
            else _hack?.PlayFail();
        }

        public void OnPhoneRing()
        {
            _haptics.HoldPhoneCallPriority(3500);
            _haptics.PlayEvent(SpeakerEvent.PhoneRing, 0.9f);
        }
        public void OnPhoneAnswer()
        {
            _haptics.HoldPhoneCallPriority(6000);
            _haptics.PlayEvent(SpeakerEvent.PhoneAnswer, 0.8f);
        }
        public void OnPhoneHangup() => _haptics.PlayEvent(SpeakerEvent.PhoneHangup, 0.8f);
        public void OnBatteryLow() => _haptics.PlayEvent(SpeakerEvent.BatteryLow, 0.7f);
    }
}
