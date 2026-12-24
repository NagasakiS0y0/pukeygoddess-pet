import AppKit
import CoreGraphics

struct PetRenderSnapshot {
    var visible: Bool
    var image: NSImage?
    var sprite: CGSize
    var crop: CGFloat
    var angle: CGFloat
    var flippedX: Bool
    var squeeze: CGFloat
    var dizzy: Double
    var brightness: Double
    var opacity: Double
    var petCenter: CGPoint
    var windowSize: CGSize
    var workArea: CGRect
}

final class LiveCaptureView: NSView {
    var snapshot: PetRenderSnapshot? {
        didSet { needsDisplay = true }
    }
    private var hovered = false {
        didSet {
            helpButton.isHidden = !hovered && guideBox.isHidden
            needsDisplay = true
        }
    }
    private let helpButton = NSButton(title: "?", target: nil, action: nil)
    private let guideBox = NSView()
    private var tracking: NSTrackingArea?

    override var isOpaque: Bool { false }
    override var mouseDownCanMoveWindow: Bool { true }

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        wantsLayer = true
        setupHelpOverlay()
    }

    required init?(coder: NSCoder) { nil }

    private func setupHelpOverlay() {
        helpButton.wantsLayer = true
        helpButton.isBordered = false
        helpButton.font = .boldSystemFont(ofSize: 13)
        helpButton.contentTintColor = .white
        helpButton.layer?.backgroundColor = NSColor(calibratedRed: 0.16, green: 0.08, blue: 0.13, alpha: 0.88).cgColor
        helpButton.layer?.cornerRadius = 13
        helpButton.layer?.borderColor = NSColor(calibratedRed: 0.97, green: 0.66, blue: 0.75, alpha: 0.75).cgColor
        helpButton.layer?.borderWidth = 1
        helpButton.target = self
        helpButton.action = #selector(toggleGuide)
        helpButton.isHidden = true
        helpButton.toolTip = "直播采集使用说明"
        addSubview(helpButton)

        guideBox.wantsLayer = true
        guideBox.layer?.backgroundColor = NSColor(calibratedRed: 0.10, green: 0.06, blue: 0.09, alpha: 0.92).cgColor
        guideBox.layer?.cornerRadius = 10
        guideBox.layer?.borderColor = NSColor(calibratedRed: 0.97, green: 0.66, blue: 0.75, alpha: 0.75).cgColor
        guideBox.layer?.borderWidth = 1
        guideBox.isHidden = true

        let label = NSTextField(wrappingLabelWithString: "直播模式（透明采集镜像窗）\n1. 在 OBS / 直播软件中添加「macOS 屏幕采集」或「窗口采集」，选择窗口「PukeyGoddessPet Live」。\n2. 窗口自动保留透明通道，无需绿幕抠像；可自由拖拽位置与缩放尺寸。\n3. 鼠标移出后粉框与按钮会自动隐藏。")
        label.textColor = NSColor(calibratedRed: 0.98, green: 0.92, blue: 0.95, alpha: 1)
        label.font = .systemFont(ofSize: 12)
        label.frame = NSRect(x: 12, y: 10, width: 320, height: 92)
        guideBox.addSubview(label)
        addSubview(guideBox)
    }

    @objc private func toggleGuide() {
        guideBox.isHidden.toggle()
        helpButton.isHidden = !hovered && guideBox.isHidden
    }

    override func layout() {
        super.layout()
        helpButton.frame = NSRect(x: bounds.maxX - 38, y: bounds.maxY - 38, width: 26, height: 26)
        guideBox.frame = NSRect(x: max(12, bounds.maxX - 356), y: max(12, bounds.maxY - 154), width: 344, height: 110)
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: bounds, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self, userInfo: nil)
        addTrackingArea(area)
        tracking = area
    }

    override func mouseEntered(with event: NSEvent) { hovered = true }
    override func mouseExited(with event: NSEvent) { hovered = false }

    override func draw(_ dirtyRect: NSRect) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }
        ctx.clear(bounds)
        if hovered {
            ctx.saveGState()
            ctx.setStrokeColor(NSColor(calibratedRed: 0.97, green: 0.66, blue: 0.75, alpha: 0.65).cgColor)
            ctx.setLineWidth(2)
            ctx.stroke(bounds.insetBy(dx: 1, dy: 1))
            ctx.restoreGState()
        }
        guard let s = snapshot, s.visible, let image = s.image,
              s.workArea.width > 1, s.workArea.height > 1 else { return }

        let scale = min(bounds.width / s.workArea.width, bounds.height / s.workArea.height)
        let mappedW = s.workArea.width * scale
        let mappedH = s.workArea.height * scale
        let ox = (bounds.width - mappedW) * 0.5
        let oy = (bounds.height - mappedH) * 0.5
        let center = CGPoint(
            x: ox + (s.petCenter.x - s.workArea.minX) * scale,
            y: oy + (s.petCenter.y - s.workArea.minY) * scale
        )

        ctx.saveGState()
        ctx.clip(to: CGRect(x: ox, y: oy, width: mappedW, height: mappedH))
        // The desktop window fades through alphaValue, which this mirror does not share.
        let faded = s.opacity < 0.995
        if faded { ctx.setAlpha(s.opacity); ctx.beginTransparencyLayer(auxiliaryInfo: nil) }
        PetSpriteRenderer.draw(
            in: ctx,
            center: center,
            boundsHeight: s.windowSize.height * scale,
            image: image,
            sprite: CGSize(width: s.sprite.width * scale, height: s.sprite.height * scale),
            crop: s.crop,
            angle: s.angle,
            flippedX: s.flippedX,
            squeeze: s.squeeze,
            dizzy: s.dizzy,
            brightness: s.brightness
        )
        if faded { ctx.endTransparencyLayer() }
        ctx.restoreGState()
    }
}

