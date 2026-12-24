# pukeygoddess-pet

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20%7C%20macOS%2013%2B-0078D6?style=flat-square)
![Framework](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square)
![macOS](https://img.shields.io/badge/macOS-Swift%20AppKit-F05138?style=flat-square)
![License](https://img.shields.io/badge/Code%20License-MIT-green?style=flat-square)

一款面向 **Windows（.NET 10 WPF + Win32/DWM）** 与 **macOS Apple Silicon（Swift + AppKit）** 的轻量级桌面宠物小工具，主角为游戏《酒鬼女神的酒诡》的女主角**梵醺儿**（macOS 版说明详见 [macOS/README.md](./macOS/README.md)）。

她能够实时感知桌面上所有可见窗口的几何外轮廓，沿着**桌面空白区最外圈**贴边连续爬行，支持音乐播放联动蹦迪、定时讨酒共饮（三阶段分级动画）、晃动窗口掉落晕眩等丰富互动！

---

## ✨ 核心特性

- **多窗口外轮廓 / 焦点窗口贴边爬行**
  - 通过 Win32 / DWM (`DWMWA_EXTENDED_FRAME_BOUNDS`) 精准获取去除阴影后的窗口边界，支持在「**多窗口最外圈**」与「**焦点窗口与屏幕边**」两种爬行范围之间自由切换；
  - 自动封堵挤不下身高的窄缝，支持**转角优化**（绕凸角时底边藏入窗口角内并贴合圆角裁剪）、凹凸拐角平滑转向、随机调头、随机爬行速度（`20~600px/s`）及「**！？区区？！**」区状蠕动模式（幅度与频率独立可调）；
  - 窗口最大化时自动退化为贴合屏幕工作区四边内侧爬行；支持**多显示器拖拽切换**、**跨多屏无缝漫游**（兼容异形拼接、负坐标与混合 DPI 视觉一致）以及原生 VSync 高刷流畅渲染。
- **物理跟随、惯性扔出与掉落晕眩互动**
  - 拖动或缩放她所在窗口时实时贴边跟随；
  - 关闭/最小化脚下窗口、或**抓住窗口标题栏快速猛晃**把她晃下来，都会触发自由落体 → 砸到下方窗口顶边或屏幕底边 → Q 弹压扁回弹 + 旋转手绘眩晕星星约 1.6 秒 → 起身继续爬（猛晃掉落带 450ms 防同窗口误接保护）；
  - 透明区域 100% 系统级鼠标穿透，不透明区域支持自由拖拽与**惯性甩出**（贴近边缘轻放吸附，快速甩手按抛物线飞出并在屏幕边缘弹性反弹后落地晕倒）。
- **电脑播放音乐律动 & BPM 踩点（实验性）**
  - 零第三方依赖接入 Windows Core Audio (WASAPI) 进程级音频会话过滤与 Loopback 捕获，支持「**全部程序** / **进程白名单**」切换（预置网易云、QQ 音乐、Spotify、酷狗、Apple Music 等常见音乐软件，避免游戏/语音/底噪误触发）；
  - 检测到音乐播放时，无论正立、挂在侧边还是倒挂顶边，都会立刻按当前边缘角度就地随机轮播 `jumping` / `shaking` 跃动动画；
  - 内置纯内存长窗口累积 BPM 直方图 + 锁相环（PLL）相位追踪（不写额外文件、不记录听歌历史），鼓点明显的曲目可稳定锁定节拍踩点跃动。
- **定时想喝酒 & 三阶段共饮系统**
  - 每隔一定随机时间（默认 3~6 分钟，可调）触发“想喝酒了”弹跳团子状态，单击即可与她共饮；
  - 先播举杯动画，再随机触发开心 / 不开心两种结果动画并尾帧自然停留；
  - 按当日累计饮酒杯数自动切换阶段：**1~3 杯（1 阶段）**、**4~6 杯（2 阶段）**、**7 杯及以上（3 阶段）**，跨天自动清零。
- **开启 / 关闭仪式、直播模式与黑粉主题设置**
  - 启动播放专属登场动画，退出时播完告别动画后优雅关闭（再次点击退出可立即结束）；
  - 内置**直播模式**：按需弹出独立透明镜像窗 `pukeygoddess-pet Live`，支持 OBS / 直播姬 WGC 窗口采集保留原生透明通道（关闭即销毁，普通模式零开销）；
  - 黑底樱粉三页签设置界面（保留细粉滑条并支持步进/手输精确数值），支持角色高度（`28~260px`）、底部裁切（`0%~60%`）、桌宠亮度（`30%~140%`）、桌宠透明度（`15%~100%`）、爬行速度（`20~600px/s`）、随机调头概率（`0%~100%`）、自定义喝酒转阶段杯数、喝酒时总是开心、完全鼠标穿透、全屏游戏/视频自动隐藏、开机自启与软件内一键检查 GitHub Releases 更新。

---

## 📦 下载与运行

### 方式一：直接下载（推荐）
前往本仓库的 **[Releases](../../releases)** 页面下载对应平台版本（完整版本变更请查看 [CHANGELOG.md](./CHANGELOG.md)）：
- **Windows**：
  - **`pukeygoddess-pet-win-x64-standalone.exe`**（独立免环境单文件版，约 64 MB，推荐）：下载后直接双击即可运行，无需解压也无需安装 .NET 运行时。
  - **`pukeygoddess-pet-win-x64.exe`**（轻量单文件版，约 2.8 MB）：需要本机已安装 [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)。
- **macOS（Apple Silicon，macOS 13+）**：
  - **`PukeyGoddessPet-1.6.0-macOS-arm64.dmg`**（或 Releases 中最新的 `mac-v*`）：打开后将 `PukeyGoddessPet` 拖入「应用程序」文件夹运行（使用临时签名，首次启动可能需要在系统设置中允许运行；BPM 踩点需在「设置 → 互动」中单独开启并授权系统录音）。支持直播模式透明采集窗、亮度（`30%~140%`）与透明度（`15%~100%`）调节与软件内手动检查更新。

### 方式二：从源码编译运行

**Windows**：环境要求 Windows 10 / 11 + [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
# 直接调试运行
dotnet run --project src/FxePet/FxePet.csproj

# 打包轻量单文件 exe（依赖本机 .NET 10 Desktop Runtime）
dotnet publish src/FxePet/FxePet.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=None -o dist

# 打包独立免环境压缩单文件 exe（约 64 MB，无需目标机器安装 .NET）
dotnet publish src/FxePet/FxePet.csproj -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o dist-standalone
```

**macOS（Apple Silicon）**：环境要求 macOS 13+ 与 Xcode Command Line Tools (`swiftc`)

```zsh
# 构建 macOS/dist/PukeyGoddessPet.app（自动打包 src/FxePet/Assets）
./macOS/build.sh

# 运行几何、晃动与 BPM 回归测试
cd macOS
swiftc -O -target arm64-apple-macos13.0 Track.swift Outline.swift Music.swift Playback.swift Seam.swift TrackChecks.swift -o dist/checks
./dist/checks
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

配置文件持久化保存位置：
- Windows：`%LocalAppData%\pukeygoddess-pet\settings.json`
- macOS：`~/Library/Application Support/PukeyGoddessPet/settings.json`（新增偏好存于 `UserDefaults`）

---

## 🗂️ 项目结构

```text
src/FxePet/
├── Assets/                  # 预处理后的等高透明序列帧、事件动图图集与托盘图标
├── Core/
│   ├── AppSettings.cs       # 配置持久化、每日杯数分级与开机自启管理
│   ├── AppUpdater.cs        # GitHub Releases 版本检查与一键下载自替换更新器
│   ├── ClipLibrary.cs       # 归一化事件精灵图集懒加载与闲置自动内存释放
│   ├── PetController.cs     # 爬行、拐角、物理掉落晕眩、音乐跃动与共饮状态机
│   └── WindowMotionTracker.cs # 窗口位移跟随与猛晃检测器
├── Geometry/
│   ├── ContourModels.cs     # 边界段与闭合回路几何模型
│   └── ContourBuilder.cs    # 多窗口布尔差集、窄缝封堵与射线落点引擎
├── Native/
│   ├── Win32Api.cs          # Win32 / DWM / Shell P/Invoke 封装
│   ├── DesktopWindowScanner.cs # DWM 无阴影窗口扫描与全屏游戏/视频识别
│   ├── AudioSessionFilter.cs # WASAPI 进程级音频会话白名单过滤器
│   └── BeatSyncEngine.cs    # WASAPI Loopback 纯内存长窗口 BPM 与 PLL 节拍引擎
└── UI/
    ├── PetCanvas.cs         # WPF 共享精灵渲染器与手绘风眩晕星星绘制
    ├── PetWindow.xaml(.cs)  # 透明置顶无焦点窗口与原生 VSync 高刷渲染
    ├── LiveCaptureWindow.cs # 独立透明直播采集镜像窗（WGC 兼容，按需创建）
    ├── TrayManager.cs       # 纯 Win32 系统托盘图标与黑底樱粉 WPF 右键菜单
    ├── Controls/NumericStepper.xaml(.cs) # 暗粉主题步进微调与手动输入控件
    └── SettingsWindow.xaml(.cs) # 黑底樱粉三页签深色主题设置面板

macOS/
├── Pet.swift                # AppKit 悬浮窗、动画状态机、共饮与菜单栏 🍶 入口
├── Track.swift              # 多窗口外轮廓、Dock 贴边与窄缝判定
├── Outline.swift            # 几何回路合并与裁切路径计算
├── Motion.swift             # 跟随、晃动掉落、拖拽吸附与抛物线扔出
├── Crossing.swift           # 跨显示器边缘穿越与冷却控制
├── Seam.swift               # 屏幕接缝与边缘辅助计算
├── Music.swift              # 系统音频活跃度与 ScreenCaptureKit BPM 检测
├── Playback.swift           # 节拍相位追踪与音律同步
├── Preferences.swift        # 设置面板（外观、直播模式、检查更新）与登录自启
├── NumberField.swift        # 滑条旁的数值步进输入框
├── Tuning.swift             # 数值范围、喝酒阶段与随机调头规则
├── Live.swift               # 直播模式透明采集镜像窗（PukeyGoddessPet Live）
├── Updater.swift            # 手动检查 GitHub Releases 更新（免 API 限流）
├── TrackChecks.swift        # 几何、晃动、BPM、设置与更新回归测试
├── build.sh                 # Swift 编译、资源打包与临时签名脚本
└── package-dmg.py           # 拖拽安装 DMG 打包与验证脚本
```

---

## ⚖️ 开源协议与版权声明

- **源代码**：本项目的所有源代码采用 [MIT License](./LICENSE) 开源。
- **美术与角色素材**：本项目中的角色**梵醺儿**形象及 `src/FxePet/Assets/` 下所有衍生动画素材均源自游戏 **《酒鬼女神的酒诡》**，其著作权归游戏原作者/版权方所有。本项目为**非商业性质的同人交流与学习项目**，严禁将相关角色素材用于任何商业用途；如版权方认为存在不妥，请联系移除相关素材。
