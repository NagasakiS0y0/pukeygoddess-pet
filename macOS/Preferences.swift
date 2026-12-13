import AppKit
import ServiceManagement

extension PetApp {
    @objc func openSettings() {
        if let panel = settingsWindow {
            syncButtons()
            panel.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true); return
        }
        let panel = NSWindow(contentRect: CGRect(x: 0, y: 0, width: 448, height: 540), styleMask: [.titled, .closable], backing: .buffered, defer: false)
        panel.title = "桌宠设置"; panel.isReleasedWhenClosed = false; panel.center()
        let tabs = NSTabView(frame: NSRect(x: 14, y: 12, width: 420, height: 514))
        panel.contentView!.addSubview(tabs)
        var group = NSView()
        var y: CGFloat = 0
        func tab(_ title: String) {
            let t = NSTabViewItem(identifier: title)
            t.label = title; group = NSView(); t.view = group
            tabs.addTabViewItem(t); y = 432
        }
        func toggle(_ key: String, _ title: String, step: CGFloat = 31) {
            let b = NSButton(checkboxWithTitle: title, target: self, action: #selector(option(_:)))
            b.identifier = NSUserInterfaceItemIdentifier(key)
            b.frame = NSRect(x: 18, y: y, width: 376, height: 22)
            group.addSubview(b); settingsControls[key] = b; y -= step
        }
        func slider(_ title: String, _ value: Double, _ lo: Double, _ hi: Double, _ tag: Int) {
            let name = NSTextField(labelWithString: title)
            name.frame = NSRect(x: 20, y: y, width: 140, height: 20)
            let label = NSTextField(labelWithString: "")
            label.identifier = NSUserInterfaceItemIdentifier("value\(tag)")
            label.frame = NSRect(x: 312, y: y, width: 64, height: 20)
            label.alignment = .right
            let s = NSSlider(value: value, minValue: lo, maxValue: hi, target: self, action: #selector(slide(_:)))
            s.tag = tag; s.frame = NSRect(x: 156, y: y, width: 152, height: 22)
            group.addSubview(name); group.addSubview(label); group.addSubview(s)
            displayValue(s); y -= 37
        }

        tab("移动")
        slider("高度（点）", settings.height, 28, 260, 1)
        slider("底部裁切（%）", settings.crop, 0, 60, 2)
        slider("亮度（%）", settings.brightness * 100, 30, 140, 7)
        slider("速度（点/秒）", settings.speed, 20, 600, 3)
        toggle("random", "随机改变速度")
        toggle("turn", "偶尔调头")
        toggle("smooth", "平滑转角")
        toggle("wriggle", "横向蠕动")
        slider("蠕动幅度（%）", defaults.double(forKey: "amp"), 10, 100, 4)
        slider("频率（次/秒）", defaults.double(forKey: "frequency"), 0.5, 5, 5)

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
        slider("随机间隔（分钟）", settings.thirstyMinutes, 1, 15, 6)
        toggle("happy", "喝酒后总是开心")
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

    func displayValue(_ s: NSSlider) {
        let n = Int(s.doubleValue.rounded())
        let text: String
        if s.tag == 5 { text = String(format: "%.1f", s.doubleValue) }
        else if s.tag == 6 { text = "\(n)–\(n * 2)" }
        else if s.tag == 7 { text = "\(n)%" }
        else { text = "\(n)" }
        (s.superview?.subviews.first { $0.identifier?.rawValue == "value\(s.tag)" } as? NSTextField)?.stringValue = text
    }

    @objc func slide(_ s: NSSlider) {
        let v = s.doubleValue.rounded()
        switch s.tag {
        case 1: settings.height = v
        case 2: settings.crop = v
        case 3: settings.speed = v
        case 4: defaults.set(v, forKey: "amp")
        case 5: defaults.set(s.doubleValue, forKey: "frequency")
        case 7:
            settings.brightness = min(1.40, max(0.30, v / 100.0))
            petView.brightness = settings.brightness
            pushLiveSnapshot(now: lastTime)
        default: settings.thirstyMinutes = v; scheduleDrink()
        }
        if s.tag <= 2 { scan(manual: true); restoreCrawl() }
        displayValue(s); settings.save()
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
