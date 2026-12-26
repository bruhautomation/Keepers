// The main window: keyboard handling and layout. Follows src/Window.cs closely, so behaviour stays the same on both systems.
import AppKit

final class Settings {
    static var file = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Keepers/settings.txt")
    static var recent: [String] = [], advance = false, order = Order.oldest
    static func load() {
        recent = []; for l in ((try? String(contentsOf: file, encoding: .utf8)) ?? "").split(separator: "\n").map(String.init) {
            if l == "advance" { advance = true } else if l.hasPrefix("sort "), let n = Int(l.dropFirst(5)) { order = Order(rawValue: n) ?? .oldest } else if l.hasPrefix("folder ") { recent.append(String(l.dropFirst(7))) }
        }
    }
    static func save() {
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? ((advance ? ["advance"] : []) + ["sort \(order.rawValue)"] + recent.map { "folder " + $0 }).joined(separator: "\n").write(to: file, atomically: true, encoding: .utf8)
    }
    static func add(_ f: String) { recent.removeAll { $0 == f }; recent.insert(f, at: 0); recent = Array(recent.prefix(6)); save() }
}

/// A canvas whose drawing is supplied from outside.
final class Panel: Canvas { var draw: ((Panel) -> Void)?; var tapped: (() -> Void)?; override func paint() { draw?(self) }
    override func mouseDown(with e: NSEvent) { if !hit(e) { tapped?() } } }
/// Messages float over everything and let clicks through.
final class ToastView: Canvas {
    var text = ""
    override func hitTest(_ p: NSPoint) -> NSView? { nil }
    override func paint() { fill(bounds, Look.raised, 9); frame(bounds, Look.dim, 1, 9); write(Look.str(text, 16), 22, 12, width: bounds.width - 44, center: true) }
}

final class Root: NSView {
    weak var main: Main?; private var wheel: CGFloat = 0
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func draw(_ r: NSRect) { Look.back.setFill(); r.fill() }
    override func keyDown(with e: NSEvent) { if let k = Main.key(e), !e.modifierFlags.contains(.command), !e.modifierFlags.contains(.control) { main?.press(k, shift: e.modifierFlags.contains(.shift), repeated: e.isARepeat) } }
    override func scrollWheel(with e: NSEvent) {
        if !e.momentumPhase.isEmpty { return }; if e.phase == .began { wheel = 0 }
        wheel += e.hasPreciseScrollingDeltas ? e.scrollingDeltaY / 50 : e.scrollingDeltaY > 0 ? 1 : e.scrollingDeltaY < 0 ? -1 : 0; let n = Int(wheel); if n != 0 { wheel -= CGFloat(n); main?.scroll(-n) }
    }
    override func setFrameSize(_ s: NSSize) { super.setFrameSize(s); main?.arrange() }
    override func viewDidChangeBackingProperties() { main?.arrange() }
    override func draggingEntered(_ s: NSDraggingInfo) -> NSDragOperation { .link }
    override func performDragOperation(_ s: NSDraggingInfo) -> Bool {
        guard let u = (s.draggingPasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL])?.first else { return false }; main?.open(u.path); return true
    }
}

final class Main: NSObject, NSWindowDelegate {
    static let viewNames = ["All", "Selected", "Not selected", "Discarded"], viewKeys = ["A", "S", "N", "R"], orderNames = ["Oldest first", "Newest first", "Best score first", "By file name"]
    let window: NSWindow, root = Root(), loader = Loader()
    var lib: Library?, scan: Scanner?, view = Show.all, minScore = 0, index = -1, list: [Photo] = []
    let pic = PhotoView(), leftPic = PhotoView(), rightPic = PhotoView(), grid = GridView(), strip = Strip()
    let info = Panel(), foot = Panel(), head = Panel(), leftHead = Panel(), rightHead = Panel(), bar = Panel(), empty = Panel(), cover = Panel(), toastView = ToastView()
    enum Cover { case none, start, help, ask }
    private(set) var covering = Cover.start, gridOn = false, cullOn = false, pairOn = false; private var under = Cover.none
    private(set) var barHints: [Hint] = []
    private var leftActive = false, chrome = true, lastDir = 1, sortedAt = 0, saved = false, dirty = false, ticks = 0, level = Judge.standard, anchor = 0, spared: Set<Photo> = []
    private var lastText = "", lastColor = Look.text, startNote = "", toastEnd = Date.distantPast, askTitle = "", askBody = "", askKeys: [Hint] = [], askThen: (() -> Void)?, leaving = false, toldDiscard = false, timer: Timer?
    var forceClose = false
    var toastMessage: String? { toastView.isHidden ? nil : toastView.text }
    var cur: Photo? { list.indices.contains(index) ? list[index] : nil }
    var leftPhoto: Photo? { pairOn && index > 0 && index < list.count ? list[index - 1] : nil }
    /// The photo that Space, X and the scores act on.
    var target: Photo? { leftActive ? leftPhoto ?? cur : cur }

    static let codes: [UInt16: String] = [123: "left", 124: "right", 125: "down", 126: "up", 116: "pgup", 121: "pgdn", 115: "home", 119: "end", 49: "space", 36: "enter", 76: "enter", 53: "esc", 48: "tab", 51: "back", 117: "del", 122: "f1", 114: "f1",
        29: "0", 18: "1", 19: "2", 20: "3", 21: "4", 23: "5", 82: "0", 83: "1", 84: "2", 85: "3", 86: "4", 87: "5", 88: "6", 89: "7", 91: "8", 92: "9", 69: "+", 78: "-", 24: "+", 27: "-"]
    static func key(_ e: NSEvent) -> String? { codes[e.keyCode] ?? e.charactersIgnoringModifiers?.lowercased() }

