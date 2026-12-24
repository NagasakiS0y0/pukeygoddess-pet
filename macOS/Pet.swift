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
    var brightness: Double = 1.0
    var opacity: Double = 1.0
    var turnChance: Double = 35
    var secondStageCups: Int = 4
    var thirdStageCups: Int = 7
    var thirstyMinutes: Double = 3
    var hidden: Bool = false
    var clickThrough: Bool = false
    var hideFullscreen: Bool = true
    var liveCapture: Bool = false
    var dailyCount: Int = 0
    var drinkDate: String = ""

    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        height = try c.decodeIfPresent(Double.self, forKey: .height) ?? 100
        speed = try c.decodeIfPresent(Double.self, forKey: .speed) ?? 130
        crop = try c.decodeIfPresent(Double.self, forKey: .crop) ?? 0
        brightness = try c.decodeIfPresent(Double.self, forKey: .brightness) ?? 1.0
        opacity = try c.decodeIfPresent(Double.self, forKey: .opacity) ?? 1.0
        turnChance = try c.decodeIfPresent(Double.self, forKey: .turnChance) ?? 35
        secondStageCups = try c.decodeIfPresent(Int.self, forKey: .secondStageCups) ?? 4
        thirdStageCups = try c.decodeIfPresent(Int.self, forKey: .thirdStageCups) ?? 7
        thirstyMinutes = try c.decodeIfPresent(Double.self, forKey: .thirstyMinutes) ?? 3
        hidden = try c.decodeIfPresent(Bool.self, forKey: .hidden) ?? false
        clickThrough = try c.decodeIfPresent(Bool.self, forKey: .clickThrough) ?? false
        hideFullscreen = try c.decodeIfPresent(Bool.self, forKey: .hideFullscreen) ?? true
        liveCapture = try c.decodeIfPresent(Bool.self, forKey: .liveCapture) ?? false
        dailyCount = try c.decodeIfPresent(Int.self, forKey: .dailyCount) ?? 0
        drinkDate = try c.decodeIfPresent(String.self, forKey: .drinkDate) ?? ""
    }

    var stages: DrinkStages {
        get { DrinkStages(second: secondStageCups, third: thirdStageCups) }
        set { secondStageCups = newValue.second; thirdStageCups = newValue.third }
    }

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

enum PetSpriteRenderer {
    static func draw(in ctx: CGContext, center: CGPoint, boundsHeight: CGFloat, image: NSImage,
                     sprite: CGSize, crop: CGFloat, angle: CGFloat, flippedX: Bool,
                     squeeze: CGFloat, dizzy: Double, brightness: Double) {
        let visibleHeight = sprite.height * (1 - crop)
        guard sprite.width > 0.5, visibleHeight > 0.5 else { return }
        ctx.saveGState()
        defer { ctx.restoreGState() }

        let yBase = center.y - boundsHeight / 2
        if dizzy > 0 {
            let font = NSFont.systemFont(ofSize: max(6, visibleHeight * 0.19))
            for i in 0..<3 {
                let a = dizzy * 6 + Double(i) * 2.094
                let text = "★" as NSString
                text.draw(
                    at: CGPoint(x: center.x + cos(a) * sprite.width * 0.28 - visibleHeight * 0.09,
                                y: yBase + visibleHeight * (1.05 + sin(a) * 0.08)),
                    withAttributes: [.foregroundColor: NSColor.systemYellow, .font: font]
                )
            }
        }

        ctx.translateBy(x: center.x, y: dizzy > 0 ? yBase + visibleHeight * squeeze / 2 : center.y)
        ctx.scaleBy(x: 1, y: dizzy > 0 ? squeeze : 1)
        ctx.rotate(by: angle)
        if flippedX { ctx.scaleBy(x: -1, y: 1) }

        let clipRect = CGRect(x: -sprite.width / 2, y: -visibleHeight / 2, width: sprite.width, height: visibleHeight)
        ctx.clip(to: clipRect)
        let drawRect = CGRect(x: -sprite.width / 2, y: visibleHeight / 2 - sprite.height, width: sprite.width, height: sprite.height)

        let needsBright = abs(brightness - 1.0) > 0.005
        if needsBright {
            ctx.beginTransparencyLayer(in: clipRect, auxiliaryInfo: nil)
        }
        if let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil) {
            ctx.interpolationQuality = .high
            ctx.draw(cg, in: drawRect)
        } else {
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: false)
            image.draw(in: drawRect, from: .zero, operation: .sourceOver, fraction: 1)
            NSGraphicsContext.restoreGraphicsState()
        }
        if needsBright {
            ctx.setBlendMode(.sourceAtop)
            if brightness < 1.0 {
                let dimAlpha = min(0.75, max(0.0, 1.0 - brightness))
                ctx.setFillColor(NSColor.black.withAlphaComponent(dimAlpha).cgColor)
            } else {
                let liftAlpha = min(0.45, max(0.0, (brightness - 1.0) * 0.65))
                ctx.setFillColor(NSColor.white.withAlphaComponent(liftAlpha).cgColor)
            }
            ctx.fill(clipRect)
            ctx.endTransparencyLayer()
        }
    }
}

struct AlphaMask {
    let width: Int
    let height: Int
    let bytes: [UInt8]

