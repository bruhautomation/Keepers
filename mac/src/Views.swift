// The drawn parts that show photos: the photo itself, the side strip and the thumbnail grid.
import AppKit

func drawImage(_ i: CGImage, _ r: NSRect) {
    guard let c = NSGraphicsContext.current?.cgContext else { return }
    c.saveGState(); c.interpolationQuality = .high; c.translateBy(x: r.minX, y: r.maxY); c.scaleBy(x: 1, y: -1); c.draw(i, in: CGRect(x: 0, y: 0, width: r.width, height: r.height)); c.restoreGState()
}

extension Canvas {
    func thumb(_ cell: NSRect, _ p: Photo, current: Bool, faded: Bool, marked: Bool, tag: String?) {
        let i = p.thumb, ar = i.map { CGFloat($0.width) / CGFloat($0.height) } ?? p.meta.map { CGFloat($0.ow) / CGFloat($0.oh) } ?? 1.5
        let w = min(cell.width, cell.height * ar), h = w / ar, r = NSRect(x: (cell.midX - w / 2).rounded(), y: (cell.midY - h / 2).rounded(), width: w.rounded(), height: h.rounded())
        if let i = i { drawImage(i, r) } else { fill(r, Look.panel); if p.failed { write(Look.str("Can't open", 12, Look.dim), r.minX + 8, r.minY + 8) } }
        if faded { fill(r, Look.shade) }; if marked { fill(r, Look.blueTint) }
        if p.mark == .selected { frame(r, Look.good, 3); frame(r.insetBy(dx: 3, dy: 3), Look.back, 1) }      // the dark line keeps the frame visible on white photos
        if p.mark != .none {
            let sel = p.mark == .selected, c = NSPoint(x: r.maxX - 16, y: r.minY + 16); Look.back.setFill(); NSBezierPath(ovalIn: NSRect(x: c.x - 12.5, y: c.y - 12.5, width: 25, height: 25)).fill(); (sel ? Look.good : Look.bad).setFill(); NSBezierPath(ovalIn: NSRect(x: c.x - 11, y: c.y - 11, width: 22, height: 22)).fill()
            let b = NSBezierPath(); b.lineWidth = 2; b.lineCapStyle = .round
            if sel { b.move(to: NSPoint(x: c.x - 4, y: c.y)); b.line(to: NSPoint(x: c.x - 1, y: c.y + 3)); b.line(to: NSPoint(x: c.x + 4, y: c.y - 3)) } else { b.move(to: NSPoint(x: c.x - 3, y: c.y - 3)); b.line(to: NSPoint(x: c.x + 3, y: c.y + 3)); b.move(to: NSPoint(x: c.x - 3, y: c.y + 3)); b.line(to: NSPoint(x: c.x + 3, y: c.y - 3)) }
            Look.back.setStroke(); b.stroke()
        }
        if let f = tag ?? (p.score > 0 ? String(repeating: "★", count: p.score) : nil) {
            let t = Look.str(f, 14, tag != nil ? Look.text : Look.star, bold: true), z = t.size(); fill(NSRect(x: r.minX, y: r.maxY - z.height - 6, width: min(r.width, z.width + 12), height: z.height + 6), Look.plate); t.draw(at: NSPoint(x: r.minX + 6, y: r.maxY - z.height - 3))
        }
        if marked { frame(r, Look.blue, 4); frame(r.insetBy(dx: 4, dy: 4), Look.back, 1) }; if current { frame(r.insetBy(dx: -5, dy: -5), Look.text, 2.5) }
    }
}

/// Zoom position. Both photos of a comparison share one, so they always show the same spot.
final class Lens { var zoomed = false, at = NSPoint(x: 0.5, y: 0.5), under = NSPoint.zero }

final class PhotoView: Canvas {
    var photo: Photo?, bigFor: Photo?, img: CGImage?, big: CGImage?, sideInset: CGFloat = 0, pad: CGFloat = 7, lens = Lens()
    var zoomChanged: (() -> Void)?, moved: (() -> Void)?, pressed: (() -> Void)?, wheel: ((Int) -> Void)?
    private var drag = false, dragged = false, last = NSPoint.zero
    var scale: CGFloat { window?.backingScaleFactor ?? 2 }
    var pxW: Int { Int(max(200, (bounds.width - 2 * (sideInset + pad)) * scale)) }
    var pxH: Int { Int(max(200, (bounds.height - 2 * pad) * scale)) }