    init(frame: NSRect) {
        window = NSWindow(contentRect: frame, styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false); super.init()
        window.title = "Keepers"; window.backgroundColor = Look.back; window.titlebarAppearsTransparent = true; window.appearance = NSAppearance(named: .darkAqua); window.collectionBehavior = [.fullScreenPrimary]; window.isReleasedWhenClosed = false; window.minSize = NSSize(width: 900, height: 600); window.delegate = self; window.tabbingMode = .disallowed
        root.main = self; root.registerForDraggedTypes([.fileURL]); window.contentView = root; let lens = Lens(); leftPic.lens = lens; rightPic.lens = lens
        for v in [pic, info, foot, strip, head, grid, leftHead, leftPic, rightHead, rightPic, empty, bar, cover, toastView] as [NSView] { root.addSubview(v) }
        toastView.isHidden = true
        info.draw = { [unowned self] in drawInfo($0) }; foot.draw = { [unowned self] in drawFoot($0) }; head.draw = { [unowned self] in drawHead($0) }; bar.draw = { [unowned self] c in c.fill(c.bounds, Look.panel); c.fill(NSRect(x: 0, y: 0, width: c.bounds.width, height: 1), Look.line); c.hints(barHints, barSize, x: 8, y: 10, width: c.bounds.width - 16, gap: barSize * 1.6, center: true) }
        leftHead.draw = { [unowned self] in drawPane($0, true) }; rightHead.draw = { [unowned self] in drawPane($0, false) }; leftHead.tapped = { [unowned self] in side(true) }; rightHead.tapped = { [unowned self] in side(false) }
        empty.draw = { [unowned self] c in c.write(Look.str(emptyText, 19, Look.dim), 0, 0, width: c.bounds.width) }; cover.draw = { [unowned self] in drawCover($0) }; cover.tapped = { [unowned self] in if covering == .help { uncover() } }
        leftPic.pressed = { [unowned self] in side(true) }; rightPic.pressed = { [unowned self] in side(false) }
        for v in [pic, leftPic, rightPic] { v.zoomChanged = { [unowned self] in showPicture(); showInfo(); showKeys() }; v.moved = { [unowned self] in for x in [pic, leftPic, rightPic] { x.needsDisplay = true } } }
        strip.picked = { [unowned self] i in go(i, i < index ? -1 : 1) }
        grid.wheeled = { [unowned self] i in if cullOn { setGridIndex(i) } else { go(i, i < index ? -1 : 1) } }; grid.clicked = { [unowned self] in gridClick($0, $1, $2, $3) }; grid.draggedTo = { [unowned self] a, b in if !cullOn { markRange(a, b); setGridIndex(b) } }
        loader.ready = { [weak self] p in DispatchQueue.main.async { if let s = self, p == s.cur || p == s.leftPhoto { s.showPicture() } } }
        timer = Timer(timeInterval: 0.06, repeats: true) { [weak self] _ in self?.tick() }; RunLoop.main.add(timer!, forMode: .common)
        arrange(); window.makeFirstResponder(root)
    }

    // ---- layout ----

    private var barSize: CGFloat { root.bounds.width >= 2300 ? 18 : root.bounds.width >= 1900 ? 16 : 14 }
    /// The side panels use the margins that a 3:2 photo leaves on a wide screen, so they cost it no size.
    func arrange() {
        let W = root.bounds.width, H = root.bounds.height; if W < 100 { return }
        let bh = chrome && !barHints.isEmpty ? bar.hints(barHints, barSize, x: 8, y: 0, width: W - 16, gap: barSize * 1.6, center: true, draw: false) + 20 : 0, h = H - bh
        let s = max(214, min(280, (W - (H - 76) * 1.5) / 2)), left = chrome ? s : 0
        bar.frame = NSRect(x: 0, y: h, width: W, height: bh); pic.frame = NSRect(x: 0, y: 0, width: W, height: h); info.frame = NSRect(x: 12, y: 14, width: s - 26, height: max(0, h - 110)); foot.frame = NSRect(x: 18, y: h - 92, width: s - 32, height: 82); strip.frame = NSRect(x: W - s + 28, y: 0, width: s - 40, height: h)
        head.frame = NSRect(x: left + 14, y: 12, width: W - left - 30, height: 62); grid.frame = NSRect(x: left + 6, y: 76, width: W - left - 16, height: h - 78); let half = (W - 2) / 2
        leftHead.frame = NSRect(x: 0, y: 0, width: half, height: 58); rightHead.frame = NSRect(x: half + 2, y: 0, width: half, height: 58); leftPic.frame = NSRect(x: 0, y: 58, width: half, height: h - 58); rightPic.frame = NSRect(x: half + 2, y: 58, width: half, height: h - 58)
        cover.frame = root.bounds; placeEmpty(); placeToast(); pic.sideInset = left; for v in [pic, leftPic, rightPic] { v.pad = chrome ? 7 : 0; v.needsDisplay = true }
        refocus(); for v in root.subviews { v.needsDisplay = true }
    }
    private func placeEmpty() { let z = Look.str(emptyText, 19).size(); empty.isHidden = emptyText.isEmpty || lib == nil; empty.frame = NSRect(x: (root.bounds.width - z.width) / 2, y: pic.frame.midY - z.height / 2, width: ceil(z.width) + 4, height: ceil(z.height) + 4); empty.needsDisplay = true }
    private func placeToast() {
        let b = Look.str(toastView.text, 16).boundingRect(with: NSSize(width: max(300, min(820, root.bounds.width - 2 * info.frame.width - 100)), height: 400), options: [.usesLineFragmentOrigin]).size, w = ceil(b.width) + 48, h = ceil(b.height) + 26
        toastView.frame = NSRect(x: (root.bounds.width - w) / 2, y: pic.frame.maxY - h - 28, width: w, height: h); toastView.needsDisplay = true
    }
    private func refocus() { if lib == nil { return }; let v = pairOn ? rightPic : pic; loader.focus(list, index, lastDir, v.pxW, v.pxH) }

    // ---- start screen, help and questions ----

