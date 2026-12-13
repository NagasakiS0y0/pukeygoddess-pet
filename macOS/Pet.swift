import AppKit
import CoreGraphics

struct Clip: Decodable {
    let frameWidth: Int, frameHeight: Int, cols: Int, frameCount: Int
    let beatsPerCycle, accentFrameIndex: Int?
    let durationsMs: [Int]
    let heightRatioToStanding: Double
}

struct Settings: Codable {
    var height: Double = 100
    var speed: Double = 130
    var crop: Double = 0
    var thirstyMinutes: Double = 3
    var hidden: Bool = false
    var clickThrough: Bool = false
    var hideFullscreen: Bool = true
    var dailyCount: Int = 0
    var drinkDate: String = ""
    static var file: URL {
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return base.appendingPathComponent("PukeyGoddessPet/settings.json")
    }
    static func load() -> Settings {
        guard let data = try? Data(contentsOf: file), let s = try? JSONDecoder().decode(Settings.self, from: data) else { return Settings() }
        return s
    }
    func save() {
        try? FileManager.default.createDirectory(at: Self.file.deletingLastPathComponent(), withIntermediateDirectories: true)
        if let data = try? JSONEncoder().encode(self) { try? data.write(to: Self.file, options: .atomic) }
    }
}

final class PetView: NSView {
    var image: NSImage? { didSet { needsDisplay = true } }
    var angle: CGFloat = 0 { didSet { needsDisplay = true } }
    var flippedX = false { didSet { needsDisplay = true } }
    var crop: CGFloat = 0 { didSet { needsDisplay = true } }
    var squeeze:CGFloat=1
    var dizzy:Double=0 { didSet { needsDisplay=true } }
    var mouseDownPoint = NSPoint.zero
    var dragged = false
    var onClick: (() -> Void)?
    var onDrag: ((NSPoint) -> Void)?
    var onDrop: (() -> Void)?
    var onMenu: (() -> Void)?
    override var isOpaque: Bool { false }
    var sprite = CGSize.zero
    var visibleHeight: CGFloat { sprite.height*(1-crop) }
    override func draw(_ dirtyRect: NSRect) {
        guard let image, let ctx = NSGraphicsContext.current?.cgContext else { return }
        ctx.saveGState()
        defer { ctx.restoreGState() }
        if dizzy>0 {
            for i in 0..<3 {
                let a=dizzy*6+Double(i)*2.094
                let text="★" as NSString
                text.draw(at:CGPoint(x:bounds.midX+cos(a)*bounds.width*0.28-visibleHeight*0.09,y:visibleHeight*(1.05+sin(a)*0.08)),withAttributes:[.foregroundColor:NSColor.systemYellow,.font:NSFont.systemFont(ofSize:visibleHeight*0.19)])
            }
        }
        ctx.translateBy(x:bounds.midX,y:dizzy>0 ? visibleHeight*squeeze/2:bounds.midY)
        ctx.scaleBy(x:1,y:dizzy>0 ? squeeze:1)
        ctx.rotate(by: angle)
        if flippedX { ctx.scaleBy(x: -1,y: 1) }
        ctx.clip(to: CGRect(x:-sprite.width/2,y:-visibleHeight/2,width:sprite.width,height:visibleHeight))
        image.draw(in: CGRect(x:-sprite.width/2,y:visibleHeight/2-sprite.height,width:sprite.width,height:sprite.height),from:.zero,operation:.sourceOver,fraction:1)
    }
    func opaque(at point: CGPoint) -> Bool {
        let dx = point.x-bounds.midX, dy = dizzy>0 ? point.y/squeeze-visibleHeight/2:point.y-bounds.midY
        let x = (dx*cos(angle)+dy*sin(angle))*(flippedX ? -1 : 1)+sprite.width/2
        let y = -dx*sin(angle)+dy*cos(angle)+visibleHeight/2
        guard x >= 0, x < sprite.width, y >= 0, y < visibleHeight, let image else { return false }
        return image.hitTest(CGRect(x:x,y:y+crop*sprite.height,width:1,height:1),
            withDestinationRect:CGRect(origin:.zero,size:sprite),context:nil,hints:nil,flipped:false)
    }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { opaque(at:point) ? self : nil }
    override func mouseDown(with event: NSEvent) { mouseDownPoint = event.locationInWindow; dragged = false }
    override func mouseDragged(with event: NSEvent) {
        dragged = true
        onDrag?(NSEvent.mouseLocation)
    }
    override func mouseUp(with event: NSEvent) { dragged ? onDrop?() : onClick?() }
    override func rightMouseDown(with event: NSEvent) { onMenu?() }
}

