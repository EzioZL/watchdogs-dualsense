using System.Collections.Generic;

namespace WatchDogsDS5
{
    internal static class Strings
    {
        public static string Lang = "zh";
        public static bool IsEn => Lang == "en";

        static readonly Dictionary<string, (string zh, string en)> Map = new()
        {
            ["app.title"] = ("看门狗 1 · DualSense 控制中心", "Watch Dogs 1 · DualSense Hub"),
            ["app.brand.sub"] = ("ctOS × PS5 旗舰适配套件", "ctOS × PS5 Full Adaptation"),

            // Navigation
            ["nav.dash"]     = ("控制台", "Dashboard"),
            ["nav.triggers"] = ("扳机与触觉", "Triggers & Haptics"),
            ["nav.audio"]    = ("喇叭与灯光", "Speaker & Lightbar"),
            ["nav.touchpad"] = ("触摸板与操控", "Touchpad & Controls"),
            ["nav.setup"]    = ("插件部署与关于", "Setup & About"),

            // Header / Status
            ["btn.start"]    = ("启动驱动", "Start Engine"),
            ["btn.stop"]     = ("停止驱动", "Stop Engine"),
            ["pill.running"] = ("驱动运行中", "Engine Active"),
            ["pill.stopped"] = ("驱动未启动", "Engine Stopped"),
            ["dev.wait"]     = ("正在检测 USB 手柄…", "Detecting USB DualSense…"),
            ["dev.none"]     = ("未检测到 DualSense（请用 USB 线直连）", "No DualSense detected (Connect via USB)"),
            ["game.wait"]    = ("等待 Watch Dogs 1 启动…", "Waiting for Watch Dogs 1…"),
            ["game.veh"]     = ("游戏中 · 驾驶模式 ({0})", "In-Game · Driving ({0})"),
            ["game.foot"]    = ("游戏中 · 步行模式", "In-Game · On Foot"),
            ["game.wanted"]  = ("通缉 {0} 星", "Wanted {0}★"),

            // Dashboard badges
            ["badge.haptics"] = ("4ch HD 音圈触觉", "4ch HD Haptics"),
            ["badge.xinput"]  = ("<2ms 原生 XInput 转译", "<2ms XInput Bridge"),
            ["badge.speaker"] = ("XAudio2 专属来电喇叭", "XAudio2 Pad Speaker"),
            ["badge.lua"]     = ("游戏 Lua 状态桥", "Lua State Bridge"),

            // Dashboard quick toggles
            ["dash.quick"]       = ("核心功能快捷开关", "Quick Switches"),
            ["dash.vpad"]        = ("内置虚拟 Xbox 手柄（ViGEm）", "Built-in Virtual Xbox Pad (ViGEm)"),
            ["dash.vpad.desc"]   = ("开启后建议在 Steam 单游戏关闭 Steam 输入，杜绝灯条与扳机冲突", "Disable Steam Input per-game to avoid trigger/LED conflicts"),
            ["dash.router"]      = ("XAudio2 专属无回声电话 / 警用电台", "Exclusive Phone & Police Radio Speaker"),
            ["dash.router.desc"] = ("自动将对方来电与警用电台抽离至手柄喇叭，艾登与路人留在音箱", "Routes callers & police radio to pad speaker, keeps Aiden on TV"),
            ["dash.autostart"]   = ("打开控制中心时自动启动驱动", "Auto-start engine on launch"),
            ["dash.autostart.d"] = ("启动本程序后静默拉起后台引擎，直接进游戏开玩", "Starts core engine silently in background when hub opens"),
            ["dash.tray"]        = ("关闭窗口时最小化到系统托盘", "Minimize to system tray on close"),
            ["dash.tray.d"]      = ("点右上角关闭仅收进托盘继续保持驱动运行（托盘右键可彻底退出）", "Keep engine running in tray when closing window"),
            ["vigem.warn.t"]     = ("未检测到 ViGEmBus 虚拟手柄驱动", "ViGEmBus Virtual Controller Driver Not Installed"),
            ["vigem.warn.d"]     = ("已开启内置虚拟 Xbox 手柄，但系统缺少 ViGEmBus 驱动；不安装则无法屏蔽 Steam 输入冲突。点击右侧即可离线一键安装。", "Built-in Virtual Xbox Pad requires ViGEmBus to avoid Steam Input conflicts. Click to install in one click."),
            ["vigem.btn.inst"]   = ("一键安装 ViGEmBus", "Install ViGEmBus"),
            ["vigem.btn.reinst"] = ("修复 / 重装 ViGEmBus", "Repair ViGEmBus"),
            ["vigem.btn.dl"]     = ("正在下载 ViGEmBus…", "Downloading ViGEmBus…"),
            ["vigem.btn.run"]    = ("等待安装完成…", "Installing…"),
            ["vigem.st.ok"]      = ("已安装就绪", "Installed & Ready"),
            ["vigem.st.miss"]    = ("未安装（推荐安装）", "Not Installed (Recommended)"),

            // Triggers & Haptics page
            ["tr.card"]      = ("自适应扳机调校（8 档武器 + 全程均匀驾驶踏板）", "Adaptive Triggers (8 Weapons + Smooth Uniform Driving Pedals)"),
            ["tr.str"]       = ("总扳机阻力倍率", "Trigger Resistance Scale"),
            ["tr.aim"]       = ("L2 举枪瞄准阻尼力度", "L2 Aim Resistance Force"),
            ["tr.preview"]   = ("实机扳机试手（选择武器体验 4 秒）", "Live Trigger Preview (4s Test)"),
            ["tr.try"]       = ("实机体验扳机", "Test Trigger Now"),
            ["tr.pausehint"] = ("提示：请先停止后台驱动再试手，以免实时循环覆盖预览效果。", "Tip: Stop engine first before live hardware preview."),
            ["ha.card"]      = ("HD 线性音圈触觉", "HD Voice-Coil Haptics"),
            ["ha.int"]       = ("HD 触觉总强度", "HD Haptics Intensity"),
            ["ha.noise"]     = ("音频环境底噪门限", "Audio Noise Floor"),
            ["ha.test"]      = ("一键 HD 触觉实机试震", "Live HD Haptics Test"),
            ["ha.t.pistol"]  = ("轻手枪击发", "Light Pistol"),
            ["ha.t.ak"]      = ("AK-47 步枪", "AK-47 Rifle"),
            ["ha.t.sniper"]  = ("M107 重狙", "M107 Sniper"),
            ["ha.t.melee"]   = ("甩棍近战重击", "Baton Melee"),
            ["ha.t.crash"]   = ("车祸重锤", "Car Crash"),
            ["ha.t.hack"]    = ("ctOS 黑入脉冲", "ctOS Hack"),

            // Audio & Lightbar page
            ["sp.card"]      = ("DualSense 内置扬声器与麦克风", "DualSense Speaker & Microphone"),
            ["sp.en"]        = ("启用手柄扬声器", "Enable Controller Speaker"),
            ["sp.en.d"]      = ("播放 ctOS 黑入三连音、来电、警用电台与换弹声", "Plays ctOS hack chimes, calls, police radio & reloads"),
            ["sp.vol"]       = ("硬件扬声器音量", "Hardware Speaker Volume"),
            ["sp.gain"]      = ("音频输出增益", "Audio Output Gain"),
            ["sp.mic"]       = ("潜行吹气声控诱饵", "Stealth Mic Blow Lure"),
            ["sp.mic.d"]     = ("Mute 静音键橙灯始终同步；此项控制是否允许吹气发诱饵", "Mute LED always syncs; toggles optional blow-to-lure"),
            ["sp.test"]      = ("高清喇叭音效试听", "Speaker SFX Preview"),
            ["sp.t.hstart"]  = ("ctOS 发起黑入", "ctOS Hack Start"),
            ["sp.t.hok"]     = ("ctOS 解锁和弦", "ctOS Hack Unlock"),
            ["sp.t.ring"]    = ("手机来电铃", "Phone Ring"),
            ["sp.t.radio"]   = ("警用无线电", "Police Radio"),
            ["sp.t.swap"]    = ("机械换弹声", "Weapon Reload"),
            ["sp.t.heart"]   = ("濒死心跳", "Heartbeat"),
            ["lb.card"]      = ("RGB 状态灯带 & 底部 5 颗白灯", "RGB Lightbar & 5 Player LEDs"),
            ["lb.idle"]      = ("待机灯效模式", "Idle Lightbar Mode"),
            ["lb.m.breath"]  = ("柔和呼吸", "Breathing"),
            ["lb.m.static"]  = ("静态常亮", "Static"),
            ["lb.m.off"]     = ("待机关灯", "Off"),
            ["lb.depth"]     = ("呼吸明暗深度", "Breathing Depth"),
            ["lb.test"]      = ("灯带状态实时预览（同步点亮手柄）", "Live Lightbar Color Preview"),
            ["lb.c.idle"]    = ("ctOS 冰蓝", "ctOS Cyan"),
            ["lb.c.hack"]    = ("黑客亮青", "Hacking"),
            ["lb.c.focus"]   = ("专注青白", "Focus Mode"),
            ["lb.c.combat"]  = ("交火琥珀", "Combat"),
            ["lb.c.wanted"]  = ("警车红蓝爆闪", "Police Flash"),
            ["lb.c.crit"]    = ("残血警报红", "Critical Red"),

            // Touchpad page
            ["tp.mapcard"]   = ("PS5 原生触摸板分区与四向手势（零键盘打字，纯手柄输入）", "PS5 Split-Click & 4-Way Native Touchpad (Zero Keyboard Typing)"),
            ["tp.leftclick"] = ("左半边按压：芝加哥大地图（0ms 瞬松扳机）", "Left-Half Click: Chicago Map (0ms Trigger Release)"),
            ["tp.rightclick"]= ("右半边按压：掏出艾登智能手机", "Right-Half Click: Aiden's Smartphone"),
            ["tp.foot.h"]    = ("步行四向滑动（对标《对马岛之魂》）", "On-Foot 4-Way Swipes"),
            ["tp.foot.up"]   = ("↑ 上滑：快速拔枪 / 收枪（△）", "↑ Up: Draw / Holster Weapon (△)"),
            ["tp.foot.dn"]   = ("↓ 下滑：专注子弹时间（R3）", "↓ Down: Focus Bullet-Time (R3)"),
            ["tp.foot.lt"]   = ("← 左滑：贴掩体 / 翻越（○）", "← Left: Take Cover / Vault (○)"),
            ["tp.foot.rt"]   = ("→ 右滑：快速黑入 / 互动（□）", "→ Right: Quick Hack / Interact (□)"),
            ["tp.veh.h"]     = ("车内四向滑动（电台与视角完美兼容）", "In-Vehicle 4-Way Swipes"),
            ["tp.veh.up"]    = ("↑ 上滑：切换驾驶视角（十字键左）", "↑ Up: Switch Camera View"),
            ["tp.veh.dn"]    = ("↓ 下滑：鸣笛按喇叭（L3）", "↓ Down: Honk Horn (L3)"),
            ["tp.veh.rt"]    = ("→ 右滑：切换下一首歌曲", "→ Right: Next Radio Track"),
            ["tp.veh.lt"]    = ("← 左滑：开启 / 关闭车载电台", "← Left: Toggle Car Radio On/Off"),
            ["tp.cfgcard"]   = ("触摸板灵敏度设置", "Touchpad Settings"),
            ["tp.en"]        = ("启用触摸板滑动手势", "Enable Touchpad Swipe Gestures"),
            ["tp.en.d"]      = ("左右分半物理按压始终有效；此项控制四向滑动手势", "Split physical clicks always work; toggles 4-way swipes"),
            ["tp.dead"]      = ("防误触滑动死区", "Swipe Deadzone"),

            // Gyro Aiming section (in Touchpad & Controls page)
            ["gy.card"]      = ("体感射击瞄准（陀螺仪 · 可选）", "Gyro Aiming for Shooting (Optional)"),
            ["gy.card.d"]    = ("兼容普通 DS5 / DSE 及原版 / Mod 版；自动读取出厂 0x05 标定与静止归零，默认关闭", "Works on DS5 & DSE, Vanilla & Mods; factory 0x05 calibration + auto-zero (Off by default)"),
            ["gy.out"]       = ("输出引擎", "Output Engine"),
            ["gy.out.stick"] = ("虚拟右摇杆 · 抗死区（推荐）", "Virtual Right Stick · Anti-Deadzone (Recommended)"),
            ["gy.out.mouse"] = ("原生鼠标 · 1:1 零死区", "Native Mouse · 1:1 Zero-Deadzone"),
            ["gy.hint.stick"]= ("通过内置虚拟手柄输出，绝不触发键鼠按键提示闪烁，保留原生辅助瞄准（需启用 ViGEmBus）。", "Outputs via virtual Xbox pad with zero KB/M prompt flicker and native aim assist (requires ViGEmBus)."),
            ["gy.hint.mouse"]= ("通过 SendInput 发送 1:1 亚像素鼠标位移，无需 ViGEmBus 也能用；移动时屏幕按键提示可能短暂闪切键鼠。", "Sends 1:1 sub-pixel mouse motion via SendInput (works without ViGEmBus; HUD icons may briefly flicker)."),
            ["gy.act"]       = ("触发方式", "Activation"),
            ["gy.act.l2"]    = ("仅按住 L2 举枪", "Hold L2 to Aim"),
            ["gy.act.always"]= ("始终开启", "Always On"),
            ["gy.space"]     = ("水平转向轴", "Horizontal Axis"),
            ["gy.sp.hybrid"] = ("混合（推荐）", "Hybrid (Rec.)"),
            ["gy.sp.yaw"]    = ("仅平转", "Yaw Only"),
            ["gy.sp.roll"]   = ("仅侧倾", "Roll Only"),
            ["gy.sx"]        = ("水平灵敏度", "Horizontal Sensitivity"),
            ["gy.sy"]        = ("垂直灵敏度", "Vertical Sensitivity"),
            ["gy.adz"]       = ("右摇杆抗死区补偿", "Stick Anti-Deadzone"),
            ["gy.smooth"]    = ("防抖平滑强度", "Jitter Smoothing"),
            ["gy.invx"]      = ("反转水平轴", "Invert X"),
            ["gy.invy"]      = ("反转垂直轴", "Invert Y"),
            ["gy.veh"]       = ("车内按 L2 瞄准也启用", "Allow While Aiming in Vehicle"),

            // Setup & About page
            ["st.card"]      = ("游戏插件一键部署（无需手动复制文件）", "One-Click Game Plugin Deployment"),
            ["st.dir"]       = ("Watch Dogs 1 游戏根目录", "Watch Dogs 1 Game Folder"),
            ["st.browse"]    = ("浏览…", "Browse…"),
            ["st.install"]   = ("一键安装 / 更新游戏插件", "Install / Update Plugins"),
            ["st.uninstall"] = ("卸载游戏插件", "Uninstall Plugins"),
            ["st.ok"]        = ("已安装并同步最新版", "Installed & Up-to-Date"),
            ["st.miss"]      = ("未安装", "Not Installed"),
            ["st.nt.ok"]     = ("已就绪（可加载 Lua/ASI）", "Ready (Loads Lua & ASI)"),
            ["st.nt.asi"]    = ("仅有 ASI（缺少 NexusTools）", "ASI Only (NexusTools Missing)"),
            ["st.nt.miss"]   = ("未检测到（纯原版必装前置）", "Not Detected (Required for Vanilla)"),
            ["st.nt.warn.t"] = ("未检测到 NexusTools 前置加载器（纯原版必看）", "NexusTools Mod Loader Not Detected (Vanilla Notice)"),
            ["st.nt.warn.d"] = ("纯原版《看门狗 1》需先安装 TroploNexusTools（含 ASI 加载器）才会加载 ds5_bridge 与来电喇叭插件。未安装时套件会自动进入「独立兜底模式」：仍有基础 HD 音圈震动、L2/R2 举枪扳机与体感射击，但完整 8 档武器/GTA6 车感/专属电话喇叭与通缉灯效需安装前置后解锁。", "Vanilla Watch Dogs 1 requires TroploNexusTools (with ASI Loader) to run ds5_bridge and zDS5AudioRouter.asi. Without it, the suite automatically falls back to Standalone Mode (native XInput-to-HD LRA rumble, basic aim/fire triggers & gyro still work; install NexusTools for 8-tier weapons, driving triggers, pad-speaker calls & wanted LEDs)."),
            ["st.tips"]      = ("推荐搭配与最佳体验指南（第三方 Mod 请自行从 Nexus Mods 下载）", "Recommended Companion Mods & Tips"),
            ["st.tips.body"] = (
                "• 请在 Steam 右键 Watch Dogs → 属性 → 控制器，选择「禁用 Steam 输入」，由本程序内置 ViGEm 接管。\n" +
                "• 推荐搭配 Nexus Mods #577「DualSense Button Prompts」获取原生 PS5 按键图标。\n" +
                "• 推荐搭配 Nexus Mods #393「systemdetection64 PATCHED」修复高刷/多核电脑 3 分钟启动卡顿。\n" +
                "• 若使用 Windy City V3 整合包，请在 NexusTools 勾选 Show Advanced Graphics Options 解锁进阶画质。",
                "• Disable Steam Input per-game in Steam Properties so built-in ViGEm handles XInput cleanly.\n" +
                "• Recommended: Nexus Mods #577 (DualSense Button Prompts) for native PS5 button icons.\n" +
                "• Recommended: Nexus Mods #393 (systemdetection64 PATCHED) to fix slow startup on modern PCs.\n" +
                "• All audio & haptics run cleanly on 2ch Stereo HDMI/speakers without changing Windows audio format."
            ),
            ["st.tools"]     = ("快捷工具", "Utilities"),
            ["st.opencfg"]   = ("编辑 config.ini", "Edit config.ini"),
            ["st.opendir"]   = ("打开程序目录", "Open App Folder"),
            ["st.reset"]     = ("恢复默认配置", "Reset Defaults"),
            ["st.diag"]      = ("导出诊断日志", "Export Diagnostic Log"),
            ["st.update"]    = ("检查更新", "Check Updates"),
            ["st.checking"]  = ("检查中…", "Checking…"),
            ["tray.diag"]    = ("导出诊断日志（反馈问题）", "Export Diagnostic Log"),
            ["ota.title"]    = ("发现新版本 v{0}（当前 v{1}）", "Update Available: v{0} (Current v{1})"),
            ["ota.desc"]     = ("支持一键在线无损更新，自动保留你的配置与日志。", "One-click OTA update — preserves your config.ini and logs."),
            ["ota.btn.now"]  = ("立即在线更新", "Update Now"),
            ["ota.btn.notes"]= ("查看说明", "Release Notes"),
            ["ota.btn.dl"]   = ("正在下载 {0}%…", "Downloading {0}%…"),
            ["ota.btn.apply"]= ("正在应用并重启…", "Applying & Restarting…"),

            // Toast messages
            ["msg.saved"]    = ("配置已自动保存（运行中的驱动约 1 秒内热重载生效）", "Settings saved (live engine hot-reloads within ~1s)"),
            ["msg.started"]  = ("后台驱动已启动，直接进游戏即可体验！", "Engine started! Launch Watch Dogs 1 to play."),
            ["msg.stopped"]  = ("后台驱动已停止", "Engine stopped"),
            ["msg.noengine"] = ("未找到 core\\DS5Engine.exe，请检查文件完整性", "core\\DS5Engine.exe not found"),
            ["msg.installed"]= ("已成功部署 ds5_bridge 与 zDS5AudioRouter.asi 至游戏目录！", "Successfully installed ds5_bridge & zDS5AudioRouter.asi!"),
            ["msg.removed"]  = ("已从游戏目录卸载本套件插件", "Plugins removed from game directory"),
            ["msg.badpath"]  = ("该目录下未找到 bin\\Watch_Dogs.exe，请选择正确的游戏根目录", "bin\\Watch_Dogs.exe not found in selected folder"),
            ["msg.locked"]   = ("游戏正在运行中，请先退出 Watch Dogs 后再安装/更新插件", "Game is currently running — please close Watch Dogs first"),
            ["msg.diag.ok"]  = ("诊断日志已导出！请将该文件发给开发者或提交至 GitHub Issue", "Diagnostic log exported! Send this file to the developer or GitHub Issues"),
            ["msg.diag.err"] = ("导出诊断日志失败：{0}", "Failed to export diagnostic log: {0}"),
            ["msg.vigem.ok"] = ("ViGEmBus 驱动安装成功！若后台驱动已在运行，重启驱动即可生效", "ViGEmBus installed! Restart the engine if it is already running."),
            ["msg.vigem.cancel"] = ("ViGEmBus 安装未完成或已取消，你可随时在控制台再次点击安装", "ViGEmBus installation was canceled or incomplete."),
            ["msg.vigem.err"] = ("ViGEmBus 安装失败：{0}", "ViGEmBus install failed: {0}"),
            ["msg.vigem.startwarn"] = ("驱动已启动，但未检测到 ViGEmBus 虚拟手柄驱动（建议在控制台一键安装）", "Engine started, but ViGEmBus driver is missing (click Install on Dashboard)"),
            ["msg.ota.latest"]  = ("当前已是最新版本（v{0}）", "You are already on the latest version (v{0})"),
            ["msg.ota.found"]   = ("发现新版本 v{0}！可在控制台横幅一键在线更新", "New version v{0} available! Click Update Now on Dashboard."),
            ["msg.ota.checkerr"]= ("检查更新失败（{0}），请检查网络或稍后重试", "Update check failed ({0})"),
            ["msg.ota.dlerr"]   = ("在线更新失败：{0}（可点「查看说明」手动下载）", "OTA update failed: {0} (click Release Notes to download manually)"),
        };

        public static string T(string key, params object[] args)
        {
            if (!Map.TryGetValue(key, out var pair)) return key;
            string s = IsEn ? pair.en : pair.zh;
            return args.Length > 0 ? string.Format(s, args) : s;
        }
    }
}