    private func uncover() { covering = under; under = .none; toastView.isHidden = true; showInfo(); cover.needsDisplay = true }
    private func over(_ c: Cover) { under = covering == .start ? .start : .none; covering = c; toastView.isHidden = true; showInfo(); cover.needsDisplay = true }
    static let help: [[(String, String)]] = [
        [("Choosing", ""), ("Space", "Select, or unselect if it's already selected"), ("→", "Next photo"), ("←", "Previous photo"), ("X", "Discard"), ("Delete", "Undo, as often as you like"), ("⇧⌘Z", "Redo"), ("1–5", "Score (0 clears it)"), ("M", "Move on after scoring: on / off"), ("F", "Finish: move selected photos to the Selected folder")],
        [("Showing", ""), ("Tab", "Flip between Selected and Not selected"), ("S", "Only selected"), ("N", "Only not selected"), ("A", "All photos except discarded"), ("R", "Discarded photos"), ("T", "Sort: oldest, newest, best score, name"), ("⇧1–5", "Only that score and up (⇧0: every score)"), ("B", "Find blurry and bad photos"), ("E", "Show the Selected folder in Finder")],
        [("Looking", ""), ("C", "Compare two photos side by side"), ("↑ ↓", "In compare: switch between left and right"), ("Z", "Zoom to 100%, or click (drag to move)"), ("Home End", "First / last photo"), ("PgUp PgDn", "Jump ten photos"), ("H", "Hide everything but the photo"), ("⌃⌘F", "Full screen: on / off"), ("O", "Open another folder"), ("Esc", "Go back, up to the start screen (Q quits there)")],
        [("Many at once", ""), ("G", "Thumbnail grid"), ("⇧arrows", "Highlight a run of photos"), ("⌘click", "Highlight one more"), ("⇧click", "Highlight up to here"), ("Drag", "Highlight everything you drag across"), ("⌘A", "Highlight all"), ("Space", "Select them all (or unselect them)"), ("U", "Mark them all not selected"), ("X", "Discard them all")]]
    private func drawCover(_ c: Panel) {
        let W = c.bounds.width, H = c.bounds.height
        switch covering {
        case .none: break
        case .start:
            c.fill(c.bounds, Look.back); let w = min(640, W - 80), x = (W - w) / 2; var y = max(40, H / 2 - 210)
            c.write(Look.str("Keepers", 46, bold: true), x, y); y += 60; y += c.write(Look.str("Flip through a folder and select the good photos. When you finish, they move into a Selected folder inside it. Nothing is ever deleted.", 17, Look.dim), x, y, width: w).height + 28
            y += c.hint(Hint(keys: "O", text: "Open a folder", color: Look.good, run: { [unowned self] in browse() }), x, y, 20).height + 10
            y += c.write(Look.str("Or drop a folder anywhere on this screen.", 15, Look.dim), x, y).height + 24; if !startNote.isEmpty { y += c.write(Look.str(startNote, 15, Look.bad), x, y, width: w).height + 16 }
            for (i, r) in Settings.recent.enumerated() { y += c.hint(Hint(keys: "\(i + 1)", text: (r as NSString).abbreviatingWithTildeInPath, run: { [unowned self] in open(r) }), x, y, 15, width: w).height + 9 }
            var k: [Hint] = []; if lib != nil { k.append(h("Esc", "Back to your photos", "esc")) }; k.append(h("F1", "All shortcuts", "f1")); k.append(h("Q", "Quit", "q")); c.hints(k, 14, x: x, y: y + 18, width: w, gap: 26, center: false)
        case .help:
            c.fill(c.bounds, Look.cover); let wide = W >= 1900, colW: CGFloat = 450, cols = wide ? 4 : 2, needW = CGFloat(cols) * colW, needH: CGFloat = wide ? 450 : 860, k = min(1, min((W - 40) / needW, (H - 40) / needH))
            NSGraphicsContext.saveGraphicsState(); let t = NSAffineTransform(); t.translateX(by: (W - needW * k) / 2, yBy: (H - needH * k) / 2); t.scale(by: k); t.concat()      // shrinks to fit a small window instead of being cut off
            for (i, col) in Main.help.enumerated() {
                let x = CGFloat(i % cols) * colW + 16; var y = CGFloat(i / cols) * 425 + 4
                for (j, l) in col.enumerated() { if j == 0 { c.write(Look.str(l.0, 21, bold: true), x, y); y += 40; continue }; var xx = x; for kk in l.0.split(separator: " ") { xx += c.cap(String(kk), xx, y, 14).width + 4 }; let z = c.write(Look.str(l.1, 15), x + 128, y + 3, width: colW - 160); y += max(37, z.height + 15) }
            }
            c.write(Look.str("Press any key to close", 15, Look.dim), 0, needH - 14, width: needW, center: true); NSGraphicsContext.restoreGraphicsState()
        case .ask:
            c.fill(c.bounds, Look.cover); let w = min(660, W - 80), x = (W - w) / 2; var y = H / 2 - 90; y += c.write(Look.str(askTitle, 25, bold: true), x, y, width: w).height + 10; y += c.write(Look.str(askBody, 16, Look.dim), x, y, width: w).height + 22; c.hints(askKeys, 16, x: x, y: y, width: w, gap: 26, center: false)
        }
    }
    func showStart() { startNote = ""; covering = .start; under = .none; toastView.isHidden = true; showInfo(); cover.needsDisplay = true }

    // ---- opening ----

    func browse() {
        let p = NSOpenPanel(); p.canChooseDirectories = true; p.canChooseFiles = false; p.prompt = "Open"; p.message = "Choose a folder of photos"; if let r = Settings.recent.first { p.directoryURL = URL(fileURLWithPath: (r as NSString).deletingLastPathComponent) }
        p.beginSheetModal(for: window) { [unowned self] r in if r == .OK, let u = p.url { open(u.path) } }
    }
    func open(_ path: String) { unmoved("open another folder") { [unowned self] in openNow(path) } }
    private func openNow(_ given: String) {
        var path = URL(fileURLWithPath: given).standardizedFileURL.path, at: String?, isDir: ObjCBool = false; guard FileManager.default.fileExists(atPath: path, isDirectory: &isDir) else { say("That folder isn't there any more: " + path); return }
        if !isDir.boolValue { at = (path as NSString).lastPathComponent; path = (path as NSString).deletingLastPathComponent }
        // Opening a "Selected" folder made here: open its parent on the Selected view, so taking photos out and undo still work.
        var v = Show.all; let up = (path as NSString).deletingLastPathComponent; if (path as NSString).lastPathComponent.lowercased() == Library.selectedName.lowercased(), Library.hasState(up) { path = up; v = .selected }
        do {
            let l = try Library(path, Settings.order); if l.photos.isEmpty { say("No photos directly in " + (path as NSString).abbreviatingWithTildeInPath + ". Keepers doesn't look inside subfolders, so open the one with your photos."); return }
            closeLib(); lib = l; view = v; minScore = 0; saved = false; sortedAt = 0; Settings.add(l.folder); cullOn = false; gridOn = false; pairOn = false; leftActive = false; covering = .none; under = .none; lastText = ""; startNote = ""; at = at ?? l.lastPhoto
            list = l.inView(view, 0); if list.isEmpty { view = .all; list = l.inView(view, 0) }; index = list.isEmpty ? -1 : max(0, list.firstIndex { $0.name.lowercased() == at?.lowercased() } ?? 0)
            show(1); let s = Scanner(l.photos, from: cur?.place ?? 0); s.updated = { [weak self] in DispatchQueue.main.async { self?.dirty = true } }; scan = s; s.start()
        } catch { say("Couldn't open that folder. " + error.localizedDescription) }
    }
    func closeLib() { guard let l = lib else { return }; scan?.stop(); scan = nil; if let c = cur { l.lastPhoto = c.name }; l.save(); lib = nil; list = []; index = -1; grid.marked = []; grid.items = []; for v in [pic, leftPic, rightPic] { v.photo = nil; v.img = nil; v.big = nil; v.lens.zoomed = false }; loader.focus([], -1, 1, pic.pxW, pic.pxH) }
    private func say(_ s: String) { if covering == .start { startNote = s; cover.needsDisplay = true } else { toast(s, 5) } }
    func toast(_ s: String, _ secs: Double) { toastView.text = s; toastView.isHidden = false; toastEnd = Date().addingTimeInterval(secs); placeToast(); NSAccessibility.post(element: window, notification: .announcementRequested, userInfo: [.announcement: s, .priority: NSAccessibilityPriorityLevel.medium.rawValue]) }

