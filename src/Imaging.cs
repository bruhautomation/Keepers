// Reading photo files: headers, embedded previews, fast scaled decoding, sharpness and exposure checks.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Keepers
{
    public class Meta
    {
        public int W, H, Orient = 1, Iso;
        public double Exposure, FNumber;
        public DateTime? Taken;
        public bool HasIcc;
        public long PreviewOff; public int PreviewLen;   // large embedded preview (Sony and others)
        public long ThumbOff; public int ThumbLen;       // small EXIF thumbnail
        public bool Swapped { get { return Orient >= 5; } }
        public int OW { get { return Swapped ? H : W; } }
        public int OH { get { return Swapped ? W : H; } }
    }

    public class Quality { public double Sharp, Mean, Clip, P99; }

    public static class Imaging
    {
        static readonly HashSet<string> Std = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".jpg", ".jpeg", ".png", ".heic", ".heif", ".webp", ".tif", ".tiff", ".bmp" };
        static readonly HashSet<string> Raw = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".arw", ".dng", ".nef", ".cr2", ".cr3", ".raf", ".rw2", ".orf", ".pef", ".srw" };

        public static bool IsRaw(string p) { return Raw.Contains(Path.GetExtension(p)); }
        public static bool IsPhoto(string p) { return Std.Contains(Path.GetExtension(p)) || IsRaw(p); }

        // ---- header parsing ----

        class Tiff
        {
            readonly byte[] b; readonly int o, end; readonly bool le;
            public Tiff(byte[] data, int off, int len) { b = data; o = off; end = Math.Min(len, data.Length); le = off + 1 < end && b[off] == 'I'; }
            public bool Ok(long off, int n) { return off >= 0 && o + off + n <= end; }
            public int U16(long off) { if (!Ok(off, 2)) return 0; long p = o + off; return le ? b[p] | b[p + 1] << 8 : b[p] << 8 | b[p + 1]; }
            public uint U32(long off)
            {
                if (!Ok(off, 4)) return 0; long p = o + off;
                return le ? (uint)(b[p] | b[p + 1] << 8 | b[p + 2] << 16 | b[p + 3] << 24)
                          : (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]);
            }
            public uint Val(long e) { return U16(e + 2) == 3 ? (uint)U16(e + 8) : U32(e + 8); }
            public double Rational(long e) { uint p = U32(e + 8), d = U32(p + 4); return d == 0 ? 0 : U32(p) / (double)d; }
            public string Text(long e)
            {
                int n = (int)Math.Min(U32(e + 4), 64); long p = n <= 4 ? e + 8 : U32(e + 8);
                return Ok(p, n) ? Encoding.ASCII.GetString(b, (int)(o + p), n).TrimEnd('\0', ' ') : "";
            }
            public Dictionary<int, long> Ifd(long off, out long next)
            {
                var d = new Dictionary<int, long>(); next = 0;
                if (off <= 0 || !Ok(off, 2)) return d;
                int n = U16(off); if (n > 1000) return d;
                for (int i = 0; i < n; i++) { long e = off + 2 + i * 12; if (!Ok(e, 12)) return d; d[U16(e)] = e; }
                next = U32(off + 2 + n * 12); return d;
            }
        }

        static void ReadExif(Tiff t, long ifd0, long fileBase, Meta m)
        {
            long next, x, e;
            var d = t.Ifd(ifd0, out next);
            if (d.TryGetValue(0x112, out e)) { int v = (int)t.Val(e); if (v >= 1 && v <= 8) m.Orient = v; }
            if (d.TryGetValue(0x8769, out e))
            {
                var ex = t.Ifd(t.Val(e), out x);
                if (ex.TryGetValue(0x829A, out e)) m.Exposure = t.Rational(e);
                if (ex.TryGetValue(0x829D, out e)) m.FNumber = t.Rational(e);
                if (ex.TryGetValue(0x8827, out e)) m.Iso = (int)t.Val(e);
                DateTime dt;
                if (ex.TryGetValue(0x9003, out e) && DateTime.TryParseExact(t.Text(e), "yyyy:MM:dd HH:mm:ss",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out dt)) m.Taken = dt;
            }
            if (next > 0)
            {
                long a, b; var t1 = t.Ifd(next, out x);
                if (t1.TryGetValue(0x201, out a) && t1.TryGetValue(0x202, out b)) { m.ThumbOff = fileBase + t.Val(a); m.ThumbLen = (int)t.Val(b); }
            }
        }

        /// Parses a JPEG header. `len` is how much of the file is in the buffer (the first 256 KB is plenty).
        public static Meta ParseJpeg(byte[] b, int start, int len)
        {
            if (len - start < 4 || b[start] != 0xFF || b[start + 1] != 0xD8) return null;
            var m = new Meta(); int i = start + 2;
            while (i + 9 < len && b[i] == 0xFF)
            {
                int k = b[i + 1]; if (k == 0xFF) { i++; continue; }
                int n = b[i + 2] << 8 | b[i + 3], p = i + 4;
                if (k == 0xE1 && p + 14 < len && b[p] == 'E' && b[p + 1] == 'x' && b[p + 2] == 'i' && b[p + 3] == 'f')
                { var t = new Tiff(b, p + 6, len); ReadExif(t, t.U32(4), p + 6 - start, m); }
                else if (k == 0xE2 && p + 14 < len && b[p] == 'I' && b[p + 1] == 'C' && b[p + 2] == 'C') m.HasIcc = true;
                else if (k == 0xE2 && p + 14 < len && b[p] == 'M' && b[p + 1] == 'P' && b[p + 2] == 'F')
                {
                    var t = new Tiff(b, p + 4, len); long x, e; var d = t.Ifd(t.U32(4), out x);
                    if (d.TryGetValue(0xB002, out e))
                    {
                        long tab = t.U32(e + 8); int cnt = (int)(t.U32(e + 4) / 16);
                        for (int j = 1; j < cnt && j < 6; j++)
                        {
                            uint size = t.U32(tab + j * 16 + 4), off = t.U32(tab + j * 16 + 8), type = t.U32(tab + j * 16) & 0xFFFFFF;
                            if ((type & 0xFF0000) == 0x010000 && off > 0 && size > m.PreviewLen && size < 8000000) { m.PreviewOff = p + 4 - start + off; m.PreviewLen = (int)size; }
                        }
                    }
                }
                else if (k >= 0xC0 && k <= 0xCF && k != 0xC4 && k != 0xC8 && k != 0xCC)
                { m.H = b[p + 1] << 8 | b[p + 2]; m.W = b[p + 3] << 8 | b[p + 4]; return m; }
                else if (k == 0xDA) break;
                i += 2 + n;
            }
            return m.W > 0 ? m : null;
        }

        /// RAW files carry a finished JPEG inside. Finds the largest one that is a normal 8-bit JPEG.
        static bool FindRawPreview(byte[] b, int len, out int off, out int size, out Meta meta)
        {
            off = size = 0; meta = null;
            if (len < 16 || !(b[0] == 'I' && b[1] == 'I' || b[0] == 'M' && b[1] == 'M')) return false;
            var t = new Tiff(b, 0, len); var m = new Meta(); ReadExif(t, t.U32(4), 0, m);
            var todo = new Queue<long>(); var seen = new HashSet<long>(); todo.Enqueue(t.U32(4));
            while (todo.Count > 0 && seen.Count < 24)
            {
                long at = todo.Dequeue(); if (at <= 0 || !seen.Add(at)) continue;
                long next, e, e2; var d = t.Ifd(at, out next); if (next > 0) todo.Enqueue(next);
                if (d.TryGetValue(0x14A, out e))
                {
                    uint c = t.U32(e + 4); if (c == 1) todo.Enqueue(t.U32(e + 8));
                    else for (uint i = 0; i < c && i < 8; i++) todo.Enqueue(t.U32(t.U32(e + 8) + i * 4));
                }
                long o = 0, n = 0;
                if (d.TryGetValue(0x201, out e) && d.TryGetValue(0x202, out e2)) { o = t.Val(e); n = t.Val(e2); }
                else if (d.TryGetValue(0x111, out e) && d.TryGetValue(0x117, out e2) && t.U32(e + 4) == 1) { o = t.Val(e); n = t.Val(e2); }
                if (n <= size || o <= 0 || o + n > len) continue;
                var pm = ParseJpeg(b, (int)o, (int)(o + n));
                if (pm == null || pm.W < 600 || b[o + 2] == 0xFF && b[o + 3] == 0xC3) continue;
                off = (int)o; size = (int)n; m.W = pm.W; m.H = pm.H;
            }
            if (size == 0) return false;
            meta = m; return true;
        }

        // ---- decoding ----

        static BitmapSource Load(byte[] b, int off, int len, int pw, bool keepProfile)
        {
            var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = keepProfile ? BitmapCreateOptions.None : BitmapCreateOptions.IgnoreColorProfile;
            if (pw > 0) bi.DecodePixelWidth = pw;
            bi.StreamSource = new MemoryStream(b, off, len, false); bi.EndInit(); return bi;
        }

        /// Applies the camera orientation and copies the pixels out, so the compressed file data is not kept alive.
        static BitmapSource Finish(BitmapSource s, int orient)
        {
            if (s.Format != PixelFormats.Bgr32) s = new FormatConvertedBitmap(s, PixelFormats.Bgr32, null, 0);
            int w = s.PixelWidth, h = s.PixelHeight; var src = new int[w * h]; s.CopyPixels(src, w * 4, 0);
            if (orient > 1) src = Rotate(src, ref w, ref h, orient);
            var r = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, src, w * 4); r.Freeze(); return r;
        }

        static int[] Rotate(int[] s, ref int w, ref int h, int o)
        {
            int nw = o >= 5 ? h : w, nh = o >= 5 ? w : h; var d = new int[s.Length];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int sx, sy;
                    switch (o)
                    {
                        case 2: sx = w - 1 - x; sy = y; break;
                        case 3: sx = w - 1 - x; sy = h - 1 - y; break;
                        case 4: sx = x; sy = h - 1 - y; break;
                        case 5: sx = y; sy = x; break;
                        case 6: sx = y; sy = h - 1 - x; break;
                        case 7: sx = w - 1 - y; sy = h - 1 - x; break;
                        default: sx = w - 1 - y; sy = x; break;   // 8
                    }
                    d[y * nw + x] = s[sy * w + sx];
                }
            w = nw; h = nh; return d;
        }

        /// Decodes a whole file to fit inside maxW x maxH pixels (0 = full size). Never enlarges.
        public static BitmapSource Decode(string path, byte[] b, int len, int maxW, int maxH, out Meta meta)
        { var s = DecodeUnrotated(path, b, len, maxW, maxH, out meta); return Finish(s, meta.Orient); }

        /// Same, but still in sensor orientation and not copied out; for checks that run and then drop it.
        public static BitmapSource DecodeUnrotated(string path, byte[] b, int len, int maxW, int maxH, out Meta meta)
        {
            Meta m; int off = 0, size = len; bool prof;
            if (IsRaw(path))
            {
                if (maxW > 0 && FindRawPreview(b, len, out off, out size, out m)) prof = false;
                else { m = Probe(b, len); off = 0; size = len; prof = true; }
            }
            else { m = ParseJpeg(b, 0, Math.Min(len, 1 << 20)); if (m == null) { m = Probe(b, len); prof = true; } else prof = m.HasIcc; }
            double k = maxW > 0 ? Math.Min(1, Math.Min(maxW / (double)m.OW, maxH / (double)m.OH)) : 1;
            meta = m;
            return Load(b, off, size, k < 1 ? Math.Max(1, (int)Math.Round(m.W * k)) : 0, prof);
        }

        static Meta Probe(byte[] b, int len)
        {
            var m = new Meta();
            var f = BitmapDecoder.Create(new MemoryStream(b, 0, len, false), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            m.W = f.PixelWidth; m.H = f.PixelHeight;
            // The Windows HEIF and RAW decoders already rotate the pixels, so orientation is only read for other formats.
            string ext = null; try { ext = f.Decoder.CodecInfo.FileExtensions.ToLowerInvariant(); } catch { }
            bool selfRotates = ext != null && (ext.Contains(".heic") || ext.Contains(".dng") || ext.Contains(".arw"));
            try
            {
                var md = f.Metadata as BitmapMetadata;
                if (md != null)
                {
                    if (!selfRotates) { object o = md.GetQuery("System.Photo.Orientation"); if (o != null) m.Orient = Convert.ToInt32(o); }
                    DateTime dt; if (md.DateTaken != null && DateTime.TryParse(md.DateTaken, out dt)) m.Taken = dt;
                    object v = md.GetQuery("System.Photo.ISOSpeed"); if (v != null) m.Iso = Convert.ToInt32(v);
                    v = md.GetQuery("System.Photo.ExposureTime"); if (v != null) m.Exposure = Convert.ToDouble(v);
                    v = md.GetQuery("System.Photo.FNumber"); if (v != null) m.FNumber = Convert.ToDouble(v);
                }
            }
            catch { }
            return m;
        }

        /// Decodes an embedded JPEG (preview or thumbnail), rotated, with any letterbox bars cropped off.
        public static BitmapSource DecodeEmbedded(byte[] b, int off, int len, Meta m)
        {
            BitmapSource s = Load(b, off, len, 0, false);
            double want = m.W / (double)m.H, have = s.PixelWidth / (double)s.PixelHeight;
            if (Math.Abs(want / have - 1) > 0.03)
            {
                int w = s.PixelWidth, h = s.PixelHeight, cw = w, ch = h;
                if (want > have) ch = Math.Max(1, (int)(w / want)); else cw = Math.Max(1, (int)(h * want));
                s = new CroppedBitmap(s, new Int32Rect((w - cw) / 2, (h - ch) / 2, cw, ch));
            }
            return Finish(s, m.Orient);
        }

        public static byte[] MakeThumb(BitmapSource s, int maxSide, int orient)
        {
            double k = Math.Min(1, maxSide / (double)Math.Max(s.PixelWidth, s.PixelHeight));
            if (k < 1) { var t = new TransformedBitmap(s, new ScaleTransform(k, k)); s = t; }
            s = Finish(s, orient);
            var e = new JpegBitmapEncoder(); e.QualityLevel = 86; e.Frames.Add(BitmapFrame.Create(s));
            using (var ms = new MemoryStream()) { e.Save(ms); return ms.ToArray(); }
        }

        public static BitmapSource FromJpeg(byte[] b) { var s = Load(b, 0, b.Length, 0, false); return Finish(s, 1); }

        // ---- quality ----

        /// Sharpness is the slope of the crispest edges relative to their own contrast, so soft lighting and
        /// blurred backgrounds are not mistaken for a blurry photo. The frame is split into 12 x 8 tiles and the
        /// fifth-sharpest tile is the score: around 0.14 is badly blurred, above 0.20 is crisp (at 3000 px wide).
        [ThreadStatic] static int[] bufPx; [ThreadStatic] static byte[] bufG, bufA, bufHi, bufLo;   // reused: these are megabytes each
        static byte[] Buf(ref byte[] b, int n) { if (b == null || b.Length < n) b = new byte[n]; return b; }
        public static void DropBuffers() { bufPx = null; bufG = bufA = bufHi = bufLo = null; }
        public static unsafe Quality Analyze(BitmapSource s)
        {
            if (s.Format != PixelFormats.Bgr32) s = new FormatConvertedBitmap(s, PixelFormats.Bgr32, null, 0);
            int w = s.PixelWidth, h = s.PixelHeight, n = w * h;
            if (bufPx == null || bufPx.Length < n) bufPx = new int[n]; var px = bufPx; s.CopyPixels(px, w * 4, 0);
            var g = Buf(ref bufG, n); var hist = new long[256]; long sum = 0;
            for (int i = 0; i < n; i++)
            {
                int p = px[i]; int v = ((p & 255) * 29 + (p >> 8 & 255) * 150 + (p >> 16 & 255) * 77) >> 8;
                g[i] = (byte)v; hist[v]++; sum += v;
            }
            var q = new Quality { Mean = sum / (double)n };
            long c = 0; for (int i = 251; i < 256; i++) c += hist[i]; q.Clip = c / (double)n;
            c = 0; int t = 255; while (t > 0 && (c += hist[t]) < n / 100) t--; q.P99 = t;
            if (w < 64 || h < 64) { q.Sharp = 1; return q; }

            var a = Buf(ref bufA, n);
            fixed (byte* G = g, A = a)
            {
                for (int y = 1; y < h - 1; y++)
                {
                    byte* r = G + y * w, u = r - w, d = r + w, o = A + y * w;
                    for (int x = 1; x < w - 1; x++)
                        o[x] = (byte)((u[x - 1] + u[x + 1] + d[x - 1] + d[x + 1] + 2 * (u[x] + d[x] + r[x - 1] + r[x + 1]) + 4 * r[x] + 8) >> 4);
                    o[0] = r[0]; o[w - 1] = r[w - 1];
                }
                Buffer.BlockCopy(g, 0, a, 0, w); Buffer.BlockCopy(g, n - w, a, n - w, w);
            }
            var hi = Window9(a, Buf(ref bufHi, n), w, h, true); var lo = Window9(a, Buf(ref bufLo, n), w, h, false);

            var tiles = new double[96]; var bins = new int[512];
            fixed (byte* A = a, H = hi, L = lo)
            {
                for (int ty = 0; ty < 8; ty++)
                    for (int tx = 0; tx < 12; tx++)
                    {
                        Array.Clear(bins, 0, 512); int cnt = 0;
                        int y0 = Math.Max(5, ty * h / 8), y1 = Math.Min(h - 5, (ty + 1) * h / 8), x0 = Math.Max(5, tx * w / 12), x1 = Math.Min(w - 5, (tx + 1) * w / 12);
                        for (int y = y0; y < y1; y++)
                        {
                            byte* r = A + y * w, u = r - w, d = r + w, hh = H + y * w, ll = L + y * w;
                            for (int x = x0; x < x1; x++)
                            {
                                int R = hh[x] - ll[x]; if (R <= 24) continue;
                                int gx = u[x + 1] + 2 * r[x + 1] + d[x + 1] - u[x - 1] - 2 * r[x - 1] - d[x - 1];
                                int gy = d[x - 1] + 2 * d[x] + d[x + 1] - u[x - 1] - 2 * u[x] - u[x + 1];
                                int b = (int)(Math.Sqrt(gx * gx + gy * gy) * 128 / R);   // slope/8/R, in 1/1024ths
                                bins[b > 511 ? 511 : b]++; cnt++;
                            }
                        }
                        if (cnt * 400L < (long)(y1 - y0) * (x1 - x0)) continue;
                        int left = cnt / 20, k = 511; while (k > 0 && (left -= bins[k]) > 0) k--;
                        tiles[ty * 12 + tx] = k / 1024.0;
                    }
            }
            Array.Sort(tiles); q.Sharp = tiles[91]; return q;
        }

        /// 9 x 9 sliding maximum or minimum, done as two passes of doubling steps.
        static unsafe byte[] Window9(byte[] src, byte[] a, int w, int h, bool max)
        {
            int n = w * h;
            int[] steps = { 1, 2, 4, 1 };
            Buffer.BlockCopy(src, 0, a, 0, n);
            for (int pass = 0; pass < 2; pass++)
            {
                int unit = pass == 0 ? 1 : w;
                foreach (int st in steps)
                {
                    int d = st * unit, lim = n - d;
                    fixed (byte* p = a) for (int i = 0; i < lim; i++) { byte v = p[i + d]; if (max ? v > p[i] : v < p[i]) p[i] = v; }
                }
            }
            // The window now starts at each pixel; shift it so that it is centred.
            int off = 4 * w + 4; Buffer.BlockCopy(a, 0, a, off, n - off); return a;
        }
    }
}