    init?(cgImage: CGImage) {
        let w = cgImage.width, h = cgImage.height
        guard w > 0, h > 0 else { return nil }
        var buf = [UInt8](repeating: 0, count: w * h)
        guard let ctx = CGContext(
            data: &buf, width: w, height: h,
            bitsPerComponent: 8, bytesPerRow: w,
            space: CGColorSpaceCreateDeviceGray(),
            bitmapInfo: CGImageAlphaInfo.alphaOnly.rawValue
        ) else { return nil }
        ctx.draw(cgImage, in: CGRect(x: 0, y: 0, width: w, height: h))
        width = w; height = h; bytes = buf
    }

    func isOpaque(x: CGFloat, y: CGFloat, in size: CGSize) -> Bool {
        guard size.width > 0, size.height > 0 else { return false }
        let px = Int((x / size.width) * CGFloat(width))
        let py = height - 1 - Int((y / size.height) * CGFloat(height))
        guard px >= 0, px < width, py >= 0, py < height else { return false }
        return bytes[py * width + px] > 8
    }
}

final class PetView: NSView {
    var image: NSImage? {
        didSet {
            if image !== oldValue {
                currentMask = nil
                markVisualDirty()
            }
        }
    }
    private var maskCache: [ObjectIdentifier: AlphaMask] = [:]
    private var currentMask: AlphaMask?
    var angle: CGFloat = 0 { didSet { if abs(angle - oldValue) > 0.0005 { markVisualDirty() } } }
    var flippedX = false { didSet { if flippedX != oldValue { markVisualDirty() } } }
    var crop: CGFloat = 0 { didSet { if abs(crop - oldValue) > 0.0005 { markVisualDirty() } } }
    var squeeze: CGFloat = 1 { didSet { if abs(squeeze - oldValue) > 0.001 { markVisualDirty() } } }
    var dizzy: Double = 0 { didSet { if abs(dizzy - oldValue) > 0.001 { markVisualDirty() } } }
    var brightness: Double = 1.0 { didSet { if abs(brightness - oldValue) > 0.005 { markVisualDirty() } } }
    var sprite = CGSize.zero {
        didSet {
            if abs(sprite.width - oldValue.width) > 0.05 || abs(sprite.height - oldValue.height) > 0.05 {
                markVisualDirty()
            }
        }
    }
    private(set) var visualRevision: UInt64 = 0
    private func markVisualDirty() {
        visualRevision &+= 1
        needsDisplay = true
    }

    /// While she asks for a drink the bouncing sprite is hard to hit, so its whole frame accepts clicks.
    var easyClick = false { didSet { if easyClick != oldValue { markVisualDirty() } } }
    private var pressPoint = NSPoint.zero
    var dragOffset = CGPoint.zero
    var dragged = false
    var isDragging = false
    var onDragStart: (() -> Void)?
    var onClick: (() -> Void)?
    var onDrag: ((NSPoint) -> Void)?
    var onDrop: (() -> Void)?
    var onMenu: (() -> Void)?
    override var isOpaque: Bool { false }
    var visibleHeight: CGFloat { sprite.height * (1 - crop) }

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        layerContentsRedrawPolicy = .onSetNeedsDisplay
    }
    required init?(coder: NSCoder) { nil }

    override func draw(_ dirtyRect: NSRect) {
        guard let image, let ctx = NSGraphicsContext.current?.cgContext else { return }
        ctx.clear(bounds)
        PetSpriteRenderer.draw(
            in: ctx,
            center: CGPoint(x: bounds.midX, y: bounds.midY),
            boundsHeight: bounds.height,
            image: image,
            sprite: sprite,
            crop: crop,
            angle: angle,
            flippedX: flippedX,
            squeeze: squeeze,
            dizzy: dizzy,
            brightness: brightness
        )
    }

    func opaque(at point: CGPoint) -> Bool {
        let dx = point.x - bounds.midX
        let dy = dizzy > 0 ? point.y / squeeze - visibleHeight / 2 : point.y - bounds.midY
        let x = (dx * cos(angle) + dy * sin(angle)) * (flippedX ? -1 : 1) + sprite.width / 2
        let y = -dx * sin(angle) + dy * cos(angle) + visibleHeight / 2
        guard x >= 0, x < sprite.width, y >= 0, y < visibleHeight, let image else { return false }
        if currentMask == nil, let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil) {
            let key = ObjectIdentifier(image)
            if let cached = maskCache[key] {
                currentMask = cached
            } else if let m = AlphaMask(cgImage: cg) {
                if maskCache.count > 256 { maskCache.removeAll(keepingCapacity: true) }
                maskCache[key] = m
                currentMask = m
            }
        }
        if let mask = currentMask {
            return mask.isOpaque(x: x, y: y + crop * sprite.height, in: sprite)
        }
        return image.hitTest(CGRect(x: x, y: y + crop * sprite.height, width: 1, height: 1),
                             withDestinationRect: CGRect(origin: .zero, size: sprite), context: nil, hints: nil, flipped: false)
    }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    func accepts(at point: CGPoint) -> Bool { easyClick ? bounds.contains(point) : opaque(at: point) }
    override func hitTest(_ point: NSPoint) -> NSView? { (isDragging || accepts(at: point)) ? self : nil }
    override func mouseDown(with event: NSEvent) {
        let mouse = NSEvent.mouseLocation
        pressPoint = mouse
        if let win = window {
            dragOffset = CGPoint(x: mouse.x - win.frame.minX, y: mouse.y - win.frame.minY)
        }
        dragged = false
        isDragging = true
        onDragStart?()
    }
    override func mouseDragged(with event: NSEvent) {
        let mouse = NSEvent.mouseLocation
        if !dragged && hypot(mouse.x - pressPoint.x, mouse.y - pressPoint.y) < (easyClick ? 10 : 4) { return }
        dragged = true
        onDrag?(CGPoint(x: mouse.x - dragOffset.x, y: mouse.y - dragOffset.y))
    }
    override func mouseUp(with event: NSEvent) {
        isDragging = false
        dragged ? onDrop?() : onClick?()
    }
    override func rightMouseDown(with event: NSEvent) { onMenu?() }
}

