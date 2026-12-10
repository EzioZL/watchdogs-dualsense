using System;
using System.Threading.Tasks;

namespace DS5WD
{
    /// <summary>可黑设施的触觉类别。按"这个设施动作的物理性质"分，而不是按名字硬分类。</summary>
    public enum HackKind
    {
        Unknown = 0,
        Switch,      // 机械开关：红绿灯、车库门、升降杆、吊桥、升降机
        Camera,      // 监控设备：摄像头、窃听——电子、无机械动作
        Explosive,   // 爆炸类：变压器、蒸汽管、气阀、升起的路障
        Data,        // 数据/金钱：ATM、ctOS 终端、数据中心
        Vehicle,     // 车辆相关：车警报、引擎、电机
        Signal,      // 信号/断电：全区断电、通讯干扰
        Alarm,       // 警报类：警笛、火警
        Human        // 人：手机黑入——私密、电子、安静
    }

    /// <summary>
    /// 黑入设施的触觉反馈。
    ///
    /// 三个阶段：
    ///   1. 瞄准到可黑目标 —— 一声极轻的"就绪"提示
    ///   2. 持有中（进度条在走）—— 脉冲逐渐加快，像心跳提起来
    ///   3. 结果 —— 按设施类型给出完全不同的手感
    ///
    /// 分类依据：不靠名字穷举，而是按"这个设施动作时的物理性质"分七类。
    /// 名字里带 TrafficLight / Camera / Transformer 这类关键词就能命中。
    /// </summary>
    public sealed class HackHaptics
    {
        readonly HapticEngine _haptics;

        public bool Enabled = true;
        public float Intensity = 1.0f;

        /// <summary>判定为成功黑入的最短持有时间。</summary>
        public int SuccessHoldMs = 900;

        // 当前目标状态
        string _targetName = "";
        HackKind _kind = HackKind.Unknown;
        long _targetAcquiredMs;
        long _lastProgressPulseMs;
        int _pulseIndex;

        public HackKind CurrentKind => _kind;
        public string CurrentTarget => _targetName;

        public HackHaptics(HapticEngine haptics)
        {
            _haptics = haptics;
        }

        // ══════════════════════════════════════════
        // 分类
        // ══════════════════════════════════════════
        public static HackKind Classify(string entityName)
        {
            if (string.IsNullOrEmpty(entityName)) return HackKind.Unknown;
            var n = entityName.ToLowerInvariant();

            // 先用最具特征的名字判（避免被通用词抢先匹配）
            // 红绿灯虽然带 Signal，但它是机械开关
            if (n.Contains("trafficlight") || n.Contains("traffic_light"))
                return HackKind.Switch;

            // 车辆类名字里可能带 police（警车），必须先于人类判断
            if (n.Contains("vehicle") || n.Contains("car_") || n.Contains("carlift"))
                return HackKind.Vehicle;

            // 人：优先级较高，因为 NPC 名字可能包含其他词
            if (IsHumanName(n)) return HackKind.Human;

            // 爆炸类：变压器、蒸汽、燃气
            if (n.Contains("transformer") || n.Contains("steampipe") || n.Contains("steam_pipe")
                || n.Contains("gas") || n.Contains("explosive") || n.Contains("generator")
                || n.Contains("powerbox") || n.Contains("electric"))
                return HackKind.Explosive;

            // 监控：摄像头、窃听
            if (n.Contains("camera") || n.Contains("cctv") || n.Contains("surveillance")
                || n.Contains("wiretap") || n.Contains("phone_tap"))
                return HackKind.Camera;

            // 数据/金钱
            if (n.Contains("atm") || n.Contains("ctos") || n.Contains("datacenter")
                || n.Contains("terminal") || n.Contains("server") || n.Contains("junction"))
                return HackKind.Data;

            // 警报
            if (n.Contains("siren") || n.Contains("alarm") || n.Contains("firealarm")
                || n.Contains("sprinkler"))
                return HackKind.Alarm;

            // 断电/信号
            if (n.Contains("blackout") || n.Contains("jammer") || n.Contains("jam_")
                || n.Contains("signal") || n.Contains("comm"))
                return HackKind.Signal;

            // 车辆
            if (n.Contains("vehicle") || n.Contains("car_") || n.Contains("motor")
                || n.Contains("engine") || n.Contains("carlift"))
                return HackKind.Vehicle;

            // 机械开关（最常见的一类）
            if (n.Contains("traffic")
                || n.Contains("bollard") || n.Contains("barrier") || n.Contains("garage")
                || n.Contains("door") || n.Contains("bridge") || n.Contains("lift")
                || n.Contains("gate") || n.Contains("crane") || n.Contains("switch"))
                return HackKind.Switch;

            // 名字里带 Hackable 但认不出具体类型 → 当作开关
            if (n.Contains("hackable")) return HackKind.Switch;

            return HackKind.Unknown;
        }