    // ---- moving around ----

    func scroll(_ n: Int) { if lib != nil && covering == .none { go(index + n, n < 0 ? -1 : 1) } }
    func go(_ to: Int, _ dir: Int) {
        guard let l = lib, !list.isEmpty else { return }; var i = to; let first = pairOn ? min(1, list.count - 1) : 0; leftActive = false
        if i >= list.count { i = list.count - 1; if index == i { let n = l.count(.selected); toast(view != .selected && n > 0 ? "That's the last photo. S shows the \(n) you selected, F finishes." : "That's the last photo.", 3.5) } }
        if i < first { i = first; if index == i { toast("That's the first photo.", 1.5) } }
        index = i; show(dir)
    }
    private func show(_ dir: Int) {
        lastDir = dir; if index >= list.count { index = list.count - 1 }; if index < 0 && !list.isEmpty { index = 0 }; if pairOn && list.count < 2 { setPair(false); return }; if pairOn && index == 0 { index = 1; leftActive = true }
        if !cullOn { grid.items = list; grid.index = max(0, index); grid.marked.formIntersection(list) }; strip.items = list; strip.index = max(0, index); showInfo(); showKeys(); refocus(); showPicture(); strip.needsDisplay = true; grid.needsDisplay = true; head.needsDisplay = true
    }
    private func rebuild(_ keep: Photo?) { let old = index; list = lib!.inView(view, minScore); index = keep.flatMap { list.firstIndex(of: $0) } ?? min(old, list.count - 1); show(lastDir) }
    /// Refills the list and stays at this photo, or at the next one along if it is no longer shown.
    private func settle(_ at: Photo?) { list = lib!.inView(view, minScore); index = at.map { a in list.firstIndex { $0.place >= a.place } ?? list.count - 1 } ?? 0; show(1) }
    private func setView(_ v: Show) { if v == view { return }; let at = cur; view = v; grid.marked = []; leftActive = false; settle(at) }
    private func setSort(_ o: Order) { Settings.order = o; Settings.save(); lib!.sort(o); grid.marked = []; list = lib!.inView(view, minScore); index = 0; leftActive = false; show(1); toast("Sorted: " + Main.orderNames[o.rawValue].lowercased(), 1.6) }

