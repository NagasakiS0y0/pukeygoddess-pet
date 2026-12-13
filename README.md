# pukeygoddess-pet

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?style=flat-square)
![Framework](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square)
![License](https://img.shields.io/badge/Code%20License-MIT-green?style=flat-square)

一款基于 **.NET 10 WPF + Win32/DWM** 开发的轻量级 Windows 桌面宠物小工具，主角为游戏《酒鬼女神的酒诡》的女主角**樊醺儿**。

她能够实时感知桌面上所有可见窗口的几何外轮廓，沿着**桌面空白区最外圈**贴边连续爬行，支持音乐播放联动蹦迪、定时讨酒共饮（三阶段分级动画）、晃动窗口掉落晕眩等丰富互动！

---

## ✨ 核心特性

- **多窗口外轮廓 / 焦点窗口贴边爬行**
  - 通过 Win32 / DWM (`DWMWA_EXTENDED_FRAME_BOUNDS`) 精准获取去除阴影后的窗口边界，支持在「**多窗口最外圈**」与「**焦点窗口与屏幕边**」两种爬行范围之间自由切换；
  - 自动封堵挤不下身高的窄缝，支持**转角优化**（绕凸角时底边藏入窗口角内并贴合圆角裁剪）、凹凸拐角平滑转向、随机调头、随机爬行速度（`20~600px/s`）及「**！？区区？！**」区状蠕动模式（幅度与频率独立可调）；
  - 窗口最大化时自动退化为贴合屏幕工作区四边内侧爬行；支持多显示器拖拽切换与原生 VSync 高刷流畅渲染。
- **物理跟随、惯性扔出与掉落晕眩互动**
  - 拖动或缩放她所在窗口时实时贴边跟随；
  - 关闭/最小化脚下窗口、或**抓住窗口标题栏快速猛晃**把她晃下来，都会触发自由落体 → 砸到下方窗口顶边或屏幕底边 → Q 弹压扁回弹 + 旋转手绘眩晕星星约 1.6 秒 → 起身继续爬（猛晃掉落带 450ms 防同窗口误接保护）；
  - 透明区域 100% 系统级鼠标穿透，不透明区域支持自由拖拽与**惯性甩出**（贴近边缘轻放吸附，快速甩手按抛物线飞出并在屏幕边缘弹性反弹后落地晕倒）。
- **电脑播放音乐律动 & BPM 踩点（实验性）**
  - 零第三方依赖接入 Windows Core Audio (WASAPI Loopback) 实时检测持续音频输出（自动过滤短暂提示音，支持切换耳机/蓝牙自动重连）；
  - 检测到音乐播放时，无论正立、挂在侧边还是倒挂顶边，都会立刻按当前边缘角度就地随机轮播 `jumping` / `shaking` 跃动动画；
  - 内置实时频谱起音 + 自相关 BPM 估计 + 锁相环（PLL）相位追踪，鼓点明显的曲目可自动锁定节拍踩点跃动（支持设置页实时查看检测 BPM 与一键开关）。
- **定时想喝酒 & 三阶段共饮系统**
  - 每隔一定随机时间（默认 3~6 分钟，可调）触发“想喝酒了”弹跳团子状态，单击即可与她共饮；
  - 先播举杯动画，再随机触发开心 / 不开心两种结果动画并尾帧自然停留；
  - 按当日累计饮酒杯数自动切换阶段：**1~3 杯（1 阶段）**、**4~6 杯（2 阶段）**、**7 杯及以上（3 阶段）**，跨天自动清零。
- **开启 / 关闭仪式 & 灵活外观控制**
  - 启动播放专属登场动画，退出时播完告别动画后优雅关闭（再次点击退出可立即结束）；
  - 精简右键/托盘菜单聚焦高频操作，分组设置界面支持调节角色高度（`28~260px`）、爬行底部裁切（`0%~60%`，可自由调至仅露到嘴或探头偷瞄）、爬行速度（`20~600px/s`）、想喝酒频率、完全鼠标穿透、全屏游戏/视频自动隐藏与开机自启。

---

## 📦 下载与运行

### 方式一：直接下载（推荐）
前往本仓库的 **[Releases](../../releases)** 页面下载最新版本（完整版本变更请查看 [CHANGELOG.md](./CHANGELOG.md)）：
- **`pukeygoddess-pet-win-x64-standalone.exe`**（独立免环境单文件版，约 83 MB，推荐）：下载后直接双击即可运行，无需解压也无需安装 .NET 运行时。
- **`pukeygoddess-pet-win-x64.exe`**（轻量单文件版，约 11 MB）：需要本机已安装 [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)。

### 方式二：从源码编译运行

环境要求：Windows 10 / 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
# 直接调试运行
dotnet run --project src/FxePet/FxePet.csproj

# 打包轻量单文件 exe（依赖本机 .NET 10 Desktop Runtime）
dotnet publish src/FxePet/FxePet.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=None -o dist

# 打包独立免环境压缩单文件 exe（约 83 MB，无需目标机器安装 .NET）
dotnet publish src/FxePet/FxePet.csproj -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o dist-standalone
```

---

## 🎮 交互操作一览

| 操作 | 效果 |
| --- | --- |
| **左键按住拖动 / 甩出人物** | 轻放到任意窗口边、屏幕边或其他显示器吸附；快速甩手松开按抛物线惯性扔出并反弹落地晕倒 |
| **左键单击人物**（想喝酒状态时） | 与她共饮一杯（播举杯 + 对应阶段随机结果动画，并累计今日杯数） |
| **右键人物 / 托盘图标** | 唤出快捷菜单（请她喝一杯、暂停/隐藏、调头、随机换位置、完全穿透、设置、退出等） |
| **双击托盘图标** | 快速切换显示 / 隐藏 |
| **关闭或猛晃她所在的窗口** | 触发掉落 + 压扁回弹 + 头顶眩晕星星动画 |

配置文件持久化保存在：`%LocalAppData%\pukeygoddess-pet\settings.json`。

---

## 🗂️ 项目结构

```text
src/FxePet/
├── Assets/                  # 预处理后的等高透明序列帧、事件动图图集与托盘图标
├── Core/
│   ├── AppSettings.cs       # 配置持久化、每日杯数分级与开机自启管理
│   ├── ClipLibrary.cs       # 归一化事件精灵图集懒加载与逐帧时序管理
│   ├── PetController.cs     # 爬行、拐角、物理掉落晕眩、音乐跃动与共饮状态机
│   └── WindowMotionTracker.cs # 窗口位移跟随与猛晃检测器
├── Geometry/
│   ├── ContourModels.cs     # 边界段与闭合回路几何模型
│   └── ContourBuilder.cs    # 多窗口布尔差集、窄缝封堵与射线落点引擎
├── Native/
│   ├── Win32Api.cs          # Win32 / DWM / Shell P/Invoke 封装
│   ├── DesktopWindowScanner.cs # DWM 无阴影窗口扫描与全屏游戏/视频识别
│   ├── AudioActivityDetector.cs # WASAPI 音频电平检测器
│   └── BeatSyncEngine.cs    # WASAPI Loopback 实时 BPM 与 PLL 节拍相位引擎
└── UI/
    ├── PetCanvas.cs         # WPF 硬件加速精灵渲染与手绘风眩晕星星绘制
    ├── PetWindow.xaml(.cs)  # 透明置顶无焦点窗口与点击/拖拽分离处理
    ├── TrayManager.cs       # 系统托盘图标与右键菜单管理
    └── SettingsWindow.xaml(.cs) # 深色主题设置面板
```

---

## ⚖️ 开源协议与版权声明

- **源代码**：本项目的所有源代码采用 [MIT License](./LICENSE) 开源。
- **美术与角色素材**：本项目中的角色**樊醺儿**形象及 `src/FxePet/Assets/` 下所有衍生动画素材均源自游戏 **《酒鬼女神的酒诡》**，其著作权归游戏原作者/版权方所有。本项目为**非商业性质的同人交流与学习项目**，严禁将相关角色素材用于任何商业用途；如版权方认为存在不妥，请联系移除相关素材。