final class PetWindow: NSWindow {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

struct CachedClip {
    let frames: [NSImage]
    var lastUsed: Double
}

final class PetApp: NSObject, NSApplicationDelegate, NSMenuDelegate {
    var settings = Settings.load()
    var window: PetWindow!
    var petView: PetView!
    var liveWindow: LiveCaptureWindow?
    var status: NSStatusItem!
    var timer: Timer?
    var frames: [NSImage] = []
    var clips: [String: Clip] = [:]
    var clipCache: [String: CachedClip] = [:]
    var mode = "crawl" { didSet { petView?.easyClick = mode == "thirsty" } }
    var clipID = ""
    var frame = 0
    var frameTime = 0.0
    var lastTime = ProcessInfo.processInfo.systemUptime
    var lastScan = 0.0
    var lastEvict = 0.0
    var lastThirsty = 0.0
    var edge: CGRect = .zero
    var windows = [Int: CGRect](), paths = [Outline](), route: Outline?
    var previousArea = CGRect.zero, previousHeight: CGFloat = 0, fallback = true
    var shake = Shake(), ignoredID = 0, ignoreUntil = 0.0, throwSpeed = 0.0
    var crawlPhase = 0.0
    var speed = 130.0, targetSpeed = 130.0, nextSpeed = 0.0, nextTurn = 0.0
    var nextDrink = 0.0, nextDance = 0.0, paused = false, drinkTier = 1
    var dockSide: DockSide?
    let dockPreferences = UserDefaults(suiteName: "com.apple.dock")
    var lastFront: Int32?, frontID: Int?, followAt = 0.0, nextHop = 0.0, hopTime = 0.0, hopStart = CGPoint.zero
    var crossAfter = 0.0, exploreAt = 0.0, atSeam = false
    var music = Music(), audioLabel = NSTextField(labelWithString: "")
    var updateStatusLabel = NSTextField(labelWithString: "")
    var updateCheckButton: NSButton?
    var lastDrag = 0.0, lastX = 0.0
    var settingsControls = [String: NSButton]()
    var settingSliders = [Setting: NSSlider](), settingFields = [Setting: NumberField]()
    var drinkLabel = NSTextField(labelWithString: "")
    var travel: CGFloat = 0
    var direction: CGFloat = 1
    var fallVelocity: CGFloat = 0
    var busyUntil = 0.0
    var settingsWindow: NSWindow?
    var fullscreen = false
    var surfaces: [CGRect] = []
    let assetRoot = Bundle.main.resourceURL!.appendingPathComponent("Assets")