final class PetWindow: NSWindow {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

final class PetApp: NSObject, NSApplicationDelegate, NSMenuDelegate {
    var settings = Settings.load()
    var window: PetWindow!
    var petView: PetView!
    var status: NSStatusItem!
    var timer: Timer?
    var frames: [NSImage] = []
    var clips: [String: Clip] = [:]
    var clipImages: [String: NSImage] = [:]
    var mode = "crawl"
    var clipID = ""
    var frame = 0
    var frameTime = 0.0
    var lastTime = ProcessInfo.processInfo.systemUptime
    var lastScan = 0.0
    var lastThirsty = 0.0
    var edge: CGRect = .zero
    var windows=[Int:CGRect](), paths=[Outline](), route:Outline?
    var previousArea=CGRect.zero, previousHeight:CGFloat=0, fallback=true
    var shake=Shake(), ignoredID=0, ignoreUntil=0.0, throwSpeed=0.0
    var crawlPhase=0.0
    var speed=130.0, targetSpeed=130.0, nextSpeed=0.0, nextTurn=0.0
    var nextDrink=0.0, nextDance=0.0, paused=false, drinkTier=1
    var dockSide:DockSide?
    let dockPreferences=UserDefaults(suiteName:"com.apple.dock")
    var lastFront:Int32?, frontID:Int?, followAt=0.0, nextHop=0.0, hopTime=0.0, hopStart=CGPoint.zero
    var crossAfter=0.0, exploreAt=0.0, atSeam=false
    var music=Music(), audioLabel=NSTextField(labelWithString:"")
    var lastDrag=0.0, lastX=0.0
    var settingsControls=[String:NSButton]()
    var travel: CGFloat = 0
    var direction: CGFloat = 1
    var fallVelocity: CGFloat = 0
    var busyUntil = 0.0
    var settingsWindow: NSWindow?
    var fullscreen = false
    var surfaces: [CGRect] = []
    let assetRoot = Bundle.main.resourceURL!.appendingPathComponent("Assets")

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        settings.height = min(260, max(28, settings.height))
        settings.speed = min(600, max(20, settings.speed))
        let json = assetRoot.appendingPathComponent("Clips/clips.json")
        if let data = try? Data(contentsOf: json) { clips = (try? JSONDecoder().decode([String: Clip].self, from: data)) ?? [:] }
        for i in 0..<3 { if let image = NSImage(contentsOf: assetRoot.appendingPathComponent("frame_\(i).png")) { frames.append(image) } }
        guard frames.count == 3 else { NSApp.terminate(nil); return }
        let size = NSSize(width: settings.height * 496 / 374, height: settings.height)
        let screen = NSScreen.main?.visibleFrame ?? CGRect(x: 0, y: 0, width: 1000, height: 700)
        window = PetWindow(contentRect: CGRect(x: screen.midX, y: screen.minY, width: size.width, height: size.height), styleMask: .borderless, backing: .buffered, defer: false)
        window.isOpaque = false; window.backgroundColor = .clear; window.hasShadow = false
        window.level = .floating; window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        window.ignoresMouseEvents = settings.clickThrough
        petView = PetView(frame: CGRect(origin: .zero, size: size))
        petView.image = frames[0]
        petView.crop = CGFloat(settings.crop / 100)
        window.contentView = petView
        petView.onClick = { [weak self] in self?.clickPet() }
        petView.onDrag = { [weak self] p in self?.drag(to: p) }
        petView.onDrop = { [weak self] in self?.dropPet() }
        petView.onMenu = { [weak self] in self?.showPetMenu() }
        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        status.button?.title = "🍶"
        status.menu = makeMenu()
        window.orderFrontRegardless()
        if settings.hidden { window.orderOut(nil) }
        if CommandLine.arguments.contains("--diagnose") {
            let until=lastTime+300
            Timer.scheduledTimer(withTimeInterval:1,repeats:true) { [weak self] timer in
                guard let self, self.lastTime<until else { timer.invalidate(); return }
                print(self.music.message,self.mode,self.currentScreen().frame.origin,self.frame)
                fflush(stdout)
            }
        }
        if CommandLine.arguments.contains("--next-display") {
            DispatchQueue.main.asyncAfter(deadline:.now()+4) { self.nextDisplay() }
        }
        configure()
        observeApps()
        nextHop=lastTime+18
        scan()
        locate(CGPoint(x:screen.midX,y:screen.minY),limit:.infinity,floor:true)
        resetSprite()
        positionOnEdge()
        play("startup", mode: "startup")
        lastThirsty = lastTime
        timer = Timer.scheduledTimer(withTimeInterval: 1.0 / 60, repeats: true) { [weak self] _ in self?.tick() }
    }