    private func showPicture() { if pairOn { put(leftPic, leftPhoto); put(rightPic, cur) } else { put(pic, cur) } }
    private func put(_ v: PhotoView, _ p: Photo?) {
        if v.photo != p || !v.lens.zoomed { v.big = nil }; v.photo = p; v.img = p.flatMap { loader.get($0) ?? $0.thumb }; v.needsDisplay = true
        guard let p = p, v.lens.zoomed, v.big == nil, v.bigFor != p else { return }; v.bigFor = p
        Loader.loadBig(p) { i in if v.bigFor == p { v.bigFor = nil }; if v.photo == p && v.lens.zoomed { v.big = i; v.needsDisplay = true } }
    }
    private var zoomed: Bool { pairOn ? rightPic.lens.zoomed : pic.lens.zoomed }
    private func showInfo() {
        let on = lib != nil, panels = on && chrome && !pairOn && (gridOn || !zoomed); cover.isHidden = covering == .none; info.isHidden = !panels; foot.isHidden = !panels; strip.isHidden = !panels || gridOn || cur == nil; bar.isHidden = !on || !chrome
        for v in [head, grid] as [NSView] { v.isHidden = !gridOn }; pic.isHidden = gridOn || pairOn; for v in [leftHead, rightHead, leftPic, rightPic] as [NSView] { v.isHidden = !pairOn }; placeEmpty(); for v in [info, foot, leftHead, rightHead] { v.needsDisplay = true }
    }
    private var emptyText: String {
        if cur != nil || cullOn || lib == nil { return "" }; if minScore > 0 { return "No photos here with that score.\n⇧0 shows every score." }
        switch view { case .selected: return "Nothing selected yet.\nPress N, then Space on the photos you like."; case .unselected: return "Nothing left here. Every photo is selected or discarded.\nPress S to see the selected ones."; case .discarded: return "Nothing discarded.\nPress A to go back."; case .all: return "Every photo here has been discarded.\nPress R to see them." }
    }
    private func drawInfo(_ c: Panel) {
        guard let l = lib else { return }; let w = c.bounds.width; var y: CGFloat = 0; c.write(Look.str((l.folder as NSString).lastPathComponent, 16, bold: true, clip: true), 6, y, width: w - 8, height: 22); y += 32
        let s = l.count(.selected), d = l.count(.discarded), all = l.photos.count - d, n = [all, s, all - s, d]
        for i in 0..<4 {
            let on = view.rawValue == i, col = i == 1 ? Look.good : i == 3 ? Look.bad : Look.text, r = NSRect(x: 0, y: y, width: w, height: 37); if on { c.fill(r, Look.raised, 7); c.frame(r, col, 2, 7) }
            let k = c.cap(Main.viewKeys[i], 7, y + 6, 14); c.write(Look.str(Main.viewNames[i], 15, on ? col : Look.text, bold: on), 7 + k.width + 9, y + 9); c.write(Look.str("\(n[i])", 15, on ? col : Look.dim, bold: on), 0, y + 9, width: w - 10, right: true); let key = Main.viewKeys[i].lowercased(); c.tap(r, "\(Main.viewNames[i]), \(n[i]) photos") { [unowned self] in press(key) }; y += 39
        }
        if cullOn { c.fill(NSRect(x: 0, y: 28, width: w, height: y - 28), Look.c(11, 11, 12, 0.6)); c.areas = []; return }     // the bad-photo finder has its own list
        y += 10; let k = c.cap("T", 7, y, 14); c.write(Look.str(Main.orderNames[l.order.rawValue], 15), 7 + k.width + 9, y + 3); c.tap(NSRect(x: 0, y: y - 4, width: w, height: 33), "Sort: " + Main.orderNames[l.order.rawValue]) { [unowned self] in press("t") }; y += 36
        if minScore > 0 { c.write(Look.str("Only \(minScore)★" + (minScore < 5 ? " and up" : ""), 15, Look.star), 8, y); y += 24 }
        guard let p = cur else { return }; y += 14; c.pill(p, NSRect(x: 0, y: y, width: w, height: 37)) { [unowned self] in pillClick() }; y += 50
        let a = c.write(Look.str("\(index + 1)", 32), 6, y); c.write(Look.str("of \(list.count)", 15, Look.dim), 6 + a.width + 9, y + 16); y += 44; c.write(Look.str(String(repeating: "★", count: p.score), 23, Look.star), 5, y); let sw = Look.str(String(repeating: "★", count: p.score), 23).size().width; c.write(Look.str(String(repeating: "★", count: 5 - p.score), 23, Look.faint), 5 + sw, y); let one = Look.str("★★★★★", 23).size().width / 5
        for n in 1...5 { c.tap(NSRect(x: 5 + CGFloat(n - 1) * one, y: y, width: one, height: 30), "Score \(n)") { [unowned self] in setScore(target?.score == n ? 0 : n) } }; y += 36
        c.write(Look.str(p.name, 15, bold: true, clip: true), 6, y, width: w - 8, height: 20); y += 22; y += c.write(Look.str(detail(p, "\n") + (p.hasRaw ? "\nIts RAW file stays in the folder" : ""), 14, Look.dim), 6, y, width: w - 8).height + 8; if let b = Judge.problem(p, Judge.standard) { c.write(Look.str(b == "Blurry" ? "Looks blurry" : b, 15, Look.bad), 6, y) }
    }
    private func drawFoot(_ c: Panel) {
        var s = NSAttributedString(); if let l = lib, let sc = scan { let n = l.pending; s = Look.str([n > 0 ? "\(n) to move when you finish" : "", sc.finished ? "" : "Checking for blur: \(sc.done) of \(sc.total)"].filter { !$0.isEmpty }.joined(separator: "\n"), 13, Look.dim) }
        let w = c.bounds.width, h = s.length == 0 ? 0 : s.size().height; c.write(s, 0, c.bounds.height - h); let t = Look.str(lastText, 16, lastColor), th = t.boundingRect(with: NSSize(width: w, height: 40), options: [.usesLineFragmentOrigin]).height; c.write(t, 0, max(0, c.bounds.height - h - ceil(th) - 7), width: w, height: 40)
    }
    private func drawPane(_ c: Panel, _ left: Bool) {
        let p = left ? leftPhoto : cur, on = left == leftActive, w = c.bounds.width; c.fill(c.bounds, on ? Look.raised : Look.back); c.fill(NSRect(x: 0, y: 58 - (on ? 3 : 1), width: w, height: on ? 3 : 1), on ? Look.text : Look.line); guard let p = p else { return }
        c.pill(p, NSRect(x: 12, y: 10, width: 140, height: 36)) { [unowned self] in side(left); pillClick() }; var x: CGFloat = 168
        x += c.hint(on ? Hint(keys: "Space", text: p.mark == .selected ? "Unselect" : "Select") { [unowned self] in toggle() } : Hint(keys: "↑", text: "Switch to this one") { [unowned self] in side(left) }, x, 15, 13).width + 16; x += c.write(Look.str(String(repeating: "★", count: p.score), 18, Look.star), x, 17).width + 12
        let s = NSMutableAttributedString(); if let b = Judge.problem(p, Judge.standard) { s.append(Look.str((b == "Blurry" ? "Looks blurry" : b) + "    ", 14, Look.bad, clip: true)) }
        let rest = detail(p, "    ", date: false) + "    \(p.name)    \(left ? index : index + 1) of \(list.count)"; s.append(Look.str(rest, 14, Look.dim, clip: true)); if w - x > 60 { c.write(s, x, 20, width: w - x - 12, right: true, height: 18) }
    }

    /// The bar along the bottom always lists what the keys do right now.
    private func h(_ keys: String, _ text: String, _ k: String, _ c: NSColor? = nil) -> Hint { Hint(keys: keys, text: text, color: c) { [unowned self] in press(k) } }
    private func showKeys() {
        guard let lib = lib else { return }; var l: [Hint] = []; let sel = target?.mark == .selected, undo = h("Delete", "Undo", "back"), x = view == .discarded ? "Put back" : view == .selected ? "Take out" : "Discard", xc: NSColor? = view == .all || view == .unselected ? Look.bad : nil, into = lib.photos.filter { $0.pending && $0.mark == .selected }.count, back = lib.pending - into
        let finish = h("F", into > 0 ? "Move \(into) to Selected" : back > 0 ? "Move \(back) back" : "Finish", "f"), dropX = view == .selected && !cullOn
        func flip(_ t: String) -> Hint { var h = Hint(keys: "← →", text: t) { [unowned self] in press("right") }; h.first = { [unowned self] in press("left") }; return h }
        if cullOn {
            let n = grid.items.filter { !spared.contains($0) }.count; if n > 0 && scan?.finished == true { l.append(h("Return", "Discard " + N(n), "enter", Look.bad)) }; if grid.items.indices.contains(grid.index) { l.append(h("Space", spared.contains(grid.items[grid.index]) ? "Discard it after all" : "Don't discard this", "space", Look.good)) }
            l += [h("–", "Find fewer", "-"), h("+", "Find more", "+"), h("Esc", "Cancel", "esc")]
        } else if gridOn && !grid.marked.isEmpty {
            let n = grid.marked.count, all = grid.marked.allSatisfy { $0.mark == .selected }; l.append(h("Space", (all ? "Unselect " : "Select ") + "\(n)", "space", Look.good)); if !all { l.append(h("U", "Mark \(n) not selected", "u")) }; l += [h("X", "\(x) \(n)", "x", xc), Hint(keys: "1–5", text: "Score \(n)"), undo, h("Esc", "Clear highlight", "esc")]
        } else if gridOn {
            l = [h("Space", sel ? "Unselect" : "Select, then next", "space", Look.good), h("X", x, "x", xc), undo, Hint(keys: "⇧ ← →", text: "or drag: highlight many"), Hint(keys: "⌘A", text: "Highlight all") { [unowned self] in highlightAll() }, h("Return", "Open", "enter"), h("Tab", "Selected / not", "tab"), finish, h("G", "Close grid", "g"), h("F1", "All keys", "f1")]
        } else if pairOn {
            let w = leftActive ? " left" : " right"; l = [flip("Flip pages"), h("↑ ↓", "Switch side", "up"), h("Space", (sel ? "Unselect" : "Select") + w, "space", Look.good), h("X", x + w, "x", xc), undo, Hint(keys: "1–5", text: "Score" + w), h("Z", zoomed ? "Zoom out" : "Zoom both", "z"), h("Tab", "Selected / not", "tab"), h("C", "Close compare", "c"), h("F1", "All keys", "f1")]
        } else {
            l = [h("Space", sel ? "Unselect" : "Select, then next", "space", Look.good), h("X", x, "x", xc), undo, flip("Flip"), Hint(keys: "1–5", text: "Score"), h("Tab", "Selected / not", "tab"), h("C", "Compare", "c"), h("G", "Grid", "g"), h("Z", zoomed ? "Zoom out" : "Zoom", "z"), h("B", "Find bad", "b"), finish, h("F1", "All keys", "f1"), h("Esc", "Menu", "esc")]
        }
        if dropX { l.removeAll { $0.keys == "X" } }
        let same = l.map { $0.keys + $0.text } == barHints.map { $0.keys + $0.text }; barHints = l; if !same { let H = bar.frame.height, need = chrome ? bar.hints(l, barSize, x: 8, y: 0, width: root.bounds.width - 16, gap: barSize * 1.6, center: true, draw: false) + 20 : 0; if H != need { arrange() }; bar.needsDisplay = true }
    }