    let scanQueue = DispatchQueue(label: "pet.scan", qos: .userInteractive)
    var scanInFlight = false
    var danceBeat = 0.0
    var lastHitMouse = CGPoint(x: -99999, y: -99999)
    var lastHitRevision: UInt64 = UInt64.max
    var lastHitIgnore = false
    var dragAreas: [CGRect] = []

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        settings.height = min(260, max(28, settings.height))
        settings.speed = min(600, max(20, settings.speed))
        settings.brightness = min(1.40, max(0.30, settings.brightness))
        settings.opacity = min(1, max(0.15, settings.opacity))
        settings.turnChance = min(100, max(0, settings.turnChance))
        settings.stages = settings.stages
        let json = assetRoot.appendingPathComponent("Clips/clips.json")
        if let data = try? Data(contentsOf: json) { clips = (try? JSONDecoder().decode([String: Clip].self, from: data)) ?? [:] }
        for i in 0..<3 { if let image = NSImage(contentsOf: assetRoot.appendingPathComponent("frame_\(i).png")) { frames.append(image) } }
        guard frames.count == 3 else { NSApp.terminate(nil); return }
        let size = NSSize(width: settings.height * 496 / 374, height: settings.height)
        let screen = NSScreen.main?.visibleFrame ?? CGRect(x: 0, y: 0, width: 1000, height: 700)
        window = PetWindow(contentRect: CGRect(x: screen.midX, y: screen.minY, width: size.width, height: size.height), styleMask: .borderless, backing: .buffered, defer: false)
        window.isOpaque = false; window.backgroundColor = .clear; window.hasShadow = false
        window.isMovable = false
        window.level = .floating; window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        window.ignoresMouseEvents = settings.clickThrough
        petView = PetView(frame: CGRect(origin: .zero, size: size))
        petView.image = frames[0]
        petView.crop = CGFloat(settings.crop / 100)
        petView.brightness = settings.brightness
        window.contentView = petView
        window.alphaValue = settings.opacity
        petView.onDragStart = { [weak self] in
            guard let self else { return }
            self.dragAreas = NSScreen.screens.map { $0.frame.insetBy(dx: 3, dy: 3) }
        }
        petView.onClick = { [weak self] in self?.clickPet() }
        petView.onDrag = { [weak self] origin in self?.drag(toOrigin: origin) }
        petView.onDrop = { [weak self] in self?.dropPet() }
        petView.onMenu = { [weak self] in self?.showPetMenu() }
        status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        status.button?.title = "🍶"
        status.menu = makeMenu()
        window.orderFrontRegardless()
        if settings.hidden { window.orderOut(nil) }
        if CommandLine.arguments.contains("--diagnose") {
            let until = lastTime + 300
            Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] timer in
                guard let self, self.lastTime < until else { timer.invalidate(); return }
                print(self.music.message, self.mode, self.currentScreen().frame.origin, self.frame)
                fflush(stdout)
            }
        }
        if CommandLine.arguments.contains("--next-display") {
            DispatchQueue.main.asyncAfter(deadline: .now() + 4) { self.nextDisplay() }
        }
        configure()
        observeApps()
        nextHop = lastTime + 18
        scan(manual: true)
        locate(CGPoint(x: screen.midX, y: screen.minY), limit: .infinity, floor: true)
        resetSprite()
        positionOnEdge()
        play("startup", mode: "startup")
        lastThirsty = lastTime
        preloadMusicClips()
        syncLiveCapture()
        let fps = min(120.0, max(60.0, Double(NSScreen.main?.maximumFramesPerSecond ?? 60)))
        let t = Timer(timeInterval: 1.0 / fps, repeats: true) { [weak self] _ in self?.tick() }
        t.tolerance = 0.001
        RunLoop.main.add(t, forMode: .common)
        timer = t
    }

    func applicationWillTerminate(_ notification: Notification) {
        settingsWindow?.makeFirstResponder(nil)
    }

    func setWindowFrame(_ rect: CGRect) {
        let cur = window.frame
        if abs(cur.width - rect.width) < 0.25 && abs(cur.height - rect.height) < 0.25 {
            if abs(cur.minX - rect.minX) > 0.05 || abs(cur.minY - rect.minY) > 0.05 {
                window.setFrameOrigin(rect.origin)
            }
        } else {
            window.setFrame(rect, display: false)
        }
    }

    func currentScreen() -> NSScreen { NSScreen.screens.first(where: { $0.frame.contains(window.frame.midPoint) }) ?? NSScreen.main ?? NSScreen.screens[0] }

    private struct ScreenInfo {
        let frame: CGRect
        let visibleFrame: CGRect
    }

    func scheduleScan() {
        guard !scanInFlight else { return }
        scanInFlight = true
        let initialScreen = currentScreen()
        let allScreens = NSScreen.screens.map { ScreenInfo(frame: $0.frame, visibleFrame: $0.visibleFrame) }
        let mainMaxY = allScreens.first?.frame.maxY ?? initialScreen.frame.maxY
        let ownPID = ProcessInfo.processInfo.processIdentifier
        let active = NSWorkspace.shared.frontmostApplication?.processIdentifier
        if active != ownPID { lastFront = active }
        let front = lastFront
        let keepDock = musicOnDock
        if keepDock { followAt = 0 }
        let canSwitchScreen = followAt > 0 && lastTime >= followAt && (!paused && (mode == "crawl" || mode == "dance"))
        let allowCross = enabled("cross") && lastTime >= crossAfter
        let focusOnly = enabled("focus")
        let hiddenSide = dockPreferences?.bool(forKey: "autohide") == true ? (dockPreferences?.string(forKey: "orientation") ?? "bottom") : nil
        let prevWindows = windows
        let prevArea = previousArea
        let prevH = previousHeight
        let curH = crawlHeight

        scanQueue.async { [weak self] in
            let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
            var targetScreen = ScreenInfo(frame: initialScreen.frame, visibleFrame: initialScreen.visibleFrame)
            var switched = false
            var clearFollow = false

            if canSwitchScreen,
               let appWindow = info.first(where: { ($0[kCGWindowOwnerPID as String] as? Int32) == front && ($0[kCGWindowLayer as String] as? Int) == 0 }),
               let b = appWindow[kCGWindowBounds as String] as? [String: CGFloat],
               let x = b["X"], let y = b["Y"], let w = b["Width"], let h = b["Height"] {
                let center = CGPoint(x: x + w / 2, y: mainMaxY - y - h / 2)
                if let other = allScreens.first(where: { $0.frame.contains(center) }), other.frame != targetScreen.frame {
                    if allowCross && Bool.random() {
                        targetScreen = other
                        switched = true
                    } else {
                        clearFollow = true
                    }
                }
            }

            let dock = DockSide.detect(screen: targetScreen.frame, visible: targetScreen.visibleFrame, hiddenSide: hiddenSide)
            let frame = targetScreen.visibleFrame.insetBy(dx: 3, dy: 3)
            var full = false
            var items = [(Int, CGRect)]()
            var newFrontID: Int?

            for item in info {
                guard let pid = item[kCGWindowOwnerPID as String] as? Int32, pid != ownPID,
                      let layer = item[kCGWindowLayer as String] as? Int, layer == 0,
                      let bounds = item[kCGWindowBounds as String] as? [String: Any],
                      let x = bounds["X"] as? CGFloat, let y = bounds["Y"] as? CGFloat,
                      let w = bounds["Width"] as? CGFloat, let h = bounds["Height"] as? CGFloat,
                      w > 100, h > 80 else { continue }
                let rect = CGRect(x: x, y: mainMaxY - y - h, width: w, height: h)
                guard rect.intersects(targetScreen.frame) else { continue }
                if rect.width >= targetScreen.frame.width - 5 && rect.height >= targetScreen.frame.height - 5 { full = true }
                guard let clipped = rect.intersection(frame).nonEmpty,
                      let id = item[kCGWindowNumber as String] as? Int,
                      (item[kCGWindowAlpha as String] as? Double ?? 1) > 0.05 else { continue }
                if pid == front && newFrontID == nil { newFrontID = id }
                if clipped.contains(frame.insetBy(dx: 1, dy: 1)) { break }
                if !items.contains(where: { $0.1.contains(clipped) }) { items.append((id, clipped)) }
            }
            if focusOnly, let id = newFrontID { items = items.filter { $0.0 == id } }

            let currentDict = Dictionary(uniqueKeysWithValues: items)
            let needRebuild = (!keepDock || frame != prevArea || prevH != curH) &&
                (currentDict != prevWindows || frame != prevArea || prevH != curH)
            var builtPaths: [Outline]?
            var builtFallback = false
            if needRebuild {
                var p = Outline.build(frame, items, curH)
                if p.isEmpty && items.count > 1 { p = Outline.build(frame, [items[0]], curH) }
                builtFallback = p.isEmpty || items.isEmpty
                builtPaths = builtFallback ? [] : p
            }

            DispatchQueue.main.async {
                guard let self else { return }
                self.scanInFlight = false
                if switched {
                    self.atSeam = true
                    self.crossAfter = self.lastTime + 10
                    self.exploreAt = self.lastTime + 45
                } else if clearFollow {
                    self.followAt = 0
                }
                self.dockSide = dock
                self.surfaces = [frame]
                self.frontID = newFrontID
                self.fullscreen = full
                if let builtPaths {
                    self.applyRebuilt(frame, current: currentDict, builtPaths: builtPaths, isFallback: builtFallback)
                }
            }
        }
    }

    func scan(on target: NSScreen? = nil, manual: Bool = false) {
        var screen = target ?? currentScreen()
        let keepDock = !manual && target == nil && musicOnDock
        if keepDock { followAt = 0 }
        let ownPID = ProcessInfo.processInfo.processIdentifier
        let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
        var full = false
        var items = [(Int, CGRect)]()
        let active = NSWorkspace.shared.frontmostApplication?.processIdentifier
        if active != ownPID { lastFront = active }
        let front = lastFront
        if target == nil && followAt > 0 && lastTime >= followAt && (manual || (!paused && (mode == "crawl" || mode == "dance"))),
           let appWindow = info.first(where: { ($0[kCGWindowOwnerPID as String] as? Int32) == front && ($0[kCGWindowLayer as String] as? Int) == 0 }),
           let b = appWindow[kCGWindowBounds as String] as? [String: CGFloat],
           let x = b["X"], let y = b["Y"], let w = b["Width"], let h = b["Height"] {
            let center = CGPoint(x: x + w / 2, y: (NSScreen.screens.first?.frame.maxY ?? 0) - y - h / 2)
            if let other = NSScreen.screens.first(where: { $0.frame.contains(center) }), other != screen {
                if manual || (enabled("cross") && lastTime >= crossAfter && Bool.random()) {
                    screen = other
                    atSeam = true; crossAfter = lastTime + 10; exploreAt = lastTime + 45
                } else { followAt = 0 }
            }
        }
        let visible = screen.visibleFrame
        let hiddenSide = dockPreferences?.bool(forKey: "autohide") == true ? dockPreferences?.string(forKey: "orientation") ?? "bottom" : nil
        dockSide = DockSide.detect(screen: screen.frame, visible: visible, hiddenSide: hiddenSide)
        let frame = visible.insetBy(dx: 3, dy: 3)
        surfaces = [frame]
        frontID = nil
        let mainHeight = NSScreen.screens.first?.frame.maxY ?? frame.maxY
        for item in info {
            guard let pid = item[kCGWindowOwnerPID as String] as? Int32, pid != ownPID,
                  let layer = item[kCGWindowLayer as String] as? Int, layer == 0,
                  let bounds = item[kCGWindowBounds as String] as? [String: Any],
                  let x = bounds["X"] as? CGFloat, let y = bounds["Y"] as? CGFloat,
                  let w = bounds["Width"] as? CGFloat, let h = bounds["Height"] as? CGFloat,
                  w > 100, h > 80 else { continue }
            let rect = CGRect(x: x, y: mainHeight - y - h, width: w, height: h)
            guard rect.intersects(screen.frame) else { continue }
            if rect.width >= screen.frame.width - 5 && rect.height >= screen.frame.height - 5 { full = true }
            guard let clipped = rect.intersection(frame).nonEmpty,
                  let id = item[kCGWindowNumber as String] as? Int,
                  (item[kCGWindowAlpha as String] as? Double ?? 1) > 0.05 else { continue }
            if pid == front && frontID == nil { frontID = id }
            if clipped.contains(frame.insetBy(dx: 1, dy: 1)) { break }
            if !items.contains(where: { $0.1.contains(clipped) }) { items.append((id, clipped)) }
        }
        if enabled("focus"), let id = frontID { items = items.filter { $0.0 == id } }

        if !keepDock || frame != previousArea || previousHeight != crawlHeight {
            rebuild(frame, items)
        }
        fullscreen = full
    }

    var crawlHeight: CGFloat { settings.height * (1 - settings.crop / 100) }
    var crawlWidth: CGFloat { settings.height * 496 / 374 }
    var track: Track { Track(edge, inside: true, width: crawlWidth, height: crawlHeight) }

    func resetSprite() {
        petView.squeeze = 1; petView.dizzy = 0
        petView.sprite = CGSize(width: crawlWidth, height: settings.height)
        petView.crop = settings.crop / 100
        petView.brightness = settings.brightness
        petView.angle = 0
        frame = 0
        petView.image = frames[0]
    }

    @discardableResult func attachNear(_ point: CGPoint, maxDistance: CGFloat) -> Bool {
        guard locate(point, limit: maxDistance) else { return false }
        mode = "crawl"
        resetSprite()
        positionOnEdge()
        return true
    }

    func positionOnEdge() {
        let amount = enabled("wriggle") ? min(1, max(0.1, defaults.double(forKey: "amp") / 100)) : 0
        let scale = crawlScale(crawlPhase, amount)
        let basePose = currentPose
        let winPose = amount > 0
            ? basePose.scaledForCrawl(width: crawlWidth, height: crawlHeight, scale: CGSize(width: 1 + 0.08 * amount, height: 1))
            : basePose
        petView.sprite = CGSize(width: crawlWidth * scale.width, height: settings.height)
        petView.crop = settings.crop / 100
        petView.brightness = settings.brightness
        petView.angle = basePose.angle
        petView.flippedX = direction > 0
        setWindowFrame(winPose.rect.keptInside(surfaces[0]))
    }

    func tick() {
        let now = ProcessInfo.processInfo.systemUptime
        let dt = min(0.05, now - lastTime); lastTime = now
        if mode != "drag" && now - lastScan > (NSEvent.pressedMouseButtons != 0 ? 0.10 : 0.24) {
            lastScan = now
            scheduleScan()
            considerCrossing()
            music.check(now)
            audioLabel.stringValue = music.message
            if now - music.stamp > 1 { music.active = false }
            if followAt > 0 && now >= followAt && ["crawl", "dance", "fall", "dizzy", "hop"].contains(mode) {
                followAt = 0
                if !paused, !musicOnDock, let id = frontID { transfer(to: id) }
            }
        }
        if now - lastEvict > 5 {
            lastEvict = now
            let keep = ["crawl", "fall", "hop", "drag"].contains(mode) ? "" : clipID
            let keepMusic = enabled("music")
            let musicIDs: Set<String> = ["jump_1", "jump_2", "shake_1", "shake_2", "shake_3"]
            clipCache = clipCache.filter {
                $0.key == keep || (keepMusic && musicIDs.contains($0.key)) || now - $0.value.lastUsed <= 15.0
            }
        }
        let shouldShow = !settings.hidden && !(settings.hideFullscreen && fullscreen)
        if shouldShow && !window.isVisible { window.orderFrontRegardless() }
        if !shouldShow && window.isVisible { window.orderOut(nil) }
        if mode != "drag" && NSEvent.pressedMouseButtons == 0 {
            let ignore: Bool
            if settings.clickThrough {
                ignore = true
            } else {
                let globalMouse = NSEvent.mouseLocation
                if !window.frame.contains(globalMouse) {
                    ignore = true
                } else {
                    let rev = petView.visualRevision
                    if globalMouse == lastHitMouse && rev == lastHitRevision {
                        ignore = lastHitIgnore
                    } else {
                        let local = window.mouseLocationOutsideOfEventStream
                        ignore = !petView.accepts(at: local)
                        lastHitMouse = globalMouse
                        lastHitRevision = rev
                        lastHitIgnore = ignore
                    }
                }
            }
            if window.ignoresMouseEvents != ignore { window.ignoresMouseEvents = ignore }
        }
        if !shouldShow && mode != "closing" {
            pushLiveSnapshot(now: now)
            return
        }
        if mode == "hop" { hop() }
        else if mode == "crawl" {
            if paused { pushLiveSnapshot(now: now); return }
            if now >= nextDrink && enabled("thirst") { thirstyNow(); pushLiveSnapshot(now: now); return }
            if music.active && enabled("music") { dance(); pushLiveSnapshot(now: now); return }
            if now >= nextHop && enabled("hop") {
                nextHop = now + 18
                if !musicOnDock { transfer(to: nil) }
                if mode == "hop" { pushLiveSnapshot(now: now); return }
            }
            advanceWalk(dt)
        } else if mode == "dance" {
            if now >= nextDrink && enabled("thirst") { thirstyNow(); pushLiveSnapshot(now: now); return }
            musicFrame(dt)
        } else if mode == "fall" { falling(dt) }
        else if mode == "dizzy" {
            let t = 1.65 + now - busyUntil
            petView.squeeze = 1 - 0.46 * exp(-8 * t) * cos(20 * t)
            petView.dizzy = t
            if now >= busyUntil {
                attachNear(CGPoint(x: window.frame.midX, y: window.frame.minY + crawlHeight / 2), maxDistance: .infinity)
            }
        } else if mode == "thirsty" && now - lastThirsty >= 55 {
            scheduleDrink(); restoreCrawl()
        } else if mode != "drag" {
            advanceClip(dt)
        }
        pushLiveSnapshot(now: now)
    }

    private static func sliceClip(_ id: String, clip: Clip, assetRoot: URL) -> [NSImage]? {
        let url = assetRoot.appendingPathComponent("Clips/\(id).png")
        guard let sheet = NSImage(contentsOf: url),
              let cg = sheet.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return nil }
        var sliced: [NSImage] = []
        sliced.reserveCapacity(clip.frameCount)
        let fSize = NSSize(width: clip.frameWidth, height: clip.frameHeight)
        let rgb = CGColorSpaceCreateDeviceRGB()
        for i in 0..<clip.frameCount {
            let col = i % clip.cols, row = i / clip.cols
            let rect = CGRect(x: col * clip.frameWidth, y: row * clip.frameHeight, width: clip.frameWidth, height: clip.frameHeight)
            guard let part = cg.cropping(to: rect) else { continue }
            // Pre-decode PNG-8 indexed frames into native 32-bit BGRA for stutter-free drawing.
            if let ctx = CGContext(data: nil, width: clip.frameWidth, height: clip.frameHeight,
                                   bitsPerComponent: 8, bytesPerRow: 0, space: rgb,
                                   bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue) {
                ctx.draw(part, in: CGRect(origin: .zero, size: fSize))
                if let decoded = ctx.makeImage() {
                    sliced.append(NSImage(cgImage: decoded, size: fSize))
                    continue
                }
            }
            sliced.append(NSImage(cgImage: part, size: fSize))
        }
        return sliced.count == clip.frameCount ? sliced : nil
    }

    func preloadMusicClips() {
        let musicIDs = ["jump_1", "jump_2", "shake_1", "shake_2", "shake_3"]
        let pairs = musicIDs.compactMap { id in clips[id].map { (id, $0) } }
        let root = assetRoot
        DispatchQueue.global(qos: .utility).async { [weak self] in
            var loaded: [(String, [NSImage])] = []
            for (id, clip) in pairs {
                if let frames = Self.sliceClip(id, clip: clip, assetRoot: root) {
                    loaded.append((id, frames))
                }
            }
            DispatchQueue.main.async {
                guard let self else { return }
                for (id, frames) in loaded where self.clipCache[id] == nil {
                    self.clipCache[id] = CachedClip(frames: frames, lastUsed: self.lastTime)
                }
            }
        }
    }

    private func cachedFrames(for id: String, clip: Clip) -> [NSImage]? {
        if var entry = clipCache[id] {
            entry.lastUsed = lastTime
            clipCache[id] = entry
            return entry.frames
        }
        guard let sliced = Self.sliceClip(id, clip: clip, assetRoot: assetRoot) else { return nil }
        clipCache[id] = CachedClip(frames: sliced, lastUsed: lastTime)
        return sliced
    }

    func play(_ id: String, mode newMode: String) {
        guard clips[id] != nil else { return }
        petView.squeeze = 1; petView.dizzy = 0
        clipID = id; mode = newMode; frame = 0; frameTime = 0
        danceBeat = music.bpm > 0 ? music.phase + (lastTime - music.stamp) * music.bpm / 60 : 0
        showClipFrame()
    }

    func showClipFrame() {
        guard let clip = clips[clipID],
              let sliced = cachedFrames(for: clipID, clip: clip),
              frame >= 0, frame < sliced.count else { return }
        petView.image = sliced[frame]
        let h = settings.height * 1.65 * clip.heightRatioToStanding
        let w = h * Double(clip.frameWidth) / Double(clip.frameHeight)
        let pose = currentPose
        let a = mode == "dance" ? pose.angle : 0
        let dx = sin(a), dy = cos(a)
        let center = CGPoint(x: pose.center.x - dx * (h - crawlHeight) / 2, y: pose.center.y + dy * (h - crawlHeight) / 2)
        petView.sprite = CGSize(width: w, height: h)
        petView.crop = 0; petView.angle = a; petView.flippedX = false; petView.brightness = settings.brightness
        let size = CGSize(width: w * abs(dy) + h * abs(dx), height: h * abs(dy) + w * abs(dx))
        setWindowFrame(Pose(center: center, angle: a, size: size).rect.keptInside(surfaces[0]))
    }

    func advanceClip(_ dt: Double) {
        guard let clip = clips[clipID] else { mode = "crawl"; return }
        frameTime += dt
        let duration = Double(clip.durationsMs[min(frame, clip.durationsMs.count - 1)]) / 1000
        if frameTime < duration { return }
        frameTime = min(frameTime - duration, duration)
        frame += 1
        if frame >= clip.frameCount {
            if mode == "thirsty" || mode == "dance" { frame = 0 }
            else if mode == "toast" { play("drink_\(drinkTier)_\(enabled("happy") || Bool.random() ? "happy" : "sad")", mode: "result"); return }
            else if mode == "closing" { NSApp.terminate(nil); return }
            else { restoreCrawl(); return }
        }
        showClipFrame()
    }

    func restoreCrawl() {
        let center = CGPoint(x: window.frame.midX, y: window.frame.minY + crawlHeight / 2)
        attachNear(center, maxDistance: .infinity)
    }
    func tier() -> Int { settings.stages.stage(max(1, settings.dailyCount)) }
    func drink() {
        guard !["closing", "toast", "result"].contains(mode) else { return }
        resetDay()
        settings.hidden = false
        settings.dailyCount += 1; settings.save()
        drinkTier = tier()
        refreshDrinkLabel()
        scheduleDrink()
        locate(window.frame.midPoint, limit: .infinity, floor: true)
        play("toast_\(drinkTier)", mode: "toast")
    }
    @objc func thirstyNow() {
        guard !["closing", "toast", "result"].contains(mode) else { return }
        settings.hidden = false; settings.save()
        lastThirsty = lastTime
        locate(window.frame.midPoint, limit: .infinity, floor: true)
        play("thirsty", mode: "thirsty")
    }
    func clickPet() { if mode == "thirsty" { drink() } }
    func drag(toOrigin origin: CGPoint) {
        guard mode != "closing" else { return }
        let now = ProcessInfo.processInfo.systemUptime
        var targetOrigin = origin
        if mode != "drag" {
            dragAreas = NSScreen.screens.map { $0.frame.insetBy(dx: 3, dy: 3) }
            let mouse = NSEvent.mouseLocation
            if abs(window.frame.width - crawlWidth) > 2 || abs(window.frame.height - settings.height) > 2 || abs(petView.angle) > 0.05 {
                resetSprite()
                let upright = CGSize(width: crawlWidth, height: settings.height)
                petView.dragOffset = CGPoint(x: upright.width / 2, y: upright.height / 2)
                targetOrigin = CGPoint(x: mouse.x - upright.width / 2, y: mouse.y - upright.height / 2)
                setWindowFrame(CGRect(origin: targetOrigin, size: upright))
            }
            lastX = mouse.x
            lastDrag = now
            throwSpeed = 0
            mode = "drag"
        }
        let size = window.frame.size
        let center = CGPoint(x: targetOrigin.x + size.width / 2, y: targetOrigin.y + size.height / 2)
        let dt = now - lastDrag
        if dt > 0.002 {
            throwSpeed = min(850, max(-850, (center.x - lastX) / dt))
            lastX = center.x; lastDrag = now
        }
        let area = dragAreas.first { $0.contains(center) } ?? surfaces[0]
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        window.setFrameOrigin(CGRect(origin: targetOrigin, size: size).keptInside(area).origin)
        CATransaction.commit()
    }
    func startFall() {
        if mode != "drag" || lastTime - lastDrag > 0.12 { throwSpeed = 0 }
        let p = window.frame.midPoint
        resetSprite()
        setWindowFrame(CGRect(x: p.x - crawlWidth / 2, y: p.y - crawlHeight / 2, width: crawlWidth, height: crawlHeight).keptInside(surfaces[0]))
        mode = "fall"
        fallVelocity = 0
    }
    func dropPet() {
        scan(manual: true)
        let area = surfaces[0]
        let nearBottomDock = dockSide == .bottom && window.frame.minY <= area.minY + max(42, crawlHeight * 0.48)
        let dropPoint = nearBottomDock
            ? CGPoint(x: window.frame.midX, y: area.minY + crawlHeight / 2)
            : window.frame.midPoint
        if nearBottomDock, locate(dropPoint, limit: max(140, crawlHeight * 1.4), floor: true, prefer: 0) {
            mode = "crawl"
            resetSprite()
            positionOnEdge()
            return
        }
        if !attachNear(dropPoint, maxDistance: max(60, crawlHeight * 0.65)) { startFall() }
    }
    @objc func togglePause() { paused.toggle() }
    func makeMenu() -> NSMenu {
        let menu = NSMenu()
        menu.delegate = self
        return menu
    }
    func showPetMenu() {
        makeMenu().popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
    }
    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        resetDay()
        menu.addItem(withTitle: "请她喝一杯（今日 \(settings.dailyCount) 杯 · 第 \(tier()) 阶段）", action: #selector(drinkAction), keyEquivalent: "")
        menu.addItem(withTitle: "让她现在想喝酒", action: #selector(thirstyNow), keyEquivalent: "")
        menu.addItem(withTitle: paused ? "继续爬行" : "暂停爬行", action: #selector(togglePause), keyEquivalent: "")
        if NSScreen.screens.count > 1 { menu.addItem(withTitle: "移到另一台显示器", action: #selector(nextDisplay), keyEquivalent: "") }
        menu.addItem(withTitle: "移到当前应用", action: #selector(goToApp), keyEquivalent: "")
        menu.addItem(withTitle: settings.hidden ? "显示" : "隐藏桌宠", action: #selector(toggleHidden), keyEquivalent: "")
        menu.addItem(withTitle: "调头", action: #selector(reverse), keyEquivalent: "")
        menu.addItem(withTitle: "随机位置", action: #selector(randomPlace), keyEquivalent: "")
        menu.addItem(withTitle: settings.clickThrough ? "关闭鼠标穿透" : "完全鼠标穿透", action: #selector(toggleClickThrough), keyEquivalent: "")
        menu.addItem(withTitle: settings.liveCapture ? "关闭直播模式" : "直播模式（透明采集窗）", action: #selector(toggleLiveCapture), keyEquivalent: "")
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
        route = paths.randomElement()
        travel = CGFloat.random(in: 0..<(route?.length ?? track.length))
        positionOnEdge()
    }
    @objc func toggleClickThrough() { settings.clickThrough.toggle(); window.ignoresMouseEvents = settings.clickThrough; settings.save() }
    @objc func quit() { if mode == "closing" || settings.hidden { NSApp.terminate(nil); return }; locate(window.frame.midPoint, limit: .infinity, floor: true); play("shutdown", mode: "closing") }
}

extension CGRect { var midPoint: CGPoint { CGPoint(x: midX, y: midY) }; var nonEmpty: CGRect? { isNull || isEmpty ? nil : self } }
@main struct Launcher { static func main() {
    let app = NSApplication.shared
    let delegate = PetApp()
    app.delegate = delegate
    withExtendedLifetime(delegate) { app.run() }
}}