    func currentScreen() -> NSScreen { NSScreen.screens.first(where: { $0.frame.contains(window.frame.midPoint) }) ?? NSScreen.main ?? NSScreen.screens[0] }
    func scan(on target:NSScreen?=nil, manual:Bool=false) {
        var screen = target ?? currentScreen()
        let keepDock = !manual && target == nil && musicOnDock
        if keepDock { followAt=0 }
        let ownPID = ProcessInfo.processInfo.processIdentifier
        let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
        var full = false
        var items=[(Int,CGRect)]()
        let active=NSWorkspace.shared.frontmostApplication?.processIdentifier
        if active != ownPID { lastFront=active }
        let front=lastFront
        if target==nil && followAt>0 && lastTime>=followAt && (manual || (!paused && (mode=="crawl" || mode=="dance"))),
           let appWindow=info.first(where:{ ($0[kCGWindowOwnerPID as String] as? Int32)==front && ($0[kCGWindowLayer as String] as? Int)==0 }),
           let b=appWindow[kCGWindowBounds as String] as? [String:CGFloat],
           let x=b["X"], let y=b["Y"], let w=b["Width"], let h=b["Height"] {
            let center=CGPoint(x:x+w/2,y:(NSScreen.screens.first?.frame.maxY ?? 0)-y-h/2)
            if let other=NSScreen.screens.first(where:{$0.frame.contains(center)}), other != screen {
                if manual || (enabled("cross") && lastTime>=crossAfter && Bool.random()) {
                    screen=other
                    atSeam=true; crossAfter=lastTime+10; exploreAt=lastTime+45
                } else { followAt=0 }
            }
        }
        let visible=screen.visibleFrame
        let hiddenSide=dockPreferences?.bool(forKey:"autohide")==true ? dockPreferences?.string(forKey:"orientation") ?? "bottom" : nil
        dockSide=DockSide.detect(screen:screen.frame,visible:visible,hiddenSide:hiddenSide)
        let frame=visible.insetBy(dx:3,dy:3)
        surfaces=[frame]
        frontID=nil
        for item in info {
            guard let pid = item[kCGWindowOwnerPID as String] as? Int32, pid != ownPID,
                  let layer = item[kCGWindowLayer as String] as? Int, layer == 0,
                  let bounds = item[kCGWindowBounds as String] as? [String: Any],
                  let x = bounds["X"] as? CGFloat, let y = bounds["Y"] as? CGFloat,
                  let w = bounds["Width"] as? CGFloat, let h = bounds["Height"] as? CGFloat,
                  w > 100, h > 80 else { continue }
            let mainHeight = NSScreen.screens.first?.frame.maxY ?? frame.maxY
            let rect = CGRect(x: x, y: mainHeight - y - h, width: w, height: h)
            guard rect.intersects(screen.frame) else { continue }
            if rect.width >= screen.frame.width - 5 && rect.height >= screen.frame.height - 5 { full = true }
            guard let clipped=rect.intersection(frame).nonEmpty,
                  let id=item[kCGWindowNumber as String] as? Int,
                  (item[kCGWindowAlpha as String] as? Double ?? 1)>0.05 else { continue }
            if pid==front && frontID==nil { frontID=id }
            if clipped.contains(frame.insetBy(dx:1,dy:1)) { break }
            if !items.contains(where:{$0.1.contains(clipped)}) { items.append((id,clipped)) }
        }
        if enabled("focus"), let id=frontID { items=items.filter{$0.0==id} }

        // A newly focused window can cover the Dock edge and remove it from the
        // outline. Defer that remap until the pet leaves or the display changes.
        if !keepDock || frame != previousArea || previousHeight != crawlHeight {
            rebuild(frame,items)
        }
        fullscreen = full
    }
    var crawlHeight: CGFloat { settings.height*(1-settings.crop/100) }
    var crawlWidth: CGFloat { settings.height*496/374 }
    var track: Track { Track(edge,inside:true,width:crawlWidth,height:crawlHeight) }
    func resetSprite() {
        petView.squeeze=1; petView.dizzy=0
        petView.sprite = CGSize(width:crawlWidth,height:settings.height)
        petView.crop = settings.crop/100
        petView.angle = 0
        frame = 0
        petView.image = frames[0]
    }
    @discardableResult func attachNear(_ point: CGPoint, maxDistance: CGFloat) -> Bool {
        guard locate(point,limit:maxDistance) else { return false }
        mode = "crawl"
        resetSprite()
        positionOnEdge()
        return true
    }
    func positionOnEdge() {
        let amount=enabled("wriggle") ? min(1,max(0.1,defaults.double(forKey:"amp")/100)):0
        let scale=crawlScale(crawlPhase,amount)
        let pose=currentPose.scaledForCrawl(width:crawlWidth,height:crawlHeight,scale:scale)
        petView.sprite=CGSize(width:crawlWidth*scale.width,height:settings.height)
        petView.crop=settings.crop/100
        petView.angle=pose.angle
        petView.flippedX=direction>0
        window.setFrame(pose.rect.keptInside(surfaces[0]),display:true)
    }
    func tick() {
        let now = ProcessInfo.processInfo.systemUptime
        let dt = min(0.05, now - lastTime); lastTime = now
        if now-lastScan > (NSEvent.pressedMouseButtons != 0 ? 0.045:0.22) {
            lastScan=now
            scan()
            considerCrossing()
            music.check(now)
            audioLabel.stringValue=music.message
            if now-music.stamp>1 { music.active=false }
            if followAt>0 && now>=followAt && ["crawl","dance","fall","dizzy","hop"].contains(mode) {
                followAt=0
                if !paused, !musicOnDock, let id=frontID { transfer(to:id) }
            }
        }
        let shouldShow = !settings.hidden && !(settings.hideFullscreen && fullscreen)
        if shouldShow && !window.isVisible { window.orderFrontRegardless() }
        if !shouldShow && window.isVisible { window.orderOut(nil) }
        if mode != "drag" && NSEvent.pressedMouseButtons == 0 {
            let ignore = settings.clickThrough || !petView.opaque(at:window.mouseLocationOutsideOfEventStream)
            if window.ignoresMouseEvents != ignore { window.ignoresMouseEvents = ignore }
        }
        if !shouldShow && mode != "closing" { return }
        if mode=="hop" { hop() }
        else if mode=="crawl" {
            if paused { return }
            if now>=nextDrink && enabled("thirst") { thirstyNow(); return }
            if music.active && enabled("music") { dance(); return }
            if now>=nextHop && enabled("hop") {
                nextHop=now+18
                if !musicOnDock { transfer(to:nil) }
                if mode=="hop" { return }
            }
            advanceWalk(dt)
        } else if mode=="dance" {
            if now>=nextDrink && enabled("thirst") { thirstyNow(); return }
            musicFrame(dt)
        } else if mode=="fall" { falling(dt) }
        else if mode=="dizzy" {
            let t=1.65+now-busyUntil
            petView.squeeze=1-0.46*exp(-8*t)*cos(20*t)
            petView.dizzy=t
            if now>=busyUntil {
                attachNear(CGPoint(x:window.frame.midX,y:window.frame.minY+crawlHeight/2),maxDistance:.infinity)
            }
        } else if mode=="thirsty" && now-lastThirsty>=55 {
            scheduleDrink(); restoreCrawl()
        } else if mode != "drag" {
            advanceClip(dt)
        }
    }
    func play(_ id: String, mode newMode: String) {
        guard clips[id] != nil else { return }
        petView.squeeze=1; petView.dizzy=0
        clipID = id; mode = newMode; frame = 0; frameTime = 0; showClipFrame()
    }
    func showClipFrame() {
        guard let clip = clips[clipID] else { return }
        let url = assetRoot.appendingPathComponent("Clips/\(clipID).png")
        guard let sheet = clipImages[clipID] ?? NSImage(contentsOf: url) else { return }
        clipImages[clipID] = sheet
        let col = frame % clip.cols, row = frame / clip.cols
        guard let cg = sheet.cgImage(forProposedRect: nil, context: nil, hints: nil),
              let part = cg.cropping(to: CGRect(x: col * clip.frameWidth, y: row * clip.frameHeight, width: clip.frameWidth, height: clip.frameHeight)) else { return }
        petView.image = NSImage(cgImage: part, size: NSSize(width: clip.frameWidth, height: clip.frameHeight))
        let h = settings.height * 1.65 * clip.heightRatioToStanding
        let w = h * Double(clip.frameWidth) / Double(clip.frameHeight)
        let pose=currentPose
        let a=mode=="dance" ? pose.angle:0
        let dx=sin(a),dy=cos(a)
        let center=CGPoint(x:pose.center.x-dx*(h-crawlHeight)/2,y:pose.center.y+dy*(h-crawlHeight)/2)
        petView.sprite=CGSize(width:w,height:h)
        petView.crop=0; petView.angle=a; petView.flippedX=false
        let size=CGSize(width:w*abs(dy)+h*abs(dx),height:h*abs(dy)+w*abs(dx))
        window.setFrame(Pose(center:center,angle:a,size:size).rect.keptInside(surfaces[0]),display:true)
    }
    func advanceClip(_ dt: Double) {
        guard let clip = clips[clipID] else { mode = "crawl"; return }
        frameTime += dt
        let duration = Double(clip.durationsMs[min(frame, clip.durationsMs.count - 1)]) / 1000
        if frameTime < duration { return }
        frameTime = 0; frame += 1
        if frame >= clip.frameCount {
            if mode == "thirsty" || mode=="dance" { frame = 0 }
            else if mode == "toast" { play("drink_\(drinkTier)_\(enabled("happy") || Bool.random() ? "happy" : "sad")", mode: "result"); return }
            else if mode == "closing" { NSApp.terminate(nil); return }
            else { restoreCrawl(); return }
        }
        showClipFrame()
    }
    func restoreCrawl() {
        let center = CGPoint(x:window.frame.midX,y:window.frame.minY+crawlHeight/2)
        attachNear(center,maxDistance:.infinity)
    }
    func tier() -> Int { settings.dailyCount <= 3 ? 1 : settings.dailyCount <= 6 ? 2 : 3 }
    func drink() {
        guard !["closing","toast","result"].contains(mode) else { return }
        resetDay()
        settings.hidden=false
        settings.dailyCount+=1; settings.save()
        drinkTier=tier()
        scheduleDrink()
        locate(window.frame.midPoint,limit:.infinity,floor:true)
        play("toast_\(drinkTier)",mode:"toast")
    }
    @objc func thirstyNow() {
        guard !["closing","toast","result"].contains(mode) else { return }
        settings.hidden=false; settings.save()
        lastThirsty=lastTime
        locate(window.frame.midPoint,limit:.infinity,floor:true)
        play("thirsty",mode:"thirsty")
    }
    func clickPet() { if mode == "thirsty" { drink() } }
    func drag(to point: CGPoint) {
        guard mode != "closing" else { return }
        let now=ProcessInfo.processInfo.systemUptime
        throwSpeed=mode=="drag" && now>lastDrag ? min(850,max(-850,(point.x-lastX)/(now-lastDrag))):0
        lastX=point.x; lastDrag=now
        mode = "drag"
        let area = NSScreen.screens.first { $0.frame.contains(point) }?.visibleFrame.insetBy(dx:3,dy:3) ?? surfaces[0]
        let origin = CGPoint(x:point.x-window.frame.width/2,y:point.y-window.frame.height/2)
        window.setFrameOrigin(CGRect(origin:origin,size:window.frame.size).keptInside(area).origin)
    }
    func startFall() {
        if mode != "drag" || lastTime-lastDrag>0.12 { throwSpeed=0 }
        let p = window.frame.midPoint
        resetSprite()
        window.setFrame(CGRect(x:p.x-crawlWidth/2,y:p.y-crawlHeight/2,width:crawlWidth,height:crawlHeight).keptInside(surfaces[0]),display:true)
        mode = "fall"
        fallVelocity = 0
    }
    func dropPet() {
        scan()
        if !attachNear(window.frame.midPoint,maxDistance:max(50,crawlHeight/2)) { startFall() }
    }
    @objc func togglePause() { paused.toggle() }
    func makeMenu() -> NSMenu {
        let menu = NSMenu()
        menu.delegate = self
        return menu
    }
    func showPetMenu() {
        makeMenu().popUp(positioning:nil, at:NSEvent.mouseLocation, in:nil)
    }
    func menuNeedsUpdate(_ menu:NSMenu) {
        menu.removeAllItems()
        menu.addItem(withTitle: "请她喝一杯", action: #selector(drinkAction), keyEquivalent: "")
        resetDay()
        menu.addItem(withTitle:"让她现在想喝酒（今日 \(settings.dailyCount) 杯）",action:#selector(thirstyNow),keyEquivalent:"")
        menu.addItem(withTitle:paused ? "继续爬行":"暂停爬行",action:#selector(togglePause),keyEquivalent:"")
        if NSScreen.screens.count>1 { menu.addItem(withTitle:"移到另一台显示器",action:#selector(nextDisplay),keyEquivalent:"") }
        menu.addItem(withTitle:"移到当前应用",action:#selector(goToApp),keyEquivalent:"")
        menu.addItem(withTitle: settings.hidden ? "显示" : "隐藏桌宠", action: #selector(toggleHidden), keyEquivalent: "")
        menu.addItem(withTitle: "调头", action: #selector(reverse), keyEquivalent: "")
        menu.addItem(withTitle: "随机位置", action: #selector(randomPlace), keyEquivalent: "")
        menu.addItem(withTitle: settings.clickThrough ? "关闭鼠标穿透" : "完全鼠标穿透", action: #selector(toggleClickThrough), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: "设置…", action: #selector(openSettings), keyEquivalent: "")
        menu.addItem(withTitle: "退出", action: #selector(quit), keyEquivalent: "")
        for item in menu.items { item.target = self }
    }
    @objc func drinkAction() { drink() }
    @objc func toggleHidden() { settings.hidden.toggle(); settings.save() }
    @objc func reverse() { direction *= -1 }
    @objc func randomPlace() {
        restoreCrawl()
        route=paths.randomElement()
        travel=CGFloat.random(in:0..<(route?.length ?? track.length))
        positionOnEdge()
    }
    @objc func toggleClickThrough() { settings.clickThrough.toggle(); window.ignoresMouseEvents = settings.clickThrough; settings.save() }
    @objc func quit() { if mode=="closing" || settings.hidden { NSApp.terminate(nil); return }; locate(window.frame.midPoint,limit:.infinity,floor:true); play("shutdown", mode: "closing") }

}

extension CGRect { var midPoint: CGPoint { CGPoint(x: midX, y: midY) }; var nonEmpty: CGRect? { isNull || isEmpty ? nil : self } }
@main struct Launcher { static func main() {
let app = NSApplication.shared
let delegate = PetApp()
app.delegate = delegate
withExtendedLifetime(delegate) { app.run() }
}}
