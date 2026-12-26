// One open folder: its photos, marks, scores, undo history, saved state and the Selected folder on disk.
// Reads and writes the same .keepers file as the Windows version, so a folder can move between the two.
import Foundation

enum Mark: Int { case none = 0, discarded = 1, selected = 2 }
enum Show: Int { case all, selected, unselected, discarded }
enum Order: Int { case oldest, newest, bestScore, name }

/// Shared between the window and the background readers; the few fields they both touch sit behind a lock.
final class Photo: Hashable {
    let name: String, size: Int, modified: Date, hasRaw: Bool
    var mark = Mark.none, score = 0, place = 0, inSelected: Bool, savedTaken: Date?
    private let lock = NSLock()
    private var _path: String, _meta: Meta?, _quality: Quality?, _thumb: CGImage?, _thumbGood = false, _failed = false
    private func get<T>(_ f: () -> T) -> T { lock.lock(); defer { lock.unlock() }; return f() }
    var path: String { get { get { _path } } set { get { _path = newValue } } }
    var meta: Meta? { get { get { _meta } } set { get { _meta = newValue } } }
    var quality: Quality? { get { get { _quality } } set { get { _quality = newValue } } }
    var thumb: CGImage? { get { get { _thumb } } set { get { _thumb = newValue } } }
    var thumbGood: Bool { get { get { _thumbGood } } set { get { _thumbGood = newValue } } }
    var failed: Bool { get { get { _failed } } set { get { _failed = newValue } } }
    init(path: String, name: String, size: Int, modified: Date, hasRaw: Bool, inSelected: Bool) {
        _path = path; self.name = name; self.size = size; self.modified = modified; self.hasRaw = hasRaw; self.inSelected = inSelected; mark = inSelected ? .selected : .none
    }
    var date: Date { meta?.taken ?? savedTaken ?? modified }
    var pending: Bool { (mark == .selected) != inSelected }     // waiting for Finish to move it
    static func == (a: Photo, b: Photo) -> Bool { a === b }
    func hash(into h: inout Hasher) { h.combine(ObjectIdentifier(self)) }
}

struct Change { let p: Photo, m0: Mark, m1: Mark, s0: Int, s1: Int }
final class Step { var changes: [Change] = []; let view: Show, at: Photo?; var text: String; init(_ v: Show, _ a: Photo?, _ t: String) { view = v; at = a; text = t } }

final class Library {
    static let selectedName = "Selected", stateName = ".keepers"
    let folder: String; private(set) var photos: [Photo] = [], order = Order.oldest
    var lastPhoto: String?, saveError: String?
    private var undoList: [Step] = [], redoList: [Step] = [], saver: Timer?
    var selectedFolder: String { folder + "/" + Library.selectedName }
    private var statePath: String { folder + "/" + Library.stateName }
    static func hasState(_ f: String) -> Bool { FileManager.default.fileExists(atPath: f + "/" + stateName) }

    init(_ path: String, _ order: Order = .oldest) throws {
        folder = URL(fileURLWithPath: path).standardizedFileURL.path
        func files(_ dir: String) throws -> [(String, String, Int, Date)] {
            let keys: Set<URLResourceKey> = [.isRegularFileKey, .fileSizeKey, .contentModificationDateKey]
            return try FileManager.default.contentsOfDirectory(at: URL(fileURLWithPath: dir), includingPropertiesForKeys: Array(keys)).compactMap { u in
                guard Imaging.isPhoto(u.lastPathComponent), !u.lastPathComponent.hasPrefix("._"), let v = try? u.resourceValues(forKeys: keys), v.isRegularFile == true else { return nil }
                return (dir + "/" + u.lastPathComponent, u.lastPathComponent, v.fileSize ?? 0, WallClock.from(file: v.contentModificationDate ?? Date()))
            }
        }
        var found = try files(folder).map { ($0, false) }; var isDir: ObjCBool = false
        if FileManager.default.fileExists(atPath: selectedFolder, isDirectory: &isDir), isDir.boolValue { found += try files(selectedFolder).map { ($0, true) } }
        func stem(_ n: String) -> String { (n as NSString).deletingPathExtension.lowercased() }
        let normal = Set(found.filter { !Imaging.isRaw($0.0.1) }.map { stem($0.0.1) }), raws = Set(found.filter { Imaging.isRaw($0.0.1) }.map { stem($0.0.1) })
        for (f, sel) in found {
            let raw = Imaging.isRaw(f.1); if raw && normal.contains(stem(f.1)) { continue }     // RAW + JPG pair: show the JPG only
            photos.append(Photo(path: f.0, name: f.1, size: f.2, modified: f.3, hasRaw: !raw && raws.contains(stem(f.1)), inSelected: sel))
        }
        loadState(); sort(order)
    }