    private func place() -> NSRect {
        let d = scale, m = photo?.meta, ow = CGFloat(m?.ow ?? img!.width), oh = CGFloat(m?.oh ?? img!.height), W = bounds.width, H = bounds.height
        if !lens.zoomed { let k = min(1, min(CGFloat(pxW) / ow, CGFloat(pxH) / oh)), w = (ow * k).rounded(), h = (oh * k).rounded(); return NSRect(x: floor((W * d - w) / 2) / d, y: floor((H * d - h) / 2) / d, width: w / d, height: h / d) }
        let zw = ow / d, zh = oh / d; var x = lens.under.x - lens.at.x * zw, y = lens.under.y - lens.at.y * zh
        x = zw <= W ? (W - zw) / 2 : min(0, max(W - zw, x)); y = zh <= H ? (H - zh) / 2 : min(0, max(H - zh, y))
        return NSRect(x: (x * d).rounded() / d, y: (y * d).rounded() / d, width: zw, height: zh)
    }
    override func paint() {
        fill(bounds, Look.back); guard let p = photo else { return }
        if let i = img {
            let r = place(); drawImage(lens.zoomed ? big ?? i : i, r); if p.mark == .none { return }
            frame(lens.zoomed ? bounds : r.insetBy(dx: -5, dy: -5), p.mark == .selected ? Look.good : Look.bad, 5)    // says at a glance whether this photo is in
        } else if p.failed { write(Look.str("This photo couldn't be opened", 18, Look.dim), 0, bounds.midY, width: bounds.width, center: true) }
    }
    func toggleZoom(_ p: NSPoint?) {
        guard photo != nil, img != nil else { return }
        if !lens.zoomed { let r = place(); lens.under = p ?? NSPoint(x: bounds.midX, y: bounds.midY); lens.at = NSPoint(x: max(0, min(1, (lens.under.x - r.minX) / r.width)), y: max(0, min(1, (lens.under.y - r.minY) / r.height))) }
        lens.zoomed.toggle(); zoomChanged?()
    }
    override func mouseDown(with e: NSEvent) { pressed?(); drag = true; dragged = false; last = convert(e.locationInWindow, from: nil) }
    override func mouseDragged(with e: NSEvent) {
        guard drag else { return }; let p = convert(e.locationInWindow, from: nil); if !dragged && hypot(p.x - last.x, p.y - last.y) < 4 { return }; dragged = true
        if lens.zoomed, photo != nil, img != nil { let r = place(); lens.under = p; lens.at = NSPoint(x: (last.x - r.minX) / r.width, y: (last.y - r.minY) / r.height); moved?() }
        last = p
    }
    override func mouseUp(with e: NSEvent) { if drag && !dragged { toggleZoom(convert(e.locationInWindow, from: nil)) }; drag = false }
    /// Zoomed in, two fingers on the trackpad move around the photo. Otherwise scrolling flips through photos.
    override func scrollWheel(with e: NSEvent) {
        if lens.zoomed, photo != nil, img != nil { let r = place(); lens.at = NSPoint(x: -r.minX / r.width, y: -r.minY / r.height); lens.under = NSPoint(x: e.scrollingDeltaX, y: e.scrollingDeltaY); moved?() } else { super.scrollWheel(with: e) }
    }
}

/// Thumbnails down the right-hand margin, with the current photo in the middle.
final class Strip: Canvas {
    var items: [Photo] = [], index = 0, picked: ((Int) -> Void)?
    private var cellH: CGFloat { (bounds.width * 0.68).rounded() + 10 }
    override func paint() {
        if items.isEmpty { return }; let h = cellH, mid = ((bounds.height - h) / 2).rounded(), n = Int(bounds.height / h / 2) + 1
        for i in max(0, index - n)...max(0, min(items.count - 1, index + n)) { let r = NSRect(x: 6, y: mid + CGFloat(i - index) * h + 5, width: bounds.width - 12, height: h - 10); thumb(r, items[i], current: i == index, faded: false, marked: false, tag: nil); tap(r, items[i].name) { [weak self] in self?.picked?(i) } }
    }
}

final class GridView: Canvas {
    var items: [Photo] = [], index = 0, spared: Set<Photo>?, marked: Set<Photo> = [], tagFor: ((Photo) -> String?)?
    var clicked: ((Int, Bool, Bool, Bool) -> Void)?, draggedTo: ((Int, Int) -> Void)?, wheeled: ((Int) -> Void)?    // clicked: index, Command, Shift, double-click
    private var top = 0, from = -1, to = 0, wheel: CGFloat = 0
    var cols: Int { max(2, Int(bounds.width / 290)) }
    private var cellW: CGFloat { bounds.width / CGFloat(cols) }
    private var cellH: CGFloat { cellW * 0.68 + 6 }
    private var rows: Int { max(1, Int(bounds.height / cellH)) }
    var pageSize: Int { rows * cols }
    override func paint() {
        fill(bounds, Look.back); if items.isEmpty { return }
        let row = index / cols, last = (items.count - 1) / cols; if row < top { top = row }; if row >= top + rows { top = row - rows + 1 }; top = max(0, min(top, max(0, last - rows + 1)))
        for i in (top * cols)..<min(items.count, (top + rows + 1) * cols) {
            let sp = spared?.contains(items[i]) ?? false
            thumb(NSRect(x: CGFloat(i % cols) * cellW + 9, y: CGFloat(i / cols - top) * cellH + 9, width: cellW - 18, height: cellH - 18), items[i], current: i == index, faded: sp, marked: marked.contains(items[i]), tag: sp ? "Keeping this one" : tagFor?(items[i]))
        }
    }
    private func at(_ e: NSEvent) -> Int { let p = convert(e.locationInWindow, from: nil); return (top + Int(floor(max(0, p.y) / cellH))) * cols + max(0, min(cols - 1, Int(p.x / cellW))) }
    override func mouseDown(with e: NSEvent) {
        let i = at(e); guard items.indices.contains(i) else { return }; let m = e.modifierFlags, cmd = m.contains(.command), sh = m.contains(.shift)
        if !cmd && !sh && e.clickCount == 1 { from = i; to = i }; clicked?(i, cmd, sh, e.clickCount == 2)
    }
    override func mouseDragged(with e: NSEvent) { if from < 0 || items.isEmpty { return }; let i = max(0, min(items.count - 1, at(e))); if i != to { to = i; draggedTo?(from, i) } }
    override func mouseUp(with e: NSEvent) { from = -1 }
    override func scrollWheel(with e: NSEvent) {
        if items.isEmpty { return }; wheel += e.hasPreciseScrollingDeltas ? e.scrollingDeltaY / 60 : e.scrollingDeltaY > 0 ? 1 : e.scrollingDeltaY < 0 ? -1 : 0; let n = Int(wheel); if n == 0 { return }; wheel -= CGFloat(n)
        wheeled?(max(0, min(items.count - 1, index - n * cols)))
    }
}