    // ---- choosing ----

    private func done(_ s: Step) { let sel = s.changes.allSatisfy { $0.m1 == .selected && $0.m0 != .selected }; lastText = (sel ? "✓ " : "") + s.text; lastColor = sel ? Look.good : Look.text; dirty = true; if !chrome || pairOn || zoomed { toast(s.text, 1.2) } }
    private func N(_ n: Int) -> String { "\(n) photo" + (n == 1 ? "" : "s") }
    private var batch: [Photo]? { gridOn && !grid.marked.isEmpty ? list.filter(grid.marked.contains) : nil }
    /// Space: selected or not, back and forth. Selecting moves on to the next photo; unselecting stays so you can see it.
    func toggle() { if let b = batch { setMark(b.allSatisfy { $0.mark == .selected } ? .none : .selected) } else if let t = target { setMark(t.mark == .selected ? .none : .selected) } }
    /// The state button: a discarded photo goes back, anything else toggles.
    private func pillClick() { if target?.mark == .discarded { setMark(.none) } else { toggle() } }
    private func setMark(_ m: Mark) {
        guard let l = lib, let t = target else { return }; let b = batch, verb = m == .selected ? "Selected " : m == .discarded ? "Discarded " : view == .discarded ? "Put back " : "Unselected "
        if let s = l.apply(b ?? [t], m, nil, view, b?.first ?? t, "") { s.text = verb + (b != nil ? N(s.changes.count) : t.name); done(s); if b != nil { toast(s.text + ". Delete undoes it.", 3) } }
        if b != nil { grid.marked = []; settle(cur); return }
        if m == .discarded && !toldDiscard { toldDiscard = true; toast("Discarded: hidden, not deleted. R shows it, Delete undoes it.", 4) }
        let end = index == list.count - 1; if Library.shows(view, t) { if m == .selected && !pairOn { go(index + 1, 1) } else { show(lastDir) }; return }
        // It left this view. The next photo slides into its place; in a comparison the other photo ends up on the left, facing a new one.
        leftActive = false; lastDir = 1; rebuild(nil); if end && !list.isEmpty { toast("That was the last photo.", 2.5) }
    }
    private func setScore(_ n: Int) {
        guard let l = lib, let t = target else { return }; let b = batch; if let s = l.apply(b ?? [t], nil, n, view, b?.first ?? t, "") { s.text = (n == 0 ? "Cleared score: " : "Scored \(n): ") + (b != nil ? N(s.changes.count) : t.name); done(s); if b != nil { toast(s.text, 2) } }
        let i = index, la = leftActive; rebuild(cur); if pairOn && la { side(true) }; if Settings.advance && !pairOn && b == nil && cur == t && i < list.count - 1 { go(index + 1, 1) }
    }
    func undo(redo: Bool) {
        guard let l = lib, covering == .none, !cullOn else { return }; guard let s = redo ? l.redo() : l.undo() else { toast(redo ? "Nothing to redo." : "Nothing to undo.", 1.5); return }
        if let at = s.at, !(Library.shows(view, at) && at.score >= minScore) { if at.score < minScore { minScore = 0 }; if !Library.shows(view, at) && !redo { view = Library.shows(s.view, at) ? s.view : .all } }
        leftActive = false; settle(s.at); lastText = (redo ? "Redid: " : "Undid: ") + s.text; lastColor = Look.star; let wait = s.changes.filter { $0.p.inSelected && $0.p.pending }.count
        toast(lastText + (wait > 0 ? ". Press F to move \(wait == 1 ? "it" : "them") back." : ""), wait > 0 ? 4 : 1.6)
    }
    func highlightAll() { if lib == nil || covering != .none || cullOn { return }; if !gridOn { showGrid(true) }; markRange(0, list.count - 1); show(lastDir) }

    // ---- comparing two photos ----

    private func setPair(_ on: Bool) {
        if on && list.count < 2 { toast("Comparing needs at least two photos in this view.", 2.5); return }
        if gridOn { showGrid(false) }; pairOn = on; leftActive = false; pic.lens.zoomed = false; leftPic.lens.zoomed = false; show(1)
    }
    private func side(_ left: Bool) { if !pairOn || leftActive == left { return }; leftActive = left; showInfo(); showKeys() }

    // ---- grid and bad-photo finder ----

