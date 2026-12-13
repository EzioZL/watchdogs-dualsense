# 看门狗 1 × PS5 DualSense / DualSense Edge 旗舰适配套件

> **v1.1.3 更新提示**　请退出游戏，更新控制中心后，到「插件部署与关于」点击一次「安装 / 更新游戏插件」。可在同页创建桌面快捷方式。控制台会显示当前反馈来源，摇杆预测为实验功能，原版实机效果待反馈。

<p align="center">
  <strong>为《看门狗 1》(2014) 打造的索尼第一方级 PS5 手柄全特性适配</strong><br/>
  8 档自适应扳机 · 4 声道真实 HD 音圈触觉 · XAudio2 专属无回声电话/警用电台 · PS5 原生分区触摸板 · 动态 RGB 灯带
</p>

<p align="center">
  <a href="README.md"><strong>English README</strong></a> ·
  <a href="#3-步快速上手">快速上手</a> ·
  <a href="#核心特性一览">核心特性</a> ·
  <a href="#从源码编译">源码编译</a> ·
  <a href="CHANGELOG.md">更新日志</a>
</p>

<p align="center">
  <img src="docs/images/zh_01_dash.png" alt="看门狗 1 DualSense 控制中心" width="820"/>
</p>

---

## 核心特性一览

本开源套件为 **Watch Dogs 1 (PC v1.06.329)** 补齐完整的新世代 PlayStation 5 DualSense / DualSense Edge 硬件体验，支持**原版**与 **Windy City V3** 大型整合包，直接兼容标准 2 声道立体声 HDMI / 电视 / 音箱，无需魔改 Windows 音频格式。

- **8 档自适应扳机 + GTA6 两段式油门**
  - 按武器重量自动分层（轻/重手枪、冲锋枪、突击步枪、轻机枪、霰弹枪、精准狙击、重型榴弹）：L2 差异化举枪阻尼，R2 清晰二道火击发墙 / 高频机械连发反推。
  - 车辆 R2 两段式渐进油门 + 换挡顿挫 + L2 渐进 ABS 刹车；打开芝加哥大地图或暂停菜单 **0ms 瞬松零咔哒**。
- **真实 4 声道 USB HD 音圈触觉 + `<2ms` 原生 XInput 转译**
  - 直接通过 USB 4ch 48kHz 音频流驱动线性音圈（彻底告别传统转子马达“嗡嗡响”）。
  - 实时拦截原生游戏 XInput 物理震动并转译为 HD 宽频冲击波：车祸重锤、撞断路灯与垃圾桶、甩棍二段式近战重击、多层枪械后坐力与枪机复进咔哒。
- **XAudio2 专属无回声电话 / 警用电台 + ctOS 三阶段黑入音效**
  - 通过自研 `zDS5AudioRouter.asi` 直接在 XAudio2 层提取对方来电人声与警用无线电，从手柄内置喇叭独占输出（内置整句锁定与 16 秒通话会话记忆），同时保持艾登本人与街道路人留在主音箱。
  - 合成高清 3 阶段 ctOS 黑入音效（发起光纤注入 → 长按数字握手滴答 → 三音阶解锁和弦）。
- **PS5 原生分半按压 + 四向滑动触摸板（零键盘打字干扰）**
  - **左半边按压**：芝加哥大地图（0ms 瞬松扳机） ｜ **右半边按压**：艾登智能手机
  - **步行四向滑动**：`↑` 拔枪/收枪（△） ｜ `↓` 专注子弹时间（R3） ｜ `←` 掩体/翻越（○） ｜ `→` 快速黑入/互动（□）
  - **车内四向滑动**：`↑` 切换视角 ｜ `↓` 鸣笛（L3） ｜ `→` 下一首歌 ｜ `←` 开关车载电台
- **可选体感射击瞄准（陀螺仪 · 默认关闭）**
  - 在「触摸板与操控」页随时开启，自动读取 Sony 出厂 `0x05` IMU 标定表（同步识别 DualSense Edge 固件预标定 IMU）与静止自动归零，支持改参数免重启实时热重载。
  - 提供**虚拟右摇杆 · 抗死区（零图标闪烁、推荐）**与**原生鼠标 · 600Hz 纯键鼠防卡顿接管**双引擎，支持原版、Windy City 整合包及纯无 Mod 独立模式。
- **动态 RGB 灯带 & 底部 5 颗白灯 & 麦克风静音同步**
  - 联动 ctOS 冰蓝、黑客亮青、专注青白、交火琥珀、通缉警车红蓝爆闪、残血警报红；Mute 静音键橙灯实时同步，支持可选潜行吹气声控诱饵。
- **极简单一入口现代化暗黑控制中心**
  - 根目录仅有 `WatchDogs_DS5.exe` 一个可执行入口，支持后台托盘驻留、中英即时切换、扳机/触觉/喇叭/灯带一键实机试手，以及游戏插件一键部署与卸载。

---

## 界面预览

| 扳机与 HD 触觉调校 | 扬声器试听与 RGB 灯带 |
|---|---|
| ![扳机与触觉](docs/images/en_02_triggers.png) | ![喇叭与灯光](docs/images/en_03_audio.png) |

| PS5 触摸板手势图解 | 游戏插件一键部署 |
|---|---|
| ![触摸板](docs/images/en_04_touchpad.png) | ![插件部署](docs/images/en_05_setup.png) |

---

## 3 步快速上手

### 运行环境
- Windows 10 / 11（64 位）
- **USB 数据线直连** DualSense / DualSense Edge 手柄，或使用工作在原生 DualSense 模式的 USB 无线桥接适配器（如 **树莓派 Pico 2 W `DS5Dongle`**、**HauteAdapter** 等）
- [.NET 6.0 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/6.0)
- [ViGEmBus 驱动](https://github.com/nefarius/ViGEmBus/releases)

### 安装步骤
1. 在 Steam 右键 *Watch Dogs* → **属性** → **控制器** → 选择 **「禁用 Steam 输入」**，由本套件内置 ViGEm 虚拟手柄接管，避免 Steam 抢占灯带和扳机。
2. 在 [Releases](../../releases) 下载最新版 `DS5WatchDogs-vX.Y.Z-win64.zip` 解压到任意位置，双击打开 **`WatchDogs_DS5.exe`**。
   - 首次使用请点左侧 **「插件部署与关于」**，确认游戏目录后点击 **「一键安装 / 更新游戏插件」**。
3. 回到 **「控制台」** 点击 **「启动驱动」**，直接进游戏即可体验！

---

## 推荐第三方搭配 Mod（本包不捆绑，请自行下载）

> **开源规范声明**：本发布包严格只包含本项目原创开源代码与编译产物，不捆绑任何第三方 Mod、游戏原文件或外部 DLL。

- **原生 PS5 按键图标**：[DualSense Button Prompts (Nexus Mods #577)](https://www.nexusmods.com/watchdogs/mods/577)
- **修复多核电脑启动卡顿**：[systemdetection64 PATCHED (Nexus Mods #393)](https://www.nexusmods.com/watchdogs/mods/393)
- **Windy City V3 整合包**：完全兼容；若进阶画质灰掉，在 NexusTools 勾选 `Show Advanced Graphics Options` 即可解锁。

---

## 从源码编译

1. 编译 `zDS5AudioRouter.asi`：在 **x64 Native Tools Command Prompt for VS 2022** 进入 `asi/` 目录执行 `build-asi.bat`。
2. 打包便携版发布包（需安装 .NET 6 SDK x64）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File build-dist.ps1
   ```

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
