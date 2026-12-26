// Colours, text and key-shaped buttons, plus the base class for every drawn part of the window.
import AppKit

enum Look {
    static func c(_ r: Int, _ g: Int, _ b: Int, _ a: CGFloat = 1) -> NSColor { NSColor(srgbRed: CGFloat(r) / 255, green: CGFloat(g) / 255, blue: CGFloat(b) / 255, alpha: a) }
    static let back = c(0x0B, 0x0B, 0x0C), panel = c(0x19, 0x19, 0x1B), line = c(0x33, 0x33, 0x36), text = c(0xEC, 0xEC, 0xEE), dim = c(0xBE, 0xBE, 0xC4), good = c(0x5B, 0xD0, 0x8A), bad = c(0xF0, 0x6E, 0x5A)
    static let star = c(0xF4, 0xBC, 0x4E), cap = c(0xF1, 0xF1, 0xF3), capEdge = c(0xA9, 0xA9, 0xB0), ink = c(0x14, 0x14, 0x16), raised = c(0x26, 0x26, 0x29), faint = c(0x6A, 0x6A, 0x6E), plate = c(11, 11, 12, 0.78), blue = c(0x5A, 0xA9, 0xFF), blueTint = c(0x3C, 0x8C, 0xF0, 0.19), shade = c(11, 11, 12, 0.67), cover = c(11, 11, 12, 0.95)
    static func str(_ s: String, _ size: CGFloat, _ color: NSColor = text, bold: Bool = false, clip: Bool = false) -> NSAttributedString {
        let p = NSMutableParagraphStyle(); if clip { p.lineBreakMode = .byTruncatingTail }
        return NSAttributedString(string: s, attributes: [.font: NSFont.systemFont(ofSize: size, weight: bold ? .semibold : .regular), .foregroundColor: color, .paragraphStyle: p])
    }
}

/// One shortcut: "← →" makes two key caps. Clicking it does the same as pressing the key.
struct Hint {
    var keys: String, text: String, color: NSColor?, run: (() -> Void)?, first: (() -> Void)?     // with "← →", first belongs to the left-hand cap
    init(keys: String, text: String, color: NSColor? = nil, run: (() -> Void)? = nil) { self.keys = keys; self.text = text; self.color = color; self.run = run }
}

