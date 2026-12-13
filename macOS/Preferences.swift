import AppKit
import ServiceManagement

extension PetApp {
    @objc func openSettings() {
        if let panel=settingsWindow {
            syncButtons()
            panel.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps:true); return
        }
        let panel=NSWindow(contentRect:CGRect(x:0,y:0,width:438,height:490),styleMask:[.titled,.closable],backing:.buffered,defer:false)
        panel.title="桌宠设置"; panel.isReleasedWhenClosed=false; panel.center()
        let tabs=NSTabView(frame:NSRect(x:14,y:12,width:410,height:462))
        panel.contentView!.addSubview(tabs)
        var group=NSView()
        var y:CGFloat=0
        func tab(_ title:String) {
            let t=NSTabViewItem(identifier:title)
            t.label=title; group=NSView(); t.view=group
            tabs.addTabViewItem(t); y=379
        }
        func toggle(_ key:String,_ title:String) {
            let b=NSButton(checkboxWithTitle:title,target:self,action:#selector(option(_:)))
            b.identifier=NSUserInterfaceItemIdentifier(key)
            b.frame=NSRect(x:18,y:y,width:360,height:23)
            group.addSubview(b); settingsControls[key]=b; y-=32
        }
        func slider(_ title:String,_ value:Double,_ lo:Double,_ hi:Double,_ tag:Int) {
            let name=NSTextField(labelWithString:title)
            name.frame=NSRect(x:20,y:y,width:140,height:20)
            let label=NSTextField(labelWithString:"")
            label.identifier=NSUserInterfaceItemIdentifier("value\(tag)")
            label.frame=NSRect(x:300,y:y,width:60,height:20)
            label.alignment = .right
            let s=NSSlider(value:value,minValue:lo,maxValue:hi,target:self,action:#selector(slide(_:)))
            s.tag=tag; s.frame=NSRect(x:152,y:y,width:146,height:22)
            group.addSubview(name); group.addSubview(label); group.addSubview(s)
            displayValue(s); y-=38
        }
        tab("移动")
        slider("高度（点）",settings.height,28,260,1)
        slider("底部裁切（%）",settings.crop,0,60,2)
        slider("速度（点/秒）",settings.speed,20,600,3)
        toggle("random","随机改变速度")
        toggle("turn","偶尔调头")
        toggle("smooth","平滑转角")
        toggle("wriggle","横向蠕动")
        slider("蠕动幅度（%）",defaults.double(forKey:"amp"),10,100,4)
        slider("频率（次/秒）",defaults.double(forKey:"frequency"),0.5,5,5)
        tab("窗口")
        toggle("follow","切换应用或桌面时跟随前台窗口")
        toggle("hop","自动跳到其他窗口")
        toggle("cross","随机跨显示器移动（每次 50%）")
        toggle("focus","只沿前台窗口和屏幕边缘移动")
        toggle("shake","快速晃动窗口时掉落")
        toggle("through","完全鼠标穿透")
        toggle("fullscreen","全屏时自动隐藏")
        toggle("login","登录 Mac 时自动启动")
        let note=NSTextField(wrappingLabelWithString:"可在菜单栏选择「移到当前应用」。窗口铺满工作区时，桌宠会沿屏幕内侧移动。")
        note.frame=NSRect(x:20,y:y-52,width:340,height:60)
        note.textColor = .secondaryLabelColor
        group.addSubview(note)
        tab("互动")
        toggle("thirst","定时想喝酒")
        slider("随机间隔（分钟）",settings.thirstyMinutes,1,15,6)
        toggle("happy","喝酒后总是开心")
        y-=16
        toggle("music","随系统音频律动")
        toggle("preciseBeat","检测 BPM 并同步踩点")
        audioLabel.frame=NSRect(x:20,y:y,width:355,height:24)
        group.addSubview(audioLabel)
        let help=NSTextField(wrappingLabelWithString:"基础律动只检测播放状态，无需录制权限。开启 BPM 才会分析音频。授权失效时自动切回基础律动，重新勾选 BPM 可再次申请。")
        help.frame=NSRect(x:20,y:y-90,width:340,height:80)
        help.textColor = .secondaryLabelColor
        group.addSubview(help)
        settingsWindow=panel; syncButtons()
        panel.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps:true)
    }
    func syncButtons() {
        for (key,b) in settingsControls {
            var v=enabled(key)
            if key=="through" { v=settings.clickThrough }
            if key=="fullscreen" { v=settings.hideFullscreen }
            if key=="login" { v=SMAppService.mainApp.status == .enabled }
            if key=="preciseBeat" {
                b.isEnabled=enabled("music")
                v=v && b.isEnabled
            }
            b.state=v ? .on:.off
        }
    }
    @objc func option(_ b:NSButton) {
        let key=b.identifier!.rawValue, v=b.state == .on
        switch key {
        case "through": toggleClickThrough()
        case "fullscreen": settings.hideFullscreen=v; settings.save()
        case "login":
            do {
                if v { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
                if SMAppService.mainApp.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
            } catch { NSAlert(error:error).runModal() }
        default:
            defaults.set(v,forKey:key)
            if key=="wriggle" && mode=="crawl" { positionOnEdge() }
            if key=="music" || key=="preciseBeat" { music.enable(enabled("music"),beat:enabled("preciseBeat"),userRequested:key=="preciseBeat" && v) }
            if key=="thirst" { scheduleDrink(); if mode=="thirsty" { restoreCrawl() } }
            if key=="focus" { scan() }
            if key=="follow" && v && !musicOnDock { goToApp() }
        }
        syncButtons()
    }
    func displayValue(_ s:NSSlider) {
        let n=Int(s.doubleValue.rounded())
        let text=s.tag==5 ? String(format:"%.1f",s.doubleValue):(s.tag==6 ? "\(n)–\(n*2)":"\(n)")
        (s.superview?.subviews.first{$0.identifier?.rawValue=="value\(s.tag)"} as? NSTextField)?.stringValue=text
    }
    @objc func slide(_ s:NSSlider) {
        let v=s.doubleValue.rounded()
        switch s.tag {
        case 1: settings.height=v
        case 2: settings.crop=v
        case 3: settings.speed=v
        case 4: defaults.set(v,forKey:"amp")
        case 5: defaults.set(s.doubleValue,forKey:"frequency")
        default: settings.thirstyMinutes=v; scheduleDrink()
        }
        if s.tag<=2 { scan(); restoreCrawl() }
        displayValue(s); settings.save()
    }
}