    private func showGrid(_ on: Bool) { if on && pairOn { setPair(false) }; gridOn = on; grid.spared = nil; grid.tagFor = nil; grid.marked = []; if on { pic.lens.zoomed = false }; show(1) }
    private func setGridIndex(_ to: Int) { let i = max(0, min(grid.items.count - 1, to)); if cullOn { grid.index = i; grid.needsDisplay = true; showKeys() } else { go(i, i < index ? -1 : 1) } }
    private func markRange(_ a: Int, _ b: Int) { grid.marked = Set(list.indices.filter { $0 >= min(a, b) && $0 <= max(a, b) }.map { list[$0] }) }
    private func gridClick(_ i: Int, _ cmd: Bool, _ shift: Bool, _ twice: Bool) {
        if cullOn { setGridIndex(i); if twice { toggleSpare() }; return }; if twice { go(i, 1); showGrid(false); return }
        if cmd { if grid.marked.isEmpty && i != index, let c = cur { grid.marked.insert(c) }; if grid.marked.remove(list[i]) == nil { grid.marked.insert(list[i]) }; anchor = i } else if shift { if grid.marked.isEmpty { anchor = index }; markRange(anchor, i) } else { grid.marked = []; anchor = i }
        setGridIndex(i)
    }
    private func drawHead(_ c: Panel) {
        guard let sc = scan else { return }; let w = c.bounds.width; if !cullOn {
            let m = grid.marked.count; var t = "\(m) highlighted"; if m == 0 { t = "\(Main.viewNames[view.rawValue])  \(list.count)"; if minScore > 0 { t += "   \(minScore)★ and up" } }; c.write(Look.str(t, 23, m > 0 ? Look.blue : Look.text, bold: true), 0, 0, width: w)
            c.write(Look.str(m > 0 ? "The keys below change all of them at once." : "Green frames are selected. Highlight several photos to change them together.", 14, Look.dim, clip: true), 0, 33, width: w, height: 18); return
        }
        let keep = grid.items.filter { spared.contains($0) }.count, n = grid.items.count - keep; var title = "Discard \(n) photo" + (n == 1 ? " that looks bad?" : "s that look bad?")
        if grid.items.isEmpty { title = sc.finished ? "No bad photos found" : "No bad photos found so far" }; if !sc.finished { title += "    Still checking: \(sc.done) of \(sc.total)" }
        c.write(Look.str(title, 23, bold: true), 0, 0, width: w)
        c.write(Look.str("Strictness \(level + 1) of \(Judge.levels.count)\(keep > 0 ? ".  Keeping \(keep)" : "").  The files stay where they are, and Delete undoes this.", 14, Look.dim, clip: true), 0, 33, width: w, height: 18)
    }
    private func fillCull() {
        guard let l = lib else { return }; let was = grid.items.indices.contains(grid.index) ? grid.items[grid.index] : nil; func key(_ p: Photo) -> Double { Judge.problem(p, level) == "Blurry" ? p.quality!.sharp : 0 }
        let bad: [Photo] = l.photos.filter { (p: Photo) -> Bool in p.mark == .none && p.score == 0 && Judge.problem(p, level) != nil }
        grid.items = bad.sorted { (a: Photo, b: Photo) -> Bool in let x = key(a), y = key(b); return x == y ? a.place < b.place : x < y }
        grid.index = max(0, was.flatMap { grid.items.firstIndex(of: $0) } ?? 0); showKeys(); head.needsDisplay = true; grid.needsDisplay = true
    }
    private func openCull() { if pairOn { setPair(false) }; cullOn = true; gridOn = true; pic.lens.zoomed = false; spared = []; grid.marked = []; level = Judge.standard; grid.items = []; grid.index = 0; grid.spared = spared; grid.tagFor = { [unowned self] in Judge.problem($0, level) }; showInfo(); fillCull() }
    private func closeCull(_ discard: Bool) {
        if discard, let s = scan, !s.finished { toast("Still checking \(s.done) of \(s.total). You can discard when it's done.", 3); return }      // the list is still moving
        let bad = grid.items.filter { !spared.contains($0) }, at = cur; cullOn = false; showGrid(false); guard discard, !bad.isEmpty, let s = lib!.apply(bad, .discarded, nil, view, at, "Discarded \(bad.count) bad photo" + (bad.count == 1 ? "" : "s")) else { return }
        done(s); settle(at); toast(s.text + ". Delete undoes it.", 4)
    }
    private func toggleSpare() { guard grid.items.indices.contains(grid.index) else { return }; let p = grid.items[grid.index]; if spared.remove(p) == nil { spared.insert(p) }; grid.spared = spared; showKeys(); head.needsDisplay = true; grid.needsDisplay = true }

    // ---- finishing: the only place files move ----

    private func finish(_ then: (() -> Void)?, _ leavingText: String?) {
        guard let l = lib else { return }; let into = l.photos.filter { $0.pending && $0.mark == .selected }.count, back = l.pending - into, stay = l.photos.filter { $0.mark != .selected }.count, place = (l.folder as NSString).lastPathComponent
        let raws = l.photos.filter { $0.pending && $0.mark == .selected && $0.hasRaw }.count; askTitle = (into > 0 ? "Move \(N(into)) to the Selected folder" : "Move \(N(back)) back out of Selected") + (leavingText.map { " before you \($0)?" } ?? "?")
        askBody = into > 0 && back > 0 ? "\(N(back)) you took out will move back. " : ""; askBody += "Selected is a folder inside \(place). The other \(N(stay)) stay in \(place), including blurry and discarded ones."
        if raws > 0 { let which = raws == into ? "these" : "\(raws) of these"; askBody += " Only the JPGs move: the RAW files of \(which) stay in \(place)." }; if let t = leavingText { askBody += " If you \(t) without moving, your picks are remembered." }
        askKeys = [h("Return", leavingText.map { "Move, then " + $0.replacingOccurrences(of: " another folder", with: "") } ?? "Move", "enter", Look.good)]; if let t = leavingText { askKeys.append(h("N", t.prefix(1).uppercased() + t.dropFirst() + " without moving", "n")) }; askKeys.append(h("Esc", "Cancel", "esc")); askThen = then; over(.ask)
    }
    /// Runs `then`, first asking about selected photos that haven't been moved yet.
    private func unmoved(_ leaving: String, _ then: @escaping () -> Void) { if covering == .ask { return }; if lib == nil || lib!.pending == 0 { then() } else { finish(then, leaving) } }
    private func askKey(_ k: String) {
        let then = askThen; if k == "esc" { uncover(); if leaving { leaving = false; NSApp.reply(toApplicationShouldTerminate: false) }; return }; if k == "n", let t = then { uncover(); t(); return }; if k != "enter" { return }
        uncover(); let r = lib!.finish(); showInfo(); dirty = true; if let e = r.error { if leaving { leaving = false; NSApp.reply(toApplicationShouldTerminate: false) }; if covering == .start { covering = .none; showInfo() }; toast(e, 12); return }
        if let t = then { t(); return }; let did = (r.moved > 0 ? "Moved \(N(r.moved)) to Selected. " : "") + (r.back > 0 ? "Moved \(N(r.back)) back. " : ""); lastText = did.trimmingCharacters(in: .whitespaces); lastColor = Look.good; showKeys()
        toast(did + (r.moved > 0 ? "E opens the folder. To put one back, unselect it and press F." : ""), 7)
    }
    /// Quitting: asks first when picks haven't been moved. Returns true if it is fine to quit right now.
    func canQuit() -> Bool {
        if forceClose || lib == nil || lib!.pending == 0 { closeLib(); return true }; if covering == .ask { return false }; if covering == .help { uncover() }
        window.makeKeyAndOrderFront(nil); leaving = true; finish({ [unowned self] in forceClose = true; leaving = false; closeLib(); NSApp.reply(toApplicationShouldTerminate: true) }, "quit"); return false
    }
    func windowShouldClose(_ w: NSWindow) -> Bool { NSApp.terminate(nil); return false }

