using System;

namespace DS5WD
{
    public enum TouchGesture
    {
        None = 0,
        Tap,
        SwipeUp,
        SwipeDown,
        SwipeLeft,
        SwipeRight,
        LongSwipeUp,
        LongSwipeDown,
        Hold
    }

    /// <summary>DualSense 触控板点位。原生分辨率 1920x1080。</summary>
    public struct TouchPoint
    {
        public bool Active;
        public ushort X;
        public ushort Y;
        public byte TrackingId;
    }

    /// <summary>从 USB 输入报告 0x01 解析出的手柄状态。</summary>
    public struct DualSenseInput
    {
        public byte LeftStickX, LeftStickY, RightStickX, RightStickY;
        public byte L2, R2;
        public byte Buttons0, Buttons1, Buttons2, Buttons3;
        public short GyroX, GyroY, GyroZ;
        public short AccelX, AccelY, AccelZ;
        public uint SensorTimestamp;
        public TouchPoint Touch1;
        public TouchPoint Touch2;

        // 按钮位（依据 linux hid-playstation.c）
        public bool Square => (Buttons0 & 0x10) != 0;
        public bool Cross => (Buttons0 & 0x20) != 0;
        public bool Circle => (Buttons0 & 0x40) != 0;
        public bool Triangle => (Buttons0 & 0x80) != 0;
        public bool L1 => (Buttons1 & 0x01) != 0;
        public bool R1 => (Buttons1 & 0x02) != 0;
        public bool L2Btn => (Buttons1 & 0x04) != 0;
        public bool R2Btn => (Buttons1 & 0x08) != 0;
        public bool Create => (Buttons1 & 0x10) != 0;
        public bool Options => (Buttons1 & 0x20) != 0;
        public bool L3 => (Buttons1 & 0x40) != 0;
        public bool R3 => (Buttons1 & 0x80) != 0;
        public bool PsHome => (Buttons2 & 0x01) != 0;
        public bool TouchpadClick => (Buttons2 & 0x02) != 0;
        public bool Mute => (Buttons2 & 0x04) != 0;

        /// <summary>十字键：0=上 1=右上 ... 7=左上 8=中立</summary>
        public int Dpad => Buttons0 & 0x0F;

        public static DualSenseInput Parse(byte[] r, int len)
        {
            var s = new DualSenseInput();
            if (len < 39 || r[0] != 0x01) return s;

            s.LeftStickX = r[1];
            s.LeftStickY = r[2];
            s.RightStickX = r[3];
            s.RightStickY = r[4];
            s.L2 = r[5];
            s.R2 = r[6];
            s.Buttons0 = r[8];
            s.Buttons1 = r[9];
            s.Buttons2 = r[10];
            s.Buttons3 = r[11];

            // USB 报告 0x01 陀螺仪原始角速度（int16 LE，offset 16..21）
            // 加速度计（int16 LE，offset 22..27）与传感器时间戳（uint32 LE，offset 28..31）
            // 普通 DualSense (0x0CE6) 与 DualSense Edge (0x0DF2) USB 输入报告布局完全一致
            s.GyroX = (short)(r[16] | (r[17] << 8));
            s.GyroY = (short)(r[18] | (r[19] << 8));
            s.GyroZ = (short)(r[20] | (r[21] << 8));
            s.AccelX = (short)(r[22] | (r[23] << 8));
            s.AccelY = (short)(r[24] | (r[25] << 8));
            s.AccelZ = (short)(r[26] | (r[27] << 8));
            s.SensorTimestamp = (uint)(r[28] | (r[29] << 8) | (r[30] << 16) | (r[31] << 24));

            s.Touch1 = ParseTouch(r, 33);
            s.Touch2 = ParseTouch(r, 37);
            return s;
        }

        static TouchPoint ParseTouch(byte[] r, int off)
        {
            var t = new TouchPoint();
            byte contact = r[off];
            t.Active = (contact & 0x80) == 0;   // bit7 置位 = 未触摸
            t.TrackingId = (byte)(contact & 0x7F);
            t.X = (ushort)(r[off + 1] | ((r[off + 2] & 0x0F) << 8));
            t.Y = (ushort)(((r[off + 2] & 0xF0) >> 4) | (r[off + 3] << 4));
            if (!t.Active) { t.X = 0; t.Y = 0; }
            return t;
        }
    }