        /// <summary>
        /// 判断实体名是否指向人。
        ///
        /// 看门狗1 的人类实体名不统一，所以靠关键词集判断：
        /// 职业、阵营、以及档案类别（游戏内人类档案命名为 *.Civilians 这种）。
        /// </summary>
        static bool IsHumanName(string n)
        {
            // 档案类别（游戏内真实存在的命名）
            if (n.Contains("civilians") || n.Contains("medicalrecord")
                || n.Contains("websearch") || n.Contains("travelrecord")
                || n.Contains("socialrecord"))
                return true;

            // 职业/阵营
            string[] tokens = {
                "police", "cop", "swat", "guard", "gang", "mobster",
                "viceroy", "fixer", "thug", "pedestrian", "civilian",
                "npc", "human", "pawn", "driver", "bodyguard",
                "hostage", "enforcer", "boss", "member", "citizen"
            };
            foreach (var t in tokens)
                if (n.Contains(t)) return true;

            return false;
        }

        // ══════════════════════════════════════════
        // 阶段 1：瞄准到目标
        // ══════════════════════════════════════════
        public void OnTargetAcquired(string entityName, long nowMs)
        {
            if (!Enabled) return;
            if (string.IsNullOrEmpty(entityName)) return;

            _targetName = entityName;
            _kind = Classify(entityName);
            _targetAcquiredMs = nowMs;
            _lastProgressPulseMs = nowMs;
            _pulseIndex = 0;

            // 一声极轻的"就绪"：右手柄，短，高频
            _haptics.Vibrate(0.05f * Intensity, 0.14f * Intensity, 22, 420f);

            // 人：换成两声极轻的扫描滴，像读取资料
            if (_kind == HackKind.Human)
            {
                _haptics.Vibrate(0.035f * Intensity, 0.09f * Intensity, 18, 480f);
                Delay(58, () => _haptics.Vibrate(0.030f * Intensity, 0.075f * Intensity, 16, 520f));
            }
        }

        // ══════════════════════════════════════════
        // 阶段 2：持有中，进度脉冲
        // ══════════════════════════════════════════
        public void UpdateHolding(long nowMs)
        {
            if (!Enabled || string.IsNullOrEmpty(_targetName)) return;

            long held = nowMs - _targetAcquiredMs;

            // 脉冲间隔随时间缩短：360ms → 110ms，模拟进度加快
            float progress = Math.Min(1f, held / (float)SuccessHoldMs);
            int interval = (int)(360 - 250 * progress);
            if (interval < 110) interval = 110;

            if (nowMs - _lastProgressPulseMs < interval) return;
            _lastProgressPulseMs = nowMs;
            _pulseIndex++;

            // 人：数据抽取感——更碎、更密、更轻，且不交替敲击
            if (_kind == HackKind.Human)
            {
                float ampH = (0.055f + 0.13f * progress) * Intensity;
                float hzH = 340f + 180f * progress;
                _haptics.Vibrate(ampH * 0.7f, ampH, 14, hzH);
                return;
            }

            // 设施：脉冲越来越强，频率略升
            float amp = (0.10f + 0.22f * progress) * Intensity;
            float hz = 180f + 90f * progress;

            // 左右轻微交替，像敲击
            bool left = (_pulseIndex % 2) == 0;
            _haptics.Vibrate(left ? amp : amp * 0.6f,
                             left ? amp * 0.6f : amp,
                             26, hz);
        }

        // ══════════════════════════════════════════
        // 阶段 3：目标消失（黑入完成或走开）
        // ══════════════════════════════════════════
        public void OnTargetLost(long nowMs)
        {
            if (!Enabled || string.IsNullOrEmpty(_targetName)) return;

            long held = nowMs - _targetAcquiredMs;
            var kind = _kind;
            string name = _targetName;

            _targetName = "";
            _kind = HackKind.Unknown;

            // 持有时间太短 → 只是移开视线，没有完成黑入
            if (held < SuccessHoldMs) return;

            PlaySuccess(kind, name);
        }

