// Reading photo files with ImageIO: headers, previews, scaled decoding, sharpness and exposure checks.
// The blur check is the same arithmetic as src/Imaging.cs, so both versions flag the same photos.
import AppKit
import ImageIO

struct Meta {
    var w = 0, h = 0, orient = 1, iso = 0
    var exposure = 0.0, fNumber = 0.0
    var taken: Date?                       // wall-clock time, held as if it were UTC (see WallClock)
    var ow: Int { orient >= 5 ? h : w }
    var oh: Int { orient >= 5 ? w : h }
}

struct Quality { var sharp = 0.0, mean = 0.0, clip = 0.0, p99 = 0.0 }

/// Cameras write local time without a zone. Every date here is that wall-clock time stored as UTC.
enum WallClock {
    static func formatter(_ f: String) -> DateFormatter {
        let d = DateFormatter(); d.locale = Locale(identifier: "en_US_POSIX"); d.timeZone = TimeZone(identifier: "UTC"); d.dateFormat = f; return d
    }
    static let exif = formatter("yyyy:MM:dd HH:mm:ss"), shown = formatter("MMM d, h:mm:ss a"), time = formatter("h:mm:ss a")
    static let lock = NSLock()
    static func parse(_ s: String) -> Date? { lock.lock(); defer { lock.unlock() }; return exif.date(from: s) }
    static func from(file d: Date) -> Date { d.addingTimeInterval(Double(TimeZone.current.secondsFromGMT(for: d))) }
    // The .keepers file stores dates as .NET ticks: 100 ns units since the year 1.
    static func ticks(_ d: Date) -> Int64 { Int64((d.timeIntervalSince1970 + 62135596800).rounded()) * 10_000_000 }
    static func from(ticks t: Int64) -> Date { Date(timeIntervalSince1970: Double(t / 10_000_000) - 62135596800) }
}

enum Imaging {
    static let std: Set<String> = ["jpg", "jpeg", "png", "heic", "heif", "webp", "tif", "tiff", "bmp"]
    static let raw: Set<String> = ["arw", "dng", "nef", "cr2", "cr3", "raf", "rw2", "orf", "pef", "srw"]
    static func ext(_ n: String) -> String { (n as NSString).pathExtension.lowercased() }
    static func isRaw(_ n: String) -> Bool { raw.contains(ext(n)) }
    static func isPhoto(_ n: String) -> Bool { std.contains(ext(n)) || isRaw(n) }

    static func source(_ d: Data) -> CGImageSource? {
        guard let s = CGImageSourceCreateWithData(d as CFData, [kCGImageSourceShouldCache: false] as CFDictionary), CGImageSourceGetCount(s) > 0 else { return nil }
        return s
    }

    static func meta(_ s: CGImageSource) -> Meta? {
        let i = CGImageSourceGetPrimaryImageIndex(s)
        guard let p = CGImageSourceCopyPropertiesAtIndex(s, i, nil) as? [CFString: Any], let w = p[kCGImagePropertyPixelWidth] as? Int, let h = p[kCGImagePropertyPixelHeight] as? Int, w > 0, h > 0 else { return nil }
        var m = Meta(); m.w = w; m.h = h
        if let o = p[kCGImagePropertyOrientation] as? Int, (1...8).contains(o) { m.orient = o }
        if let e = p[kCGImagePropertyExifDictionary] as? [CFString: Any] {
            m.exposure = e[kCGImagePropertyExifExposureTime] as? Double ?? 0; m.fNumber = e[kCGImagePropertyExifFNumber] as? Double ?? 0
            m.iso = (e[kCGImagePropertyExifISOSpeedRatings] as? [Int])?.first ?? 0
            if let t = e[kCGImagePropertyExifDateTimeOriginal] as? String { m.taken = WallClock.parse(t) }
        }
        return m
    }

    /// Decodes to at most `side` pixels on the longer side, turned the right way up unless `upright` is false. Never enlarges.
    static func decode(_ s: CGImageSource, side: Int, upright: Bool = true) -> CGImage? {
        CGImageSourceCreateThumbnailAtIndex(s, CGImageSourceGetPrimaryImageIndex(s), [
            kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceThumbnailMaxPixelSize: side,
            kCGImageSourceCreateThumbnailWithTransform: upright, kCGImageSourceShouldCacheImmediately: true] as CFDictionary)
    }