    var pending: Int { photos.reduce(0) { $0 + ($1.pending ? 1 : 0) } }
    func count(_ m: Mark) -> Int { photos.reduce(0) { $0 + ($1.mark == m ? 1 : 0) } }

    /// Puts every file where its mark says: selected photos into the Selected folder, un-selected ones back out.
    /// Nothing is overwritten; a photo that can't move stays put and is reported.
    func finish() -> (moved: Int, back: Int, error: String?) {
        var moved = 0, back = 0, failed = 0, error: String?; let fm = FileManager.default
        for p in photos where p.pending {
            let into = p.mark == .selected, to = (into ? selectedFolder : folder) + "/" + p.name
            do {
                if into { try fm.createDirectory(atPath: selectedFolder, withIntermediateDirectories: true) }
                // RENAME_EXCL makes "never overwrite" a single step the disk guarantees. Drives without it (exFAT cards) use the checked move.
                if renamex_np(p.path, to, UInt32(RENAME_EXCL)) != 0 {
                    if errno == EEXIST || fm.fileExists(atPath: to) { throw NSError(domain: "Keepers", code: 1, userInfo: [NSLocalizedDescriptionKey: "There is already a file called \(p.name)" + (into ? " in Selected." : " in the main folder.")]) }
                    try fm.moveItem(atPath: p.path, toPath: to)
                }
                p.path = to; p.inSelected = into; if into { moved += 1 } else { back += 1 }
            } catch let e { failed += 1; if error == nil { error = e.localizedDescription } }
        }
        save(); return (moved, back, failed == 0 ? nil : "\(failed) photo\(failed == 1 ? "" : "s") couldn't be moved and stayed put. " + error!)
    }

    /// Puts the photos in the given order. Returns false if they already were.
    @discardableResult func sort(_ o: Order) -> Bool {
        order = o
        func byName(_ a: Photo, _ b: Photo) -> Bool { let c = a.name.localizedStandardCompare(b.name); return c == .orderedSame ? !a.inSelected && b.inSelected : c == .orderedAscending }
        let dates = Dictionary(uniqueKeysWithValues: photos.map { ($0, $0.date) })      // read once: background readers fill these in
        func old(_ a: Photo, _ b: Photo) -> Bool { let x = dates[a]!, y = dates[b]!; return x == y ? byName(a, b) : x < y }
        let l = photos.sorted { a, b in
            switch o { case .name: return byName(a, b); case .oldest: return old(a, b); case .newest: return old(b, a); case .bestScore: return a.score == b.score ? old(a, b) : a.score > b.score }
        }
        let changed = l != photos; for (i, p) in l.enumerated() { p.place = i }; photos = l; return changed
    }
    static func shows(_ v: Show, _ p: Photo) -> Bool {
        switch v { case .all: return p.mark != .discarded; case .selected: return p.mark == .selected; case .unselected: return p.mark == .none; case .discarded: return p.mark == .discarded }
    }
    func inView(_ v: Show, _ minScore: Int) -> [Photo] { photos.filter { $0.score >= minScore && Library.shows(v, $0) } }

    // ---- marks, scores, undo ----