        // ══════════════════════════════════════════
        // 成功时的分类手感
        // ══════════════════════════════════════════
        void PlaySuccess(HackKind kind, string name)
        {
            float s = Intensity;

            switch (kind)
            {
                // ── 人：手机黑入完成 ──
                // 跟设施完全不同：私密、轻、电子。
                // 像把一段数据安静地抽出来，而不是机器咔一声。
                case HackKind.Human:
                    _haptics.Vibrate(0.05f * s, 0.11f * s, 20, 460f);
                    Delay(45, () => _haptics.Vibrate(0.045f * s, 0.10f * s, 18, 500f));
                    Delay(95, () => _haptics.Vibrate(0.06f * s, 0.085f * s, 110, 290f));
                    Delay(215, () => _haptics.Vibrate(0.08f * s, 0.16f * s, 40, 380f));
                    break;

                // ── 机械开关：继电器”咔“ + 机构动作 ──
                case HackKind.Switch:
                    _haptics.Vibrate(0.16f * s, 0.22f * s, 32, 340f);
                    Delay(70, () => _haptics.Vibrate(0.34f * s, 0.48f * s, 120, 68f));
                    break;

                // ── 监控：电子滴 + 持续极轻的高频（镜头电机）──
                case HackKind.Camera:
                    _haptics.Vibrate(0.04f * s, 0.12f * s, 26, 520f);
                    Delay(90, () => _haptics.Vibrate(0.05f * s, 0.08f * s, 260, 300f));
                    break;

                // ── 爆炸：脆裂 + 冲击波 ──
                case HackKind.Explosive:
                    _haptics.Vibrate(0.55f * s, 0.75f * s, 26, 420f);   // 脆裂
                    Delay(18, () => _haptics.Vibrate(0.85f * s, 1.0f * s, 190, 44f));  // 冲击
                    Delay(150, () => _haptics.Vibrate(0.40f * s, 0.55f * s, 160, 30f)); // 低频余震
                    break;

                // ── 数据/金钱：快速数据流 + 确认音 ──
                case HackKind.Data:
                    for (int i = 0; i < 7; i++)
                    {
                        int d = i * 34;
                        Delay(d, () => _haptics.Vibrate(0.10f * s, 0.16f * s, 16, 210f));
                    }
                    Delay(270, () => _haptics.Vibrate(0.14f * s, 0.30f * s, 55, 260f));
                    break;

                // ── 车辆：马达升频 ──
                case HackKind.Vehicle:
                    _haptics.Vibrate(0.22f * s, 0.32f * s, 90, 60f);
                    Delay(90, () => _haptics.Vibrate(0.26f * s, 0.40f * s, 90, 110f));
                    Delay(180, () => _haptics.Vibrate(0.28f * s, 0.44f * s, 110, 175f));
                    break;

                // ── 信号/断电：下坠 ──
                case HackKind.Signal:
                    _haptics.Vibrate(0.30f * s, 0.45f * s, 70, 230f);
                    Delay(70, () => _haptics.Vibrate(0.26f * s, 0.38f * s, 90, 130f));
                    Delay(160, () => _haptics.Vibrate(0.30f * s, 0.50f * s, 160, 52f));
                    break;

                // ── 警报：急促双响 ──
                case HackKind.Alarm:
                    _haptics.Vibrate(0.24f * s, 0.36f * s, 90, 200f);
                    Delay(120, () => _haptics.Vibrate(0.24f * s, 0.36f * s, 90, 200f));
                    Delay(240, () => _haptics.Vibrate(0.30f * s, 0.45f * s, 130, 150f));
                    break;

                // ── 未知：通用"确认" ──
                default:
                    _haptics.Vibrate(0.14f * s, 0.24f * s, 45, 210f);
                    Delay(60, () => _haptics.Vibrate(0.20f * s, 0.32f * s, 70, 150f));
                    break;
            }
        }

        /// <summary>黑入失败：短促下行，带一点涩。</summary>
        public void PlayFail()
        {
            if (!Enabled) return;
            float s = Intensity;
            _haptics.Vibrate(0.26f * s, 0.36f * s, 60, 180f);
            Delay(60, () => _haptics.Vibrate(0.20f * s, 0.28f * s, 100, 95f));
        }

        /// <summary>黑入完成瞬间的"闭环"确认（用于已知成功的时刻）。</summary>
        public void PlayConfirmed(HackKind kind)
        {
            if (!Enabled) return;
            _haptics.Vibrate(0.10f * Intensity, 0.18f * Intensity, 30, 380f);
        }

        static void Delay(int ms, Action a)
        {
            Task.Delay(ms).ContinueWith(_ => { try { a(); } catch { } });
        }

        public void Reset()
        {
            _targetName = "";
            _kind = HackKind.Unknown;
        }
    }
}
