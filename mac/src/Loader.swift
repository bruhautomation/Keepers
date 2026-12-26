// Getting pixels on screen quickly: read-ahead around the current photo, plus a background pass over the folder.
import AppKit
import ImageIO

/// One thread reads files (nearest photo first, because hard drives and card readers hate parallel reads); several decode.
final class Loader {
    private let gate = NSCondition(), slots = DispatchSemaphore(value: max(2, min(6, ProcessInfo.processInfo.activeProcessorCount / 2)))
    private var full: [Photo: CGImage] = [:], busy: Set<Photo> = [], list: [Photo] = [], index = -1, dir = 1, w = 0, h = 0, gen = 0
    var ready: ((Photo) -> Void)?       // called on a worker thread
    private static let flag = NSLock(); private static var _hungry = false
    static var hungry: Bool { get { flag.lock(); defer { flag.unlock() }; return _hungry } set { flag.lock(); _hungry = newValue; flag.unlock() } }

    init() { let t = Thread { [unowned self] in self.loop() }; t.name = "read"; t.qualityOfService = .userInitiated; t.start() }

    func focus(_ photos: [Photo], _ at: Int, _ direction: Int, _ pxW: Int, _ pxH: Int) {
        gate.lock(); defer { gate.broadcast(); gate.unlock() }
        if pxW != w || pxH != h { full = [:]; w = pxW; h = pxH; gen += 1 }
        list = photos; index = at; dir = direction < 0 ? -1 : 1
        let keep = Set(near()); full = full.filter { keep.contains($0.key) }
    }
    func get(_ p: Photo) -> CGImage? { gate.lock(); defer { gate.unlock() }; return full[p] }

    /// The current photo, then the ones likely to come next. Fewer on very large screens, to stay around 400 MB.
    private func near() -> [Photo] {
        guard list.indices.contains(index) else { return [] }
        let total = max(4, min(14, 400_000_000 / max(1, w * h * 4))), behind = max(1, total / 4), ahead = total - behind; var o = [list[index]]
        for i in 1...ahead {
            let a = index + i * dir; if list.indices.contains(a) { o.append(list[a]) }
            if i <= behind { let b = index - i * dir; if list.indices.contains(b) { o.append(list[b]) } }
        }
        return o
    }

    private func loop() {
        while true {
            gate.lock(); var next: Photo?
            while true {
                next = near().first { !$0.failed && full[$0] == nil && !busy.contains($0) }; if next != nil { break }
                Loader.hungry = false; gate.wait()
            }
            let p = next!; Loader.hungry = true; busy.insert(p); let W = w, H = h, g = gen, current = list[index] == p; gate.unlock()
            let data = Files.read(p)
            if !current { slots.wait() }
            DispatchQueue.global(qos: current ? .userInteractive : .userInitiated).async { [self] in
                autoreleasepool {
                    var img: CGImage?
                    if let d = data, let s = Imaging.source(d), let m = p.meta ?? Imaging.meta(s) { p.meta = m; img = Imaging.decode(s, m, maxW: W, maxH: H) }
                    if !current { slots.signal() }
                    gate.lock(); busy.remove(p); if let i = img { if g == gen && near().contains(p) { full[p] = i } } else { p.failed = true }; gate.broadcast(); gate.unlock()
                }
                ready?(p)
            }
        }
    }

    /// Full-resolution pixels for checking focus at 100%.
    static func loadBig(_ p: Photo, _ done: @escaping (CGImage?) -> Void) {
        DispatchQueue.global(qos: .userInitiated).async {
            let i: CGImage? = autoreleasepool { guard let d = Files.read(p), let s = Imaging.source(d), let m = Imaging.meta(s) else { return nil }; return Imaging.decode(s, m, maxW: 0, maxH: 0) }
            DispatchQueue.main.async { done(i) }
        }
    }
}

enum Files {
    /// Photos can be moved into Selected at any moment, so a failed read is retried at the photo's new place.
    static func read(_ p: Photo) -> Data? {
        for _ in 0..<4 { if let d = try? Data(contentsOf: URL(fileURLWithPath: p.path)) { return d }; usleep(15_000) }
        return nil
    }
}

/// Walks the whole folder in the background: first a quick pass for dates and the camera's own tiny thumbnails, then a full
/// pass for good thumbnails and the blur and exposure checks. Steps aside whenever the viewer needs the disk.
final class Scanner {
    private let photos: [Photo], lock = NSLock(), checks = OperationQueue(); private var _done = 0, _stop = false, _headers = false
    var updated: (() -> Void)?          // called on a worker thread
    private func locked<T>(_ f: () -> T) -> T { lock.lock(); defer { lock.unlock() }; return f() }
    var done: Int { locked { _done } }
    var total: Int { photos.count }
    var finished: Bool { done >= total }
    var headersDone: Bool { locked { _headers } }
    private var stopped: Bool { locked { _stop } }
    func stop() { locked { _stop = true }; checks.cancelAllOperations() }

    init(_ all: [Photo], from: Int) {
        photos = Array(all[from...] + all[..<from])
        checks.maxConcurrentOperationCount = max(1, min(4, ProcessInfo.processInfo.activeProcessorCount / 3)); checks.qualityOfService = .utility
    }
    func start() { let t = Thread { [self] in run() }; t.name = "scan"; t.qualityOfService = .utility; t.start() }
    private func rest() { while Loader.hungry && !stopped { usleep(3000) } }

    private func run() {
        for p in photos {
            rest(); if stopped { return }
            autoreleasepool {
                // Only the start of the file is read here, which is where the date and thumbnail live.
                guard let s = CGImageSourceCreateWithURL(URL(fileURLWithPath: p.path) as CFURL, [kCGImageSourceShouldCache: false] as CFDictionary), let m = Imaging.meta(s) else { return }
                if p.meta == nil { p.meta = m }
                if p.thumb == nil, let t = Imaging.embedded(s, m) { p.thumb = Imaging.shrink(t, side: 480) }
            }
            updated?()
        }
        locked { _headers = true }; let room = DispatchSemaphore(value: checks.maxConcurrentOperationCount + 2)
        for p in photos {
            rest(); if stopped { return }
            let data = Files.read(p); room.wait()
            checks.addOperation { [self] in
                defer { room.signal() }
                autoreleasepool {
                    let check = p.quality == nil
                    if let d = data, let s = Imaging.source(d), let m = Imaging.meta(s), let i = Imaging.decode(s, side: check ? 3000 : 1000, upright: false) {
                        if p.meta == nil { p.meta = m }
                        p.thumb = Imaging.shrink(i, side: 480, orient: m.orient); p.thumbGood = true; if check { p.quality = Imaging.analyze(i) }
                    } else { p.failed = true }
                }
                locked { _done += 1 }; updated?()
            }
        }
    }
}