    /// Fits inside maxW x maxH pixels (0 = full size).
    static func decode(_ s: CGImageSource, _ m: Meta, maxW: Int, maxH: Int) -> CGImage? {
        let long = Double(max(m.ow, m.oh))
        let k = maxW > 0 ? min(1, min(Double(maxW) / Double(m.ow), Double(maxH) / Double(m.oh))) : 1
        return decode(s, side: max(1, Int((long * k).rounded())))
    }

    /// The small picture the camera stored inside the file, with any letterbox bars cropped off.
    static func embedded(_ s: CGImageSource, _ m: Meta) -> CGImage? {
        guard let t = CGImageSourceCreateThumbnailAtIndex(s, CGImageSourceGetPrimaryImageIndex(s), [
            kCGImageSourceCreateThumbnailFromImageAlways: false, kCGImageSourceCreateThumbnailFromImageIfAbsent: false,
            kCGImageSourceCreateThumbnailWithTransform: true, kCGImageSourceShouldCacheImmediately: true] as CFDictionary) else { return nil }
        let want = Double(m.ow) / Double(m.oh), w = Double(t.width), h = Double(t.height), have = w / h
        if abs(want / have - 1) <= 0.03 { return t }
        let cw = want > have ? w : h * want, ch = want > have ? w / want : h
        return t.cropping(to: CGRect(x: ((w - cw) / 2).rounded(), y: ((h - ch) / 2).rounded(), width: max(1, cw.rounded(.down)), height: max(1, ch.rounded(.down)))) ?? t
    }

    /// Copies an image out at a smaller size, so the big one can be dropped.
    static func shrink(_ i: CGImage, side: Int, orient: Int = 1) -> CGImage? {
        let k = min(1, Double(side) / Double(max(i.width, i.height))), w = max(1, Int(Double(i.width) * k)), h = max(1, Int(Double(i.height) * k)), turned = orient >= 5
        guard let c = CGContext(data: nil, width: turned ? h : w, height: turned ? w : h, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue) else { return nil }
        c.interpolationQuality = .high; let W = CGFloat(w), H = CGFloat(h)
        switch orient {                                     // what "top-left pixel is really at ..." means, in bottom-up coordinates
        case 2: c.translateBy(x: W, y: 0); c.scaleBy(x: -1, y: 1)
        case 3: c.translateBy(x: W, y: H); c.rotate(by: .pi)
        case 4: c.translateBy(x: 0, y: H); c.scaleBy(x: 1, y: -1)
        case 5: c.translateBy(x: H, y: W); c.scaleBy(x: -1, y: 1); c.rotate(by: .pi / 2); c.translateBy(x: -W, y: 0)
        case 6: c.translateBy(x: 0, y: W); c.rotate(by: -.pi / 2)
        case 7: c.scaleBy(x: -1, y: 1); c.rotate(by: .pi / 2)
        case 8: c.translateBy(x: H, y: 0); c.rotate(by: .pi / 2)
        default: break
        }
        c.draw(i, in: CGRect(x: 0, y: 0, width: W, height: H)); return c.makeImage()
    }

    // ---- quality ----