    /// <summary>触控板手势识别器。以索尼第一方可操作感为标准调参。</summary>
    public sealed class TouchGestureRecognizer
    {
        // 触控板原生尺寸
        public const int PadWidth = 1920;
        public const int PadHeight = 1080;

        // 死区：低于这个总位移不算滑动，避免误触
        public int DeadZonePx = 140;

        // 主轴/次轴比：超过判定为明确的方向性滑动
        public float AxisDominance = 1.35f;

        // 最短手势时长，过滤抖动
        public int MinDurationMs = 28;

        // 手势结束后冷却，防止连发
        public int CooldownMs = 180;

        // 最大单次手势时长，超过视为按住
        public int MaxGestureMs = 900;

        // 长划阈值：超过板面这个比例算长划
        public float LongSwipeRatio = 0.45f;

        // 忽略区域：触控板最下缘容易蹭到，起点在此区不判定
        public int IgnoreBottomPx = 40;

        bool _tracking;
        int _startX, _startY;
        int _lastX, _lastY;
        long _startTicks;
        long _lastGestureTicks = long.MinValue / 2;
        int _maxTravel;

        public bool IsTracking => _tracking;

        /// <summary>喂入一帧触摸状态，返回识别出的手势。</summary>
        public TouchGesture Update(TouchPoint touch, long nowMs)
        {
            if (touch.Active)
            {
                if (!_tracking)
                {
                    // 起点在忽略区则直接放弃
                    if (touch.Y > PadHeight - IgnoreBottomPx) return TouchGesture.None;
                    _tracking = true;
                    _startX = touch.X;
                    _startY = touch.Y;
                    _startTicks = nowMs;
                    _maxTravel = 0;
                }
                _lastX = touch.X;
                _lastY = touch.Y;

                int dx = _lastX - _startX;
                int dy = _lastY - _startY;
                int travel = Math.Max(Math.Abs(dx), Math.Abs(dy));
                if (travel > _maxTravel) _maxTravel = travel;

                // 超时未抬起 → 判为按住
                if (nowMs - _startTicks > MaxGestureMs && _maxTravel < DeadZonePx)
                {
                    _tracking = false;
                    _lastGestureTicks = nowMs;
                    return TouchGesture.Hold;
                }
                return TouchGesture.None;
            }

            // 抬起
            if (!_tracking) return TouchGesture.None;
            _tracking = false;

            long dur = nowMs - _startTicks;
            if (nowMs - _lastGestureTicks < CooldownMs) return TouchGesture.None;

            int tdx = _lastX - _startX;
            int tdy = _lastY - _startY;
            double dist = Math.Sqrt((double)tdx * tdx + (double)tdy * tdy);

            // 位移不足 → 点击
            if (dist < DeadZonePx)
            {
                if (dur >= MinDurationMs && dur <= 400)
                {
                    _lastGestureTicks = nowMs;
                    return TouchGesture.Tap;
                }
                return TouchGesture.None;
            }

            if (dur < MinDurationMs) return TouchGesture.None;

            int ax = Math.Abs(tdx);
            int ay = Math.Abs(tdy);

            // 横向主导（按横向宽度计算长划）
            if (ax >= ay * AxisDominance)
            {
                _lastGestureTicks = nowMs;
                return tdx > 0 ? TouchGesture.SwipeRight : TouchGesture.SwipeLeft;
            }
            // 纵向主导：统一输出干脆清晰的 SwipeUp / SwipeDown（不再拆成容易误判开地图的 LongSwipeUp）
            if (ay >= ax * AxisDominance)
            {
                _lastGestureTicks = nowMs;
                return tdy < 0 ? TouchGesture.SwipeUp : TouchGesture.SwipeDown;
            }

            // 斜向 → 取主轴方向，但没有明显主导就不认
            return TouchGesture.None;
        }

        public void Reset()
        {
            _tracking = false;
            _maxTravel = 0;
        }
    }
}