    // ---- keys ----

    func press(_ k: String, shift: Bool = false, repeated: Bool = false) {
        if covering == .help { if !repeated { uncover() }; return }; if covering == .ask { if !repeated { askKey(k) }; return }; if k == "f1" || k == "?" || (k == "/" && shift) { over(.help); return }; if k == "o" && !repeated { browse(); return }
        let digit = k.count == 1 ? Int(k) ?? -1 : -1
        if covering == .start { if repeated { return }; if k == "esc" { if lib != nil { covering = .none; showInfo() } } else if k == "q" { NSApp.terminate(nil) } else if digit >= 1 && digit <= Settings.recent.count { open(Settings.recent[digit - 1]) }; return }
        guard let l = lib else { return }
        // Movement repeats while a key is held; anything that marks a photo needs its own key press.
        let cols = gridOn ? grid.cols : 1, gi = cullOn ? grid.index : index, end = max(0, grid.items.count - 1)
        func move(_ i: Int) { if cullOn { setGridIndex(i); return }; if gridOn && shift { if grid.marked.isEmpty { anchor = index }; markRange(anchor, max(0, min(end, i))) } else if gridOn { grid.marked = [] }; go(i, i < index ? -1 : 1) }
        switch k {
        case "right": move(gi + 1); return
        case "left": move(gi - 1); return
        case "down": if pairOn { if !repeated { side(!leftActive) } } else { move(gridOn ? min(gi + cols, max(gi, end)) : gi + 1) }; return
        case "up": if pairOn { if !repeated { side(!leftActive) } } else { move(gridOn ? (gi >= cols ? gi - cols : gi) : gi - 1) }; return
        case "pgdn": move(min(gi + (gridOn ? grid.pageSize : 10), end)); return
        case "pgup": move(max(0, gi - (gridOn ? grid.pageSize : 10))); return
        case "home": move(0); return
        case "end": move(end); return
        default: break
        }
        if repeated && k != "back" { return }
        if cullOn {
            switch k { case "space": toggleSpare(); case "enter": closeCull(true); case "esc", "b": closeCull(false); case "+", "=", "]": level = min(Judge.levels.count - 1, level + 1); fillCull(); case "-", "[": level = max(0, level - 1); fillCull(); default: break }; return
        }
        if digit >= 0 && digit <= 5 { if shift { minScore = digit; settle(cur) } else { setScore(digit) }; return }
        switch k {
        case "space": toggle()
        case "p": setMark(.selected)
        case "u": setMark(.none)
        case "x", "del": setMark(view == .all || view == .unselected ? .discarded : .none)
        case "back": undo(redo: false)
        case "tab": setView(view == .selected ? .unselected : .selected)
        case "s": setView(.selected)
        case "n": setView(.unselected)
        case "a": setView(.all)
        case "r": setView(view == .discarded ? .all : .discarded)
        case "t": setSort(Order(rawValue: (l.order.rawValue + 1) % 4)!)
        case "c": setPair(!pairOn)
        case "g": showGrid(!gridOn)
        case "z": if !gridOn { (pairOn ? (leftActive ? leftPic : rightPic) : pic).toggleZoom(nil) }
        case "enter": if gridOn { showGrid(false) }
        case "b": openCull()
        case "m": Settings.advance.toggle(); Settings.save(); toast(Settings.advance ? "Scoring now moves to the next photo." : "Scoring now stays on the photo.", 2.5)
        case "h": chrome.toggle(); arrange(); show(lastDir); if !chrome { toast("Everything else is hidden. Press H to bring it back.", 4) } else { toastView.isHidden = true }
        case "f": if l.pending > 0 { finish(nil, nil) } else { toast(l.count(.selected) > 0 ? "Everything you selected is already in the Selected folder. Press E to open it." : "Nothing selected yet. Press Space on the photos you like.", 3.5) }
        case "e": if FileManager.default.fileExists(atPath: l.selectedFolder) { NSWorkspace.shared.open(URL(fileURLWithPath: l.selectedFolder)) } else { toast("There's no Selected folder yet. Press F to move your selected photos into it.", 3) }
        case "esc": if !chrome { press("h") } else if zoomed { (pairOn ? rightPic : pic).toggleZoom(nil) } else if !grid.marked.isEmpty { grid.marked = []; show(lastDir) } else if pairOn { setPair(false) } else if gridOn { showGrid(false) } else if view != .all { setView(.all) } else { showStart() }
        default: break
        }
    }

    // ---- housekeeping ----

    /// Dates arrive as files are read. Put the photos in order again when they do, without leaving the current one.
    private func resort() { guard let l = lib, l.order == .oldest || l.order == .newest, l.sort(l.order) else { return }; let la = leftActive, m = grid.marked; rebuild(cur); if !cullOn { grid.marked = m }; if la { side(true) } }
    private func tick() {
        ticks += 1; if !toastView.isHidden && Date() > toastEnd { toastView.isHidden = true }; guard let l = lib, let s = scan else { return }
        if dirty { dirty = false; strip.needsDisplay = true; if gridOn { grid.needsDisplay = true }; if pic.img == nil || pairOn && (leftPic.img == nil || rightPic.img == nil) { showPicture() } }
        if ticks % 8 != 0 { return }; if sortedAt < 1 && s.headersDone { sortedAt = 1; resort() }; if sortedAt < 2 && s.finished { sortedAt = 2; resort() }
        if !s.finished { info.needsDisplay = true; if cullOn { fillCull() } }; foot.needsDisplay = true; if s.finished && !saved { saved = true; l.saveSoon(); info.needsDisplay = true; if cullOn { fillCull() } }
        if let e = l.saveError { toast("Scores and picks can't be saved in this folder. " + e, 6); l.saveError = nil }
    }
}