    /// Sharpness is the slope of the crispest edges relative to their own contrast, so soft lighting and blurred backgrounds
    /// are not mistaken for a blurry photo. The frame is split into 12 x 8 tiles and the fifth-sharpest tile is the score.
    static func analyze(_ img: CGImage) -> Quality {
        let w = img.width, h = img.height, n = w * h; var q = Quality(); guard n > 0 else { return q }
        let space = img.colorSpace.flatMap { $0.model == .rgb && $0.supportsOutput ? $0 : nil } ?? CGColorSpace(name: CGColorSpace.sRGB)!
        let px = UnsafeMutablePointer<UInt32>.allocate(capacity: n); defer { px.deallocate() }
        guard let c = CGContext(data: px, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4, space: space, bitmapInfo: CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue) else { return q }
        c.setBlendMode(.copy); c.draw(img, in: CGRect(x: 0, y: 0, width: w, height: h))
        func bytes() -> UnsafeMutablePointer<UInt8> { UnsafeMutablePointer<UInt8>.allocate(capacity: n) }
        let g = bytes(), a = bytes(), hi = bytes(), lo = bytes(); defer { g.deallocate(); a.deallocate(); hi.deallocate(); lo.deallocate() }
        var hist = [Int](repeating: 0, count: 256), sum = 0
        hist.withUnsafeMutableBufferPointer { hs in
            for i in 0..<n { let p = px[i], blue: UInt32 = (p & 255) &* 29, green: UInt32 = ((p >> 8) & 255) &* 150, red: UInt32 = ((p >> 16) & 255) &* 77, v = Int((blue &+ green &+ red) >> 8); g[i] = UInt8(v); hs[v] += 1; sum += v }
        }
        q.mean = Double(sum) / Double(n); q.clip = Double(hist[251...255].reduce(0, +)) / Double(n)
        var t = 255, seen = 0; while t > 0 { seen += hist[t]; if seen >= n / 100 { break }; t -= 1 }; q.p99 = Double(t)
        if w < 64 || h < 64 { q.sharp = 1; return q }

        a.update(from: g, count: n)
        for y in 1..<(h - 1) {
            let r = g + y * w, u = r - w, d = r + w, o = a + y * w
            for x in 1..<(w - 1) {
                let c1 = Int(u[x - 1]) &+ Int(u[x + 1]), c2 = Int(d[x - 1]) &+ Int(d[x + 1]), s1 = Int(u[x]) &+ Int(d[x]), s2 = Int(r[x - 1]) &+ Int(r[x + 1]), sides: Int = (s1 &+ s2) &* 2, mid: Int = Int(r[x]) &* 4
                let all: Int = c1 &+ c2 &+ sides &+ mid &+ 8; o[x] = UInt8(truncatingIfNeeded: all >> 4)
            }
        }
        window9(a, hi, w, h, max: true); window9(a, lo, w, h, max: false)

        var tiles = [Double](repeating: 0, count: 96), bins = [Int](repeating: 0, count: 512)
        for ty in 0..<8 { for tx in 0..<12 {
            for i in 0..<512 { bins[i] = 0 }
            var cnt = 0; let y0 = Swift.max(5, ty * h / 8), y1 = min(h - 5, (ty + 1) * h / 8), x0 = Swift.max(5, tx * w / 12), x1 = min(w - 5, (tx + 1) * w / 12)
            if y1 <= y0 || x1 <= x0 { continue }
            bins.withUnsafeMutableBufferPointer { bn in
                for y in y0..<y1 {
                    let r = a + y * w, u = r - w, d = r + w, hh = hi + y * w, ll = lo + y * w
                    for x in x0..<x1 {
                        let R = Int(hh[x]) &- Int(ll[x]); if R <= 24 { continue }
                        let ul = Int(u[x - 1]), ur = Int(u[x + 1]), dl = Int(d[x - 1]), dr = Int(d[x + 1])
                        let rt = Int(r[x + 1]) &* 2, lt = Int(r[x - 1]) &* 2, up = Int(u[x]) &* 2, dn = Int(d[x]) &* 2
                        let gx: Int = (ur &+ rt &+ dr) &- (ul &+ lt &+ dl), gy: Int = (dl &+ dn &+ dr) &- (ul &+ up &+ ur), sq: Int = gx &* gx &+ gy &* gy
                        let slope = Int(Double(sq).squareRoot() * 128.0 / Double(R)); bn[slope > 511 ? 511 : slope] += 1; cnt += 1
                    }
                }
            }
            if cnt * 400 < (y1 - y0) * (x1 - x0) { continue }
            var left = cnt / 20, k = 511; while k > 0 { left -= bins[k]; if left <= 0 { break }; k -= 1 }
            tiles[ty * 12 + tx] = Double(k) / 1024
        } }
        tiles.sort(); q.sharp = tiles[91]; return q
    }

    /// 9 x 9 sliding maximum or minimum, done as two passes of doubling steps.
    private static func window9(_ src: UnsafePointer<UInt8>, _ a: UnsafeMutablePointer<UInt8>, _ w: Int, _ h: Int, max big: Bool) {
        let n = w * h; a.update(from: src, count: n)
        for unit in [1, w] { for st in [1, 2, 4, 1] {
            let d = st * unit
            if big { for i in 0..<(n - d) { let v = a[i + d]; if v > a[i] { a[i] = v } } } else { for i in 0..<(n - d) { let v = a[i + d]; if v < a[i] { a[i] = v } } }
        } }
        let off = 4 * w + 4; memmove(a + off, a, n - off)   // the window starts at each pixel; shift it so it is centred
    }
}

/// Decides which photos look like throwaways.
enum Judge {
    static let levels = [0.145, 0.155, 0.165, 0.175, 0.185, 0.195, 0.205], standard = 2
    static func problem(_ p: Photo, _ level: Int) -> String? {
        guard let q = p.quality else { return nil }
        if q.p99 < 70 && q.mean < 25 { return "Too dark" }
        if q.clip > 0.5 || q.mean > 238 { return "Blown out" }
        return q.sharp < levels[level] ? "Blurry" : nil
    }
}
