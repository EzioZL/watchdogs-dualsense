using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DS5WD
{
    /// <summary>
    /// 键盘 / 鼠标注入。用于把触控板手势翻译成游戏能懂的输入。
    /// 采用 SendInput，与真实键盘事件等价。
    /// </summary>
    public static class InputInjector
    {
        [StructLayout(LayoutKind.Sequential)]
        struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion
        {
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT
        {
            public int dx, dy;
            public uint mouseData, dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL, wParamH;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        const uint INPUT_KEYBOARD = 1;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const uint KEYEVENTF_SCANCODE = 0x0008;
        const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

        /// <summary>按下并释放一个虚拟键。</summary>
        public static void Tap(ushort vk, int holdMs = 40)
        {
            var down = new INPUT[1];
            down[0].type = INPUT_KEYBOARD;
            down[0].U.ki.wVk = vk;
            SendInput(1, down, Marshal.SizeOf(typeof(INPUT)));

            if (holdMs > 0) System.Threading.Thread.Sleep(holdMs);

            var up = new INPUT[1];
            up[0].type = INPUT_KEYBOARD;
            up[0].U.ki.wVk = vk;
            up[0].U.ki.dwFlags = KEYEVENTF_KEYUP;
            SendInput(1, up, Marshal.SizeOf(typeof(INPUT)));
        }

        /// <summary>按住一个键（需要手动释放）。</summary>
        public static void KeyDown(ushort vk)
        {
            var down = new INPUT[1];
            down[0].type = INPUT_KEYBOARD;
            down[0].U.ki.wVk = vk;
            SendInput(1, down, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void KeyUp(ushort vk)
        {
            var up = new INPUT[1];
            up[0].type = INPUT_KEYBOARD;
            up[0].U.ki.wVk = vk;
            up[0].U.ki.dwFlags = KEYEVENTF_KEYUP;
            SendInput(1, up, Marshal.SizeOf(typeof(INPUT)));
        }
    }

    public enum GameContext
    {
        OnFoot,
        InVehicle,
        Hacking,
        Menu
    }

    /// <summary>
    /// 触控板手势 → 游戏操作的分发器。
    /// 设计依据见 TOUCHPAD.md：一个手势 = 一个动词。
    ///
    /// 键位映射可在 config.ini 的 [Touchpad] 段里改。
    /// 默认值基于看门狗1 PC 的常用键位，但游戏允许自定义，
    /// 如果你改过游戏键位，这里也要跟着改。
    /// </summary>
    public sealed class GestureDispatcher
    {
        public bool Enabled = true;

        /// <summary>当前游戏情境，决定同一手势的不同含义。</summary>
        public GameContext Context { get; set; } = GameContext.OnFoot;

        /// <summary>最近一次分发的手势与时间，供 UI/日志用。</summary>
        public TouchGesture LastGesture { get; private set; } = TouchGesture.None;
        public long LastGestureMs { get; private set; }

        public event Action<TouchGesture, string> OnDispatched;

        // ── 可配置键位（默认值基于看门狗1 PC 常用键位）──
        /// <summary>Profiler / 手机（游戏内部名 toggle_profiler）</summary>
        public ushort KeyProfiler = VK.Tab;

        /// <summary>蹲下（游戏内部名 hV_Crouch）</summary>
        public ushort KeyCrouch = VK.KeyC;

        /// <summary>交互/黑客</summary>
        public ushort KeyInteract = VK.KeyE;

        /// <summary>地图</summary>
        public ushort KeyMap = VK.KeyM;

        /// <summary>上一个武器槽</summary>
        public ushort KeyWeaponPrev = VK.Digit1;

        /// <summary>下一个武器槽。注意：不是 R（R 是换弹）</summary>
        public ushort KeyWeaponNext = VK.Digit2;

        /// <summary>车内视角切换</summary>
        public ushort KeyCamera = VK.KeyC;

        /// <summary>鸣笛</summary>
        public ushort KeyHorn = VK.KeyF;

        /// <summary>电台上一个</summary>
        public ushort KeyRadioPrev = VK.Digit1;

        /// <summary>电台下一个</summary>
        public ushort KeyRadioNext = VK.Digit2;

        public void Dispatch(TouchGesture g, long nowMs)
        {
            if (!Enabled || g == TouchGesture.None) return;

            LastGesture = g;
            LastGestureMs = nowMs;

            string action = Map(g, Context);
            if (string.IsNullOrEmpty(action)) return;

            Execute(action);
            OnDispatched?.Invoke(g, action);
        }

        /// <summary>手势 → 动作名。集中在这张表里，方便改键。</summary>
        static string Map(TouchGesture g, GameContext ctx)
        {
            switch (ctx)
            {
                case GameContext.InVehicle:
                    switch (g)
                    {
                        case TouchGesture.SwipeUp: return "vehicle.camera";      // 切视角 C
                        case TouchGesture.SwipeDown: return "vehicle.horn";      // 鸣笛
                        case TouchGesture.SwipeLeft: return "vehicle.radioPrev"; // 上一电台
                        case TouchGesture.SwipeRight: return "vehicle.radioNext";// 下一电台
                        case TouchGesture.Tap: return "vehicle.interact";        // 上下车 E
                        default: return null;
                    }

                case GameContext.Hacking:
                    switch (g)
                    {
                        case TouchGesture.SwipeUp: return "hack.nextTarget";
                        case TouchGesture.SwipeDown: return "hack.exit";         // Esc
                        case TouchGesture.SwipeLeft: return "hack.prevTarget";
                        case TouchGesture.SwipeRight: return "hack.nextTarget";
                        case TouchGesture.Tap: return "hack.execute";            // E
                        default: return null;
                    }

                case GameContext.Menu:
                    switch (g)
                    {
                        case TouchGesture.SwipeUp: return "menu.up";
                        case TouchGesture.SwipeDown: return "menu.down";
                        case TouchGesture.SwipeLeft: return "menu.left";
                        case TouchGesture.SwipeRight: return "menu.right";
                        case TouchGesture.Tap: return "menu.confirm";
                        default: return null;
                    }

                default: // OnFoot
                    switch (g)
                    {
                        case TouchGesture.SwipeUp: return "foot.profiler";   // 呼应对马岛引路之风：看
                        case TouchGesture.SwipeDown: return "foot.crouch";   // 向下 = 降低
                        case TouchGesture.SwipeLeft: return "foot.prevWeapon";
                        case TouchGesture.SwipeRight: return "foot.nextWeapon";
                        case TouchGesture.Tap: return "foot.interact";       // 交互/黑客 E
                        case TouchGesture.LongSwipeUp: return "foot.map";
                        default: return null;
                    }
            }
        }

        void Execute(string action)
        {
            switch (action)
            {
                // 步行
                case "foot.profiler": InputInjector.Tap(KeyProfiler); break;
                case "foot.crouch": InputInjector.Tap(KeyCrouch); break;
                case "foot.prevWeapon": InputInjector.Tap(KeyWeaponPrev, 30); break;
                case "foot.nextWeapon": InputInjector.Tap(KeyWeaponNext, 30); break;
                case "foot.interact": InputInjector.Tap(KeyInteract); break;
                case "foot.map": InputInjector.Tap(KeyMap); break;

                // 载具
                case "vehicle.camera": InputInjector.Tap(KeyCamera); break;
                case "vehicle.horn": InputInjector.Tap(KeyHorn); break;
                case "vehicle.radioPrev": InputInjector.Tap(KeyRadioPrev, 30); break;
                case "vehicle.radioNext": InputInjector.Tap(KeyRadioNext, 30); break;
                case "vehicle.interact": InputInjector.Tap(KeyInteract); break;

                // 黑客模式
                case "hack.exit": InputInjector.Tap(VK.Escape); break;
                case "hack.execute": InputInjector.Tap(KeyInteract); break;
                case "hack.nextTarget": InputInjector.Tap(VK.Right, 30); break;
                case "hack.prevTarget": InputInjector.Tap(VK.Left, 30); break;

                // 菜单
                case "menu.up": InputInjector.Tap(VK.Up, 30); break;
                case "menu.down": InputInjector.Tap(VK.Down, 30); break;
                case "menu.left": InputInjector.Tap(VK.Left, 30); break;
                case "menu.right": InputInjector.Tap(VK.Right, 30); break;
                case "menu.confirm": InputInjector.Tap(VK.Return); break;
            }
        }
    }
}
