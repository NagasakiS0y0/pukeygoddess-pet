import Foundation

/// Limits and text conversion for one adjustable setting. Free of AppKit so TrackChecks can cover it.
struct ValueRange {
    let lo, hi, step: Double
    var decimals = 0

    func normalize(_ raw: Double) -> Double {
        guard raw.isFinite else { return lo }
        let unit = pow(10, Double(decimals))
        return (min(hi, max(lo, raw)) * unit).rounded() / unit
    }
    /// Moves to the next whole multiple of `step`, so 137 goes to 140 rather than 147.
    func stepped(_ value: Double, up: Bool) -> Double {
        let next = up ? (value / step + 1e-6).rounded(.down) + 1 : (value / step - 1e-6).rounded(.up) - 1
        return normalize(next * step)
    }
    func parse(_ text: String) -> Double? {
        var raw = text.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: ",", with: ".")
        if raw.hasSuffix("%") { raw = String(raw.dropLast()).trimmingCharacters(in: .whitespaces) }
        guard let value = Double(raw), value.isFinite else { return nil }
        return normalize(value)
    }
    func text(_ value: Double) -> String { String(format: "%.\(decimals)f", value) }
}

/// First cup number of the second and third drinking stage. The third never starts before the second.
struct DrinkStages: Equatable {
    static let cups = ValueRange(lo: 1, hi: 999, step: 1)
    let second, third: Int

    init(second: Int, third: Int) {
        self.second = min(999, max(1, second))
        self.third = min(999, max(self.second, third))
    }
    func stage(_ cups: Int) -> Int { cups >= third ? 3 : cups >= second ? 2 : 1 }
}

enum RandomTurn {
    static let chance = ValueRange(lo: 0, hi: 100, step: 10)
    static func delay() -> Double { Double.random(in: 6...10) }
    /// `roll` is uniform in 0..<100, so 0% never turns and 100% always does.
    static func happens(chance: Double, roll: Double = Double.random(in: 0..<100)) -> Bool { roll < chance }
}