final class LiveCaptureWindow: NSWindow {
    let captureView: LiveCaptureView
    private var lastRender = 0.0

    init() {
        let screen = NSScreen.main?.visibleFrame ?? CGRect(x: 0, y: 0, width: 1200, height: 800)
        let w: CGFloat = 960, h: CGFloat = 540
        let rect = CGRect(x: screen.midX - w / 2, y: screen.midY - h / 2, width: w, height: h)
        captureView = LiveCaptureView(frame: CGRect(origin: .zero, size: rect.size))
        super.init(contentRect: rect, styleMask: [.borderless, .resizable], backing: .buffered, defer: false)
        title = "PukeyGoddessPet Live"
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        isMovableByWindowBackground = true
        isReleasedWhenClosed = false
        minSize = NSSize(width: 320, height: 180)
        collectionBehavior = [.managed, .fullScreenAuxiliary]
        contentView = captureView
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    func push(_ snapshot: PetRenderSnapshot, now: Double) {
        guard now - lastRender >= 0.0155 else { return }
        lastRender = now
        captureView.snapshot = snapshot
    }
}

extension PetApp {
    @objc func toggleLiveCapture() {
        settings.liveCapture.toggle()
        settings.save()
        syncLiveCapture()
        syncButtons()
    }

    func syncLiveCapture() {
        if settings.liveCapture {
            if liveWindow == nil {
                liveWindow = LiveCaptureWindow()
            }
            liveWindow?.orderFront(nil)
            pushLiveSnapshot(now: lastTime)
        } else {
            liveWindow?.orderOut(nil)
            liveWindow = nil
        }
    }

    func pushLiveSnapshot(now: Double) {
        guard let liveWindow else { return }
        let area = surfaces.first ?? currentScreen().visibleFrame
        let snapshot = PetRenderSnapshot(
            visible: !settings.hidden && !(settings.hideFullscreen && fullscreen),
            image: petView.image,
            sprite: petView.sprite,
            crop: petView.crop,
            angle: petView.angle,
            flippedX: petView.flippedX,
            squeeze: petView.squeeze,
            dizzy: petView.dizzy,
            brightness: settings.brightness,
            opacity: settings.opacity,
            petCenter: window.frame.midPoint,
            windowSize: window.frame.size,
            workArea: area
        )
        liveWindow.push(snapshot, now: now)
    }
}