    @discardableResult func apply(_ ps: [Photo], _ mark: Mark?, _ score: Int?, _ view: Show, _ at: Photo?, _ text: String) -> Step? {
        let s = Step(view, at, text)
        for p in ps { let c = Change(p: p, m0: p.mark, m1: mark ?? p.mark, s0: p.score, s1: score ?? p.score); if c.m0 != c.m1 || c.s0 != c.s1 { s.changes.append(c) } }
        if s.changes.isEmpty { return nil }
        run(s, true); undoList.append(s); redoList = []; return s
    }
    @discardableResult func undo() -> Step? { guard let s = undoList.popLast() else { return nil }; run(s, false); redoList.append(s); return s }
    @discardableResult func redo() -> Step? { guard let s = redoList.popLast() else { return nil }; run(s, true); undoList.append(s); return s }
    private func run(_ s: Step, _ fwd: Bool) { for c in s.changes { c.p.mark = fwd ? c.m1 : c.m0; c.p.score = fwd ? c.s1 : c.s0 }; saveSoon() }

    // ---- saved state (one small hidden file in the photo folder) ----

    func saveSoon() { saver?.invalidate(); saver = Timer.scheduledTimer(withTimeInterval: 0.7, repeats: false) { [weak self] _ in self?.save() } }
    private static func num(_ v: Double, _ digits: Int) -> String {
        var s = String(format: "%.\(digits)f", locale: Locale(identifier: "en_US_POSIX"), v); if s.contains(".") { while s.hasSuffix("0") { s.removeLast() }; if s.hasSuffix(".") { s.removeLast() } }; return s
    }
    func save() {
        saver?.invalidate(); saver = nil; var out = "keepers 1\t\(lastPhoto ?? "")\n", any = false
        for p in photos {
            let q = p.quality, tk = p.meta?.taken ?? p.savedTaken; if q == nil && p.score == 0 && p.mark == .none && !p.inSelected && tk == nil { continue }; any = true
            out += "\(Library.key(p))\t\(p.size)\t\(p.score)\t\(p.mark.rawValue)\t"
            if let q = q { out += [Library.num(q.sharp, 4), Library.num(q.mean, 1), Library.num(q.clip, 4), Library.num(q.p99, 0)].joined(separator: "\t") } else { out += "\t\t\t" }
            if let t = tk { out += "\t\(WallClock.ticks(t))" }
            out += "\n"
        }
        if !any && !FileManager.default.fileExists(atPath: statePath) { return }
        do { try out.write(toFile: statePath, atomically: true, encoding: .utf8); saveError = nil } catch { saveError = error.localizedDescription }
    }
    // The same name can exist both in the folder and in Selected, so the place is part of the key. The backslash matches Windows.
    private static let inPrefix = selectedName + "\\"
    private static func key(_ p: Photo) -> String { p.inSelected ? inPrefix + p.name : p.name }
    private func loadState() {
        guard let d = FileManager.default.contents(atPath: statePath) ?? FileManager.default.contents(atPath: statePath + "-new") else { return }
        var by: [String: Photo] = [:]; for p in photos { by[Library.key(p).lowercased()] = p }
        for (n, line) in String(decoding: d, as: UTF8.self).split(whereSeparator: \.isNewline).enumerated() {
            let c = line.split(separator: "\t", omittingEmptySubsequences: false).map(String.init)
            if n == 0 { if c.count > 1 && !c[1].isEmpty { lastPhoto = c[1] }; continue }
            guard c.count >= 5, let score = Int(c[2]) else { continue }     // a damaged line only loses a score, never a photo
            let k = c[0].lowercased(), pre = Library.inPrefix.lowercased(), alt = k.hasPrefix(pre) ? String(k.dropFirst(pre.count)) : pre + k
            let same = by[k]; guard let p = same ?? by[alt] else { continue }   // moved by hand since: keep the score, trust the place
            p.score = max(0, min(5, score)); if same != nil { p.mark = Mark(rawValue: Int(c[3]) ?? 0) ?? .none }
            if c.count >= 9, let t = Int64(c[8]) { p.savedTaken = WallClock.from(ticks: t) }
            if c.count >= 8, Int(c[1]) == p.size, let a = Double(c[4]), let b = Double(c[5]), let e = Double(c[6]), let f = Double(c[7]) { p.quality = Quality(sharp: a, mean: b, clip: e, p99: f) }
        }
    }
}
