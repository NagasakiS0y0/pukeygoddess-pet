import AppKit
import ServiceManagement

/// Raw values are the slider tags.
enum Setting: Int {
    case height = 1, crop, speed, wriggleAmount, wriggleFrequency, thirst, brightness, opacity, turnChance, secondStage, thirdStage

    var range: ValueRange {
        switch self {
        case .height: return ValueRange(lo: 28, hi: 260, step: 10)
        case .crop: return ValueRange(lo: 0, hi: 60, step: 5)
        case .speed: return ValueRange(lo: 20, hi: 600, step: 20)
        case .wriggleAmount: return ValueRange(lo: 10, hi: 100, step: 10)
        case .wriggleFrequency: return ValueRange(lo: 0.5, hi: 5, step: 0.5, decimals: 1)
        case .thirst: return ValueRange(lo: 1, hi: 15, step: 1)
        case .brightness: return ValueRange(lo: 30, hi: 140, step: 10)
        case .opacity: return ValueRange(lo: 15, hi: 100, step: 10)
        case .turnChance: return RandomTurn.chance
        case .secondStage, .thirdStage: return DrinkStages.cups
        }
    }
}

extension PetApp: NSWindowDelegate {
    @objc func openSettings() {
        if let panel = settingsWindow {
            syncButtons()
            panel.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true); return
        }
        let panel = NSWindow(contentRect: CGRect(x: 0, y: 0, width: 448, height: 620), styleMask: [.titled, .closable], backing: .buffered, defer: false)
        panel.title = "桌宠设置"; panel.isReleasedWhenClosed = false; panel.center(); panel.delegate = self
        let tabs = NSTabView(frame: NSRect(x: 14, y: 12, width: 420, height: 594))
        panel.contentView!.addSubview(tabs)
        var group = NSView()
        var y: CGFloat = 0
        func tab(_ title: String) {
            let t = NSTabViewItem(identifier: title)
            t.label = title; group = NSView(); t.view = group
            tabs.addTabViewItem(t); y = 512
        }
        func toggle(_ key: String, _ title: String, step: CGFloat = 31) {
            let b = NSButton(checkboxWithTitle: title, target: self, action: #selector(option(_:)))
            b.identifier = NSUserInterfaceItemIdentifier(key)
            b.frame = NSRect(x: 18, y: y, width: 376, height: 22)
            group.addSubview(b); settingsControls[key] = b; y -= step
        }
        func number(_ setting: Setting, _ title: String, slider hasSlider: Bool = true) {
            let name = NSTextField(labelWithString: title)
            name.frame = NSRect(x: 20, y: y, width: hasSlider ? 124 : 240, height: 20)
            let field = NumberField(frame: NSRect(x: 278, y: y - 1, width: 108, height: 23), name: title,
                                    range: setting.range, value: value(of: setting)) { [weak self] in self?.apply(setting, $0) }
            group.addSubview(name)
            if hasSlider {
                let s = NSSlider(value: value(of: setting), minValue: setting.range.lo, maxValue: setting.range.hi, target: self, action: #selector(slide(_:)))
                s.tag = setting.rawValue
                s.frame = NSRect(x: 146, y: y, width: 124, height: 22)
                s.setAccessibilityLabel(title)
                group.addSubview(s); settingSliders[setting] = s
            }
            group.addSubview(field); settingFields[setting] = field
            y -= 37
        }

        tab("移动")
        number(.height, "高度（点）")
        number(.crop, "底部裁切（%）")
        number(.brightness, "亮度（%）")
        number(.opacity, "透明度（%）")
        number(.speed, "速度（点/秒）")
        toggle("random", "随机改变速度")
        toggle("turn", "随机调头（每 6～10 秒判定一次）")
        number(.turnChance, "调头概率（%）")
        toggle("smooth", "平滑转角")
        toggle("wriggle", "横向蠕动")
        number(.wriggleAmount, "蠕动幅度（%）")
        number(.wriggleFrequency, "频率（次/秒）")

        tab("窗口")
        toggle("follow", "切换应用或桌面时跟随前台窗口", step: 29)
        toggle("hop", "自动跳到其他窗口", step: 29)
        toggle("cross", "随机跨显示器移动（每次 50%）", step: 29)
        toggle("focus", "只沿前台窗口和屏幕边缘移动", step: 29)
        toggle("shake", "快速晃动窗口时掉落", step: 29)
        toggle("through", "完全鼠标穿透", step: 29)
        toggle("fullscreen", "全屏时自动隐藏", step: 29)
        toggle("login", "登录 Mac 时自动启动", step: 29)
        toggle("live", "开启直播模式（透明采集镜像窗）", step: 29)
        let note = NSTextField(wrappingLabelWithString: "可在菜单栏选择「移到当前应用」。窗口铺满工作区时，桌宠会沿屏幕内侧移动。")
        note.frame = NSRect(x: 20, y: y - 40, width: 368, height: 44)
        note.textColor = .secondaryLabelColor
        group.addSubview(note)

        let sep = NSBox(frame: NSRect(x: 20, y: y - 50, width: 368, height: 1))
        sep.boxType = .separator
        group.addSubview(sep)

        let ver = NSTextField(labelWithString: "当前版本：v\(AppUpdater.currentVersion)")
        ver.frame = NSRect(x: 20, y: y - 80, width: 150, height: 22)
        ver.textColor = .secondaryLabelColor
        group.addSubview(ver)

        let checkBtn = NSButton(title: "检查更新", target: self, action: #selector(checkUpdatesAction))
        checkBtn.bezelStyle = .rounded
        checkBtn.frame = NSRect(x: 184, y: y - 84, width: 96, height: 28)
        group.addSubview(checkBtn)
        updateCheckButton = checkBtn

        let webBtn = NSButton(title: "Releases", target: self, action: #selector(openReleasesPage))
        webBtn.bezelStyle = .rounded
        webBtn.frame = NSRect(x: 288, y: y - 84, width: 96, height: 28)
        group.addSubview(webBtn)

        updateStatusLabel.frame = NSRect(x: 20, y: y - 122, width: 368, height: 32)
        updateStatusLabel.textColor = .secondaryLabelColor
        updateStatusLabel.font = .systemFont(ofSize: 11)
        if updateStatusLabel.stringValue.isEmpty {
            updateStatusLabel.stringValue = "仅在手动点击时访问 GitHub Releases（不消耗 API 配额）"
        }
        group.addSubview(updateStatusLabel)

        tab("互动")
        toggle("thirst", "定时想喝酒")
        number(.thirst, "最短间隔（分钟）")
        settingFields[.thirst]?.toolTip = "实际间隔在该值的 1～2 倍之间随机"
        toggle("happy", "喝酒后总是开心")
        number(.secondStage, "第 2 阶段起始杯数", slider: false)
        number(.thirdStage, "第 3 阶段起始杯数", slider: false)
        drinkLabel.frame = NSRect(x: 20, y: y, width: 368, height: 20)
        drinkLabel.textColor = .secondaryLabelColor
        group.addSubview(drinkLabel); y -= 24
        y -= 16
        toggle("music", "随系统音频律动")
        toggle("preciseBeat", "检测 BPM 并同步踩点")
        audioLabel.frame = NSRect(x: 20, y: y, width: 368, height: 24)
        group.addSubview(audioLabel)
        let help = NSTextField(wrappingLabelWithString: "基础律动只检测播放状态，无需录制权限。开启 BPM 才会分析音频。授权失效时自动切回基础律动，重新勾选 BPM 可再次申请。")
        help.frame = NSRect(x: 20, y: y - 90, width: 360, height: 80)
        help.textColor = .secondaryLabelColor
        group.addSubview(help)

        settingsWindow = panel; syncButtons()
        panel.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true)
    }

    func syncButtons() {
        for (key, b) in settingsControls {
            var v = enabled(key)
            if key == "through" { v = settings.clickThrough }
            if key == "fullscreen" { v = settings.hideFullscreen }
            if key == "live" { v = settings.liveCapture }
            if key == "login" { v = SMAppService.mainApp.status == .enabled }
            if key == "preciseBeat" {
                b.isEnabled = enabled("music")
                v = v && b.isEnabled
            }
            b.state = v ? .on : .off
        }
        settingSliders[.turnChance]?.isEnabled = enabled("turn")
        settingFields[.turnChance]?.isEnabled = enabled("turn")
        resetDay()
        refreshDrinkLabel()
    }

    @objc func option(_ b: NSButton) {
        let key = b.identifier!.rawValue, v = b.state == .on
        switch key {
        case "through": toggleClickThrough()
        case "fullscreen": settings.hideFullscreen = v; settings.save()
        case "live":
            settings.liveCapture = v; settings.save()
            syncLiveCapture()
        case "login":
            do {
                if v { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
                if SMAppService.mainApp.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
            } catch { NSAlert(error: error).runModal() }
        default:
            defaults.set(v, forKey: key)
            if key == "wriggle" && mode == "crawl" { positionOnEdge() }
            if key == "music" || key == "preciseBeat" { music.enable(enabled("music"), beat: enabled("preciseBeat"), userRequested: key == "preciseBeat" && v) }
            if key == "thirst" { scheduleDrink(); if mode == "thirsty" { restoreCrawl() } }
            if key == "focus" { scan(manual: true) }
            if key == "follow" && v && !musicOnDock { goToApp() }
        }
        syncButtons()
    }

    func value(of setting: Setting) -> Double {
        switch setting {
        case .height: return settings.height
        case .crop: return settings.crop
        case .speed: return settings.speed
        case .wriggleAmount: return defaults.double(forKey: "amp")
        case .wriggleFrequency: return defaults.double(forKey: "frequency")
        case .thirst: return settings.thirstyMinutes
        case .brightness: return settings.brightness * 100
        case .opacity: return settings.opacity * 100
        case .turnChance: return settings.turnChance
        case .secondStage: return Double(settings.stages.second)
        case .thirdStage: return Double(settings.stages.third)
        }
    }

    @objc func slide(_ s: NSSlider) {
        guard let setting = Setting(rawValue: s.tag) else { return }
        apply(setting, setting.range.normalize(s.doubleValue))
    }

    func apply(_ setting: Setting, _ v: Double) {
        switch setting {
        case .height: settings.height = v
        case .crop: settings.crop = v
        case .speed: settings.speed = v
        case .wriggleAmount: defaults.set(v, forKey: "amp")
        case .wriggleFrequency: defaults.set(v, forKey: "frequency")
        case .thirst: settings.thirstyMinutes = v; scheduleDrink()
        case .brightness:
            settings.brightness = v / 100
            petView.brightness = settings.brightness
            pushLiveSnapshot(now: lastTime)
        case .opacity:
            settings.opacity = v / 100
            window.alphaValue = settings.opacity
            pushLiveSnapshot(now: lastTime)
        case .turnChance: settings.turnChance = v
        case .secondStage: settings.stages = DrinkStages(second: Int(v), third: settings.thirdStageCups)
        case .thirdStage: settings.stages = DrinkStages(second: settings.secondStageCups, third: Int(v))
        }
        if setting == .height || setting == .crop { scan(manual: true); restoreCrawl() }
        if setting == .secondStage || setting == .thirdStage {
            // Either limit can move the other, so show both.
            settingFields[.secondStage]?.show(value(of: .secondStage))
            settingFields[.thirdStage]?.show(value(of: .thirdStage))
            refreshDrinkLabel()
        }
        settingSliders[setting]?.doubleValue = v
        if let field = settingFields[setting], field.value != value(of: setting) { field.show(value(of: setting)) }
        settings.save()
    }

    func refreshDrinkLabel() {
        drinkLabel.stringValue = "今日已共饮 \(settings.dailyCount) 杯（当前第 \(tier()) 阶段）"
    }

    /// Closing the window does not end editing by itself, which would drop a typed value.
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        sender.makeFirstResponder(nil)
        return true
    }

    @objc func checkUpdatesAction() {
        updateCheckButton?.isEnabled = false
        updateStatusLabel.stringValue = "正在检查 GitHub Releases…"
        AppUpdater.checkForUpdates { [weak self] result in
            guard let self else { return }
            self.updateCheckButton?.isEnabled = true
            switch result {
            case .upToDate(let current):
                self.updateStatusLabel.stringValue = "已是最新 Mac 版（v\(current)）。"
            case .updateAvailable(let tag, let ver, let url):
                self.updateStatusLabel.stringValue = "发现新版本 v\(ver)（\(tag)）！"
                let alert = NSAlert()
                alert.messageText = "发现 Mac 新版本 \(tag)"
                alert.informativeText = "当前版本：v\(AppUpdater.currentVersion)\n最新版本：v\(ver)\n\n是否前往 GitHub Releases 页面下载安装包？"
                alert.addButton(withTitle: "打开下载页")
                alert.addButton(withTitle: "稍后")
                if alert.runModal() == .alertFirstButtonReturn {
                    NSWorkspace.shared.open(url)
                }
            case .failed(let msg):
                self.updateStatusLabel.stringValue = msg
            }
        }
    }

    @objc func openReleasesPage() {
        NSWorkspace.shared.open(AppUpdater.releasesPageURL)
    }
}
