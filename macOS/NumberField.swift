import AppKit

/// "−  value  +" editor placed beside a slider. Enter, Tab, focus loss and closing the window commit; Esc reverts.
final class NumberField: NSView, NSTextFieldDelegate {
    private let range: ValueRange
    private let input = NSTextField(string: "")
    private let minus = NSButton(title: "−", target: nil, action: nil)
    private let plus = NSButton(title: "+", target: nil, action: nil)
    private let onChange: (Double) -> Void
    private(set) var value: Double

    init(frame: NSRect, name: String, range: ValueRange, value: Double, onChange: @escaping (Double) -> Void) {
        self.range = range
        self.value = value
        self.onChange = onChange
        super.init(frame: frame)
        let side: CGFloat = 22
        minus.frame = NSRect(x: 0, y: 0, width: side, height: frame.height)
        plus.frame = NSRect(x: frame.width - side, y: 0, width: side, height: frame.height)
        input.frame = NSRect(x: side + 3, y: 0, width: frame.width - 2 * side - 6, height: frame.height)
        for (button, action, label) in [(minus, #selector(decrease), "减少"), (plus, #selector(increase), "增加")] {
            button.bezelStyle = .smallSquare
            button.target = self
            button.action = action
            button.isContinuous = true
            button.setPeriodicDelay(0.4, interval: 0.08)
            button.setAccessibilityLabel(label + name)
            addSubview(button)
        }
        input.alignment = .center
        input.delegate = self
        input.setAccessibilityLabel(name)
        addSubview(input)
        show(value)
    }
    required init?(coder: NSCoder) { nil }

    var isEnabled: Bool = true { didSet { input.isEnabled = isEnabled; refreshButtons() } }

    /// Displays a value without reporting a change. It replaces any half-typed text: a slider does not take
    /// focus on macOS, so stale text would otherwise be committed over the slider's value later.
    func show(_ newValue: Double) {
        value = newValue
        let text = range.text(newValue)
        input.stringValue = text
        input.currentEditor()?.string = text
        refreshButtons()
    }

    private func refreshButtons() {
        minus.isEnabled = isEnabled && value > range.lo + 1e-6
        plus.isEnabled = isEnabled && value < range.hi - 1e-6
    }
    private func change(to newValue: Double) {
        let changed = abs(newValue - value) > 1e-6
        show(newValue)
        if changed { onChange(newValue) }
    }
    private func commit() {
        let text = input.currentEditor()?.string ?? input.stringValue
        // Focusing a field and leaving it untouched must not round a more precise stored value.
        if text == range.text(value) { return }
        change(to: range.parse(text) ?? value)
    }
    private func step(up: Bool) {
        commit()
        change(to: range.stepped(value, up: up))
    }
    @objc private func decrease() { step(up: false) }
    @objc private func increase() { step(up: true) }

    func controlTextDidEndEditing(_ notification: Notification) { commit() }
    func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        switch selector {
        case #selector(NSResponder.insertNewline(_:)): commit()
        case #selector(NSResponder.cancelOperation(_:)): show(value)
        case #selector(NSResponder.moveUp(_:)): step(up: true)
        case #selector(NSResponder.moveDown(_:)): step(up: false)
        default: return false
        }
        textView.selectAll(nil)
        return true
    }
}
