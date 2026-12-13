using System;

namespace DS5WD
{
    // Only the input thread touches this gesture tracker. Direction names follow
    // the existing bridge mapping. The actual game monitor always takes priority.
    public sealed class WheelPrediction
    {
        static readonly string[] Sectors = {
            "Top", "TopRight", "Right", "BottomRight",
            "Bottom", "BottomLeft", "Left", "TopLeft"
        };
        bool _held, _tracking;
        long _opened, _since;
        int _sector = -1, _stable = -1;

        public string Sample(DualSenseInput pad, bool allowed, long now)
        {
            bool pressed = pad.L1 && !_held;
            _held = pad.L1;
            if (!allowed || pad.Circle || pad.Options || pad.TouchpadClick)
            {
                _tracking = false;
                return null;
            }
            if (pressed)
            {
                _tracking = true;
                _opened = now;
                _sector = _stable = -1;
            }
            if (!_tracking) return null;
            if (!pad.L1)
            {
                _tracking = false;
                if (_stable < 0 || now - _opened < 180) return null;
                string key = AmmoWeaponIdentifier.WeaponFromWheelPos(Sectors[_stable]);
                return key.Length == 0 ? null : key;
            }
            int x = pad.RightStickX - 128, y = 128 - pad.RightStickY;
            if (x * x + y * y < 70 * 70)
            {
                _sector = -1;
                return null;
            }
            int sector = (int)Math.Round(Math.Atan2(x, y) * 4 / Math.PI) & 7;
            if (sector != _sector)
            {
                _sector = sector;
                _since = now;
            }
            if (now - _since >= 55) _stable = sector;
            return null;
        }
    }
}