/// A view that draws itself and remembers which areas can be clicked. VoiceOver sees each area as a button.
class Canvas: NSView {
    struct Area { let rect: NSRect, label: String, run: () -> Void }
    var areas: [Area] = []
    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for e: NSEvent?) -> Bool { true }
    override func draw(_ r: NSRect) { areas = []; paint(); window?.invalidateCursorRects(for: self) }
    func paint() {}
    func tap(_ r: NSRect, _ label: String, _ f: @escaping () -> Void) { areas.append(Area(rect: r, label: label, run: f)) }
    func hit(_ e: NSEvent) -> Bool { let p = convert(e.locationInWindow, from: nil); if let a = areas.last(where: { $0.rect.contains(p) }) { a.run(); return true }; return false }
    override func mouseDown(with e: NSEvent) { _ = hit(e) }
    override func resetCursorRects() { for a in areas { addCursorRect(a.rect, cursor: .pointingHand) } }
    override func isAccessibilityElement() -> Bool { false }
    override func accessibilityRole() -> NSAccessibility.Role? { .group }
    override func accessibilityChildren() -> [Any]? {
        areas.map { a in let e = Spoken(); e.run = a.run; e.setAccessibilityRole(.button); e.setAccessibilityLabel(a.label); e.setAccessibilityParent(self); e.setAccessibilityFrameInParentSpace(NSRect(x: a.rect.minX, y: bounds.height - a.rect.maxY, width: a.rect.width, height: a.rect.height)); return e }
    }
    final class Spoken: NSAccessibilityElement { var run: (() -> Void)?; override func accessibilityPerformPress() -> Bool { run?(); return true } }

    // ---- drawing helpers ----

    func fill(_ r: NSRect, _ c: NSColor, _ radius: CGFloat = 0) { c.setFill(); if radius > 0 { NSBezierPath(roundedRect: r, xRadius: radius, yRadius: radius).fill() } else { r.fill(using: .sourceOver) } }
    func frame(_ r: NSRect, _ c: NSColor, _ w: CGFloat, _ radius: CGFloat = 0) { c.setStroke(); let p = radius > 0 ? NSBezierPath(roundedRect: r.insetBy(dx: w / 2, dy: w / 2), xRadius: radius, yRadius: radius) : NSBezierPath(rect: r.insetBy(dx: w / 2, dy: w / 2)); p.lineWidth = w; p.stroke() }
    @discardableResult func write(_ s: NSAttributedString, _ x: CGFloat, _ y: CGFloat, width: CGFloat = 10_000, center: Bool = false, right: Bool = false, height: CGFloat = 10_000) -> NSSize {
        let b = s.boundingRect(with: NSSize(width: width, height: height), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine]).size, z = NSSize(width: ceil(b.width), height: ceil(b.height))
        s.draw(with: NSRect(x: center ? x + (width - z.width) / 2 : right ? x + width - z.width : x, y: y, width: z.width + 1, height: z.height), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine]); return z
    }
    func capSize(_ k: String, _ size: CGFloat) -> NSSize { let t = Look.str(k, size, Look.ink, bold: true).size(); return NSSize(width: max(size * 1.9, ceil(t.width) + size), height: ceil(t.height) + 8) }
    /// Draws one key cap and returns its size.
    @discardableResult func cap(_ k: String, _ x: CGFloat, _ y: CGFloat, _ size: CGFloat, _ color: NSColor? = nil) -> NSSize {
        let z = capSize(k, size), r = NSRect(origin: NSPoint(x: x, y: y), size: z)
        if color == nil { fill(r, Look.capEdge, 5); fill(NSRect(x: x, y: y, width: z.width, height: z.height - 3), Look.cap, 5) } else { fill(r, color!, 5) }
        let t = Look.str(k, size, Look.ink, bold: true), tz = t.size(); t.draw(at: NSPoint(x: x + (z.width - tz.width) / 2, y: y + (z.height - tz.height) / 2 - (color == nil ? 1.5 : 0))); return z
    }
    func hintSize(_ h: Hint, _ size: CGFloat) -> NSSize {
        let caps = h.keys.split(separator: " ").map { capSize(String($0), size) }, t = Look.str(h.text, size + 1).size()
        return NSSize(width: caps.reduce(0) { $0 + $1.width + 4 } + 5 + ceil(t.width), height: caps.first?.height ?? ceil(t.height))
    }
    @discardableResult func hint(_ h: Hint, _ x: CGFloat, _ y: CGFloat, _ size: CGFloat, width: CGFloat = 10_000) -> NSSize {
        var at = x; let z = hintSize(h, size); for k in h.keys.split(separator: " ") { at += cap(String(k), at, y, size, h.color).width + 4 }
        let t = Look.str(h.text, size + 1, clip: true); write(t, at + 5, y + (z.height - t.size().height) / 2, width: max(20, width - (at + 5 - x)), height: t.size().height + 1)
        if let f = h.run { tap(NSRect(x: x - 4, y: y - 4, width: min(width, z.width) + 8, height: z.height + 8), h.text + ", " + h.keys, f) }
        if let f = h.first, let k = h.keys.split(separator: " ").first { tap(NSRect(x: x - 2, y: y - 4, width: capSize(String(k), size).width + 4, height: z.height + 8), "Back, " + k, f) }
        return z
    }
    /// Lays hints out in centred rows (or one left-aligned run) and returns the height used. Pass draw: false to only measure.
    @discardableResult func hints(_ l: [Hint], _ size: CGFloat, x: CGFloat, y: CGFloat, width: CGFloat, gap: CGFloat, center: Bool, draw: Bool = true) -> CGFloat {
        var rows: [[(Hint, CGFloat)]] = [[]], used: CGFloat = 0
        for h in l { let w = hintSize(h, size).width; if used + w > width && !rows[rows.count - 1].isEmpty { rows.append([]); used = 0 }; rows[rows.count - 1].append((h, w)); used += w + gap }
        let rowH = capSize("X", size).height + 9; var yy = y
        for r in rows { if draw { var xx = center ? x + (width - r.reduce(-gap) { $0 + $1.1 + gap }) / 2 : x; for (h, w) in r { hint(h, xx, yy, size); xx += w + gap } }; yy += rowH }
        return CGFloat(rows.count) * rowH - 9
    }
    /// The button that says whether a photo is selected.
    func pill(_ p: Photo, _ r: NSRect, _ f: @escaping () -> Void) {
        let on = p.mark == .selected, bad = p.mark == .discarded, c = on ? Look.good : bad ? Look.bad : Look.dim
        if on || bad { fill(r, c, 8) } else { fill(r, Look.raised, 8); frame(r, c, 2, 8) }
        let t = Look.str(on ? "✓  Selected" : bad ? "✕  Discarded" : "Not selected", 16, on || bad ? Look.ink : Look.text, bold: true); write(t, r.minX, r.minY + (r.height - t.size().height) / 2, width: r.width, center: true); tap(r, on ? "Selected" : bad ? "Discarded" : "Not selected", f)
    }
}

func detail(_ p: Photo?, _ gap: String, date: Bool = true) -> String {
    guard let p = p else { return "" }; var l = [(date ? WallClock.shown : WallClock.time).string(from: p.date)]; guard let m = p.meta else { return l[0] }
    func short(_ v: Double) -> String { v == v.rounded() ? String(Int(v)) : String(format: "%.1f", v) }
    if m.exposure > 0 { l.append((m.exposure < 0.4 ? "1/\(Int((1 / m.exposure).rounded()))" : short(m.exposure)) + " s" + (m.fNumber > 0 ? "   f/" + short(m.fNumber) : "")) }
    if m.iso > 0 { l.append("ISO \(m.iso)") }; return l.joined(separator: gap)
}
