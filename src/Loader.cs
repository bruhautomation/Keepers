// Getting pixels on screen quickly: read-ahead around the current photo, plus a background pass over the folder.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Keepers
{
    /// Hard drives slow to a crawl when several threads read at once, so one thread reads (nearest photo first)
    /// and several decode.
    public class Loader
    {
        const int Ahead = 10, Behind = 4;
        public static volatile bool Reading, Hungry;   // using the disk now; still filling the read-ahead
        readonly object gate = new object();
        readonly Dictionary<Photo, BitmapSource> full = new Dictionary<Photo, BitmapSource>(), quick = new Dictionary<Photo, BitmapSource>();
        readonly HashSet<Photo> busy = new HashSet<Photo>(), quickBusy = new HashSet<Photo>(), noQuick = new HashSet<Photo>();
        readonly SemaphoreSlim slots = new SemaphoreSlim(Math.Max(2, Math.Min(6, Environment.ProcessorCount / 2)));
        List<Photo> list = new List<Photo>(); int index = -1, dir = 1, w, h, gen; bool pair; readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); long lastMove, gap = 9999;
        public event Action<Photo> Ready;   // raised on a worker thread

        public Loader() { new Thread(Loop) { IsBackground = true, Name = "read", Priority = ThreadPriority.AboveNormal }.Start(); }

        public void Focus(List<Photo> photos, int at, int direction, int pxW, int pxH, bool showPair = false)
        {
            lock (gate)
            {
                if (pxW != w || pxH != h) { full.Clear(); w = pxW; h = pxH; gen++; }
                if (index != at) { gap = clock.ElapsedMilliseconds - lastMove; lastMove += gap; }
                pair = showPair; list = photos; index = at; dir = direction < 0 ? -1 : 1;
                var keep = new HashSet<Photo>(Order());
                foreach (var p in full.Keys.Where(p => !keep.Contains(p)).ToList()) full.Remove(p);
                foreach (var p in quick.Keys.Where(p => !keep.Contains(p)).ToList()) quick.Remove(p);
                Monitor.PulseAll(gate);
            }
        }
        public BitmapSource Get(Photo p, out bool isFull)
        {
            lock (gate) { BitmapSource b; isFull = full.TryGetValue(p, out b); if (!isFull) quick.TryGetValue(p, out b); return b; }
        }
        IEnumerable<Photo> Order()
        {
            if (index < 0 || index >= list.Count) yield break;
            yield return list[index];
            for (int i = 1; i <= Ahead; i++)
            {
                int a = index + i * dir; if (a >= 0 && a < list.Count) yield return list[a];
                if (i % 2 == 1 && i / 2 < Behind) { a = index - (i / 2 + 1) * dir; if (a >= 0 && a < list.Count) yield return list[a]; }
            }
        }
        bool Fast { get { return gap < 200 && clock.ElapsedMilliseconds - lastMove < 200; } }
        bool NeedsFull(Photo p) { return !p.Failed && !full.ContainsKey(p) && !busy.Contains(p); }
        bool NeedsQuick(Photo p) { return NeedsFull(p) && !quick.ContainsKey(p) && !quickBusy.Contains(p) && !noQuick.Contains(p); }
        /// What to read next. While flipping fast, the small previews of the coming photos come first; otherwise full quality does.
        Photo Next(out bool wantQuick)
        {
            wantQuick = true; if (index < 0 || index >= list.Count) return null; var c = list[index]; if (NeedsQuick(c)) return c;
            bool fast = Fast; if (!fast && NeedsFull(c)) { wantQuick = false; return c; }
            if (pair && index > 0) { var l = list[index - 1]; if (NeedsQuick(l)) return l; if (!fast && NeedsFull(l)) { wantQuick = false; return l; } }
            for (int i = 1; i <= (fast ? Ahead : 2); i++) { int a = index + i * dir; if (a >= 0 && a < list.Count && NeedsQuick(list[a])) return list[a]; }
            wantQuick = false; foreach (var p in Order()) if (NeedsFull(p)) return p; return null;
        }
        bool IsCurrent(Photo p) { return index >= 0 && index < list.Count && list[index] == p; }
        bool Stale(Photo p)
        {
            lock (gate) { if (IsCurrent(p) || index < 0 || index >= list.Count) return false; var c = list[index]; return Fast ? NeedsQuick(c) : NeedsFull(c); }
        }

        void Loop()
        {
            while (true)
            {
                Photo p; bool wantQuick; int W, H, g;
                lock (gate)
                {
                    while ((p = Next(out wantQuick)) == null) { Hungry = false; Monitor.Wait(gate); }
                    Hungry = true; (wantQuick ? quickBusy : busy).Add(p); W = w; H = h; g = gen;
                }
                bool handed = false;
                try
                {
                    Reading = true; byte[] data;
                    using (var f = Files.Open(p))
                    {
                        if (wantQuick)
                        {
                            var pb = Files.PreviewBytes(f, p); Reading = false; handed = true;
                            if (pb == null) { lock (gate) { noQuick.Add(p); quickBusy.Remove(p); } continue; }
                            Task.Run(delegate
                            {
                                BitmapSource q = null; try { q = Imaging.DecodeEmbedded(pb, 0, pb.Length, p.Meta); } catch (Exception) { }
                                lock (gate) { quickBusy.Remove(p); if (q == null) noQuick.Add(p); else if (Order().Contains(p)) quick[p] = q; Monitor.PulseAll(gate); }
                                Raise(p);
                            });
                            continue;
                        }
                        data = Files.ReadAll(f, () => Stale(p));
                    }
                    Reading = false;
                    if (data != null)
                    {
                        bool cur; lock (gate) cur = IsCurrent(p);
                        if (!cur) slots.Wait();
                        handed = true;
                        Task.Factory.StartNew(delegate
                        {
                            try
                            {
                                Meta m; var b = Imaging.Decode(p.Path, data, data.Length, W, H, out m); if (p.Meta == null || p.Meta.W != m.W) p.Meta = m;
                                lock (gate) if (g == gen && Order().Contains(p)) { full[p] = b; quick.Remove(p); }
                            }
                            catch (Exception) { p.Failed = true; }
                            finally { if (!cur) slots.Release(); lock (gate) { busy.Remove(p); Monitor.PulseAll(gate); } Raise(p); }
                        }, CancellationToken.None, TaskCreationOptions.PreferFairness, TaskScheduler.Default);
                    }
                }
                catch (Exception) { p.Failed = true; Raise(p); }
                finally { Reading = false; if (!handed) lock (gate) { busy.Remove(p); quickBusy.Remove(p); } }
            }
        }
        int decoded;
        void Raise(Photo p)
        {
            var r = Ready; if (r != null) r(p);
            if (Interlocked.Increment(ref decoded) % 10 == 0) GC.Collect(2, GCCollectionMode.Forced, false);   // runs alongside; frees dropped pictures promptly
        }

        /// Full-resolution pixels for checking focus at 100%.
        public static void LoadBig(Photo p, Action<BitmapSource> done)
        {
            Task.Run(delegate
            {
                try
                {
                    byte[] d; using (var f = Files.Open(p)) d = Files.ReadAll(f, null);
                    Meta m; done(Imaging.Decode(p.Path, d, d.Length, 0, 0, out m));
                }
                catch (Exception) { done(null); }
            });
        }
    }

    public static class Files
    {
        /// Photos can be moved into Selected at any moment, so a failed open is retried at the photo's new place.
        public static FileStream Open(Photo p)
        {
            for (int i = 0; ; i++) { string at = p.Path; try { return Open(at); } catch (IOException) { if (i > 3) throw; Thread.Sleep(15); } }
        }
        static FileStream Open(string p) { return new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan); }

        public static bool PretendHardDrive;   // tests only: 12 ms per seek, 150 MB/s, one reader at a time
        static readonly object platter = new object();
        static int Fill(FileStream f, byte[] b, int off, int n)
        {
            if (PretendHardDrive) lock (platter) { var t = System.Diagnostics.Stopwatch.StartNew(); double ms = n / 150000.0 + (off == 0 ? 12 : 0); while (t.Elapsed.TotalMilliseconds < ms) Thread.SpinWait(50); }
            int got = 0; while (got < n) { int r = f.Read(b, off + got, n - got); if (r <= 0) break; got += r; } return got; }

        /// Reads the file in 1 MB pieces; `between` may wait, or return true to give up.
        public static byte[] ReadAll(FileStream f, Func<bool> between)
        {
            f.Position = 0; var b = new byte[f.Length]; int off = 0;
            while (off < b.Length)
            {
                if (between != null && between()) return null;
                int n = Fill(f, b, off, Math.Min(1 << 20, b.Length - off)); if (n == 0) throw new EndOfStreamException(); off += n;
            }
            return b;
        }
        static byte[] Head(FileStream f, Photo p)
        {
            f.Position = 0; var h = new byte[(int)Math.Min(f.Length, 1 << 18)]; int n = Fill(f, h, 0, h.Length);
            if (p.Meta == null) p.Meta = Imaging.ParseJpeg(h, 0, n); return h;
        }
        /// The ~1600 px preview that many cameras store inside each JPG: far quicker than decoding 24 megapixels.
        public static byte[] PreviewBytes(FileStream f, Photo p)
        {
            if (Imaging.IsRaw(p.Name)) return null; if (p.Meta == null) Head(f, p);
            var m = p.Meta; if (m == null || m.PreviewLen == 0 || m.PreviewOff + m.PreviewLen > f.Length) return null;
            var b = new byte[m.PreviewLen]; f.Position = m.PreviewOff; Fill(f, b, 0, b.Length); return b[0] == 0xFF && b[1] == 0xD8 ? b : null;
        }
        public static void SmallThumb(FileStream f, Photo p)
        {
            try
            {
                var h = Head(f, p); var m = p.Meta;
                if (m == null || m.ThumbLen < 100 || m.ThumbOff + m.ThumbLen > h.Length || p.Thumb != null) return;
                p.Thumb = Imaging.MakeThumb(Imaging.DecodeEmbedded(h, (int)m.ThumbOff, m.ThumbLen, m), 480, 1);
            }
            catch (Exception) { }
        }
    }

    /// Walks the whole folder in the background: first a quick pass for headers and tiny thumbnails, then a full pass
    /// for good thumbnails and the blur / exposure checks. Steps aside whenever the viewer needs the disk.
    public class Scanner
    {
        class Job { public Photo P; public byte[] Data; }
        readonly Library lib; volatile bool stop; int done, working;
        readonly BlockingCollection<Job> jobs = new BlockingCollection<Job>(3);
        public int Done { get { return done; } }
        public int Total { get { return lib.Photos.Count; } }
        public bool Finished { get { return done >= Total; } }
        public event Action<Photo> Updated;   // raised on a worker thread

        public Scanner(Library l) { lib = l; }
        public volatile bool HeadersDone;
        public void Start(int from)
        {
            var order = lib.Photos.Skip(from).Concat(lib.Photos.Take(from)).ToList();
            new Thread(() => ReadLoop(order)) { IsBackground = true, Name = "scan", Priority = ThreadPriority.BelowNormal }.Start();
            int n = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 3));
            working = n; for (int i = 0; i < n; i++) new Thread(Work) { IsBackground = true, Name = "check", Priority = ThreadPriority.BelowNormal }.Start();
        }
        public void Stop() { stop = true; }
        bool Yield() { while (Loader.Reading && !stop) Thread.Sleep(3); return stop; }
        bool YieldMore() { while ((Loader.Reading || Loader.Hungry) && !stop) Thread.Sleep(3); return stop; }

        void ReadLoop(List<Photo> order)
        {
            foreach (var p in order)
            {
                if (Yield()) break;
                if (Imaging.IsRaw(p.Name)) continue;
                try { using (var f = Files.Open(p)) Files.SmallThumb(f, p); Raise(p); } catch (Exception) { }
            }
            HeadersDone = true;
            foreach (var p in order)
            {
                if (YieldMore()) break;
                try
                {
                    using (var f = Files.Open(p))
                    {
                        if (p.Quality != null)
                        {
                            var pb = Files.PreviewBytes(f, p);
                            if (pb != null) { p.Thumb = Imaging.MakeThumb(Imaging.DecodeEmbedded(pb, 0, pb.Length, p.Meta), 480, 1); p.ThumbGood = true; Interlocked.Increment(ref done); Raise(p); continue; }
                        }
                        var d = Files.ReadAll(f, YieldMore); if (d == null) break;
                        jobs.Add(new Job { P = p, Data = d });
                    }
                }
                catch (Exception) { p.Failed = true; Interlocked.Increment(ref done); Raise(p); }
            }
            jobs.CompleteAdding();
        }
        void Work()
        {
            foreach (var j in jobs.GetConsumingEnumerable())
            {
                if (stop) continue;
                try
                {
                    Meta m; bool check = j.P.Quality == null; int side = check ? 3000 : 1000;
                    var s = Imaging.DecodeUnrotated(j.P.Path, j.Data, j.Data.Length, side, side, out m); s.Freeze();
                    if (j.P.Meta == null || j.P.Meta.W != m.W) j.P.Meta = m;
                    j.P.Thumb = Imaging.MakeThumb(s, 480, m.Orient); j.P.ThumbGood = true;
                    if (check) j.P.Quality = Imaging.Analyze(s);
                }
                catch (Exception) { j.P.Failed = true; }
                j.Data = null; int k = Interlocked.Increment(ref done); Raise(j.P);
                if (k % 24 == 0) GC.Collect(2, GCCollectionMode.Forced, false);   // big buffers otherwise pile up between collections
            }
            Imaging.DropBuffers();
            if (Interlocked.Decrement(ref working) == 0) { System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
        }
        void Raise(Photo p) { var u = Updated; if (u != null && !stop) u(p); }
    }

    /// Decides which photos look like throwaways.
    public static class Judge
    {
        static readonly double[] Levels = { 0.145, 0.155, 0.165, 0.175, 0.185, 0.195, 0.205 };
        public const int Default = 2; public static int Max { get { return Levels.Length - 1; } }
        /// Returns null if the photo looks fine (or is not checked yet).
        public static string Problem(Photo p, int level)
        {
            var q = p.Quality; if (q == null) return null;
            if (q.P99 < 70 && q.Mean < 25) return "Too dark";
            if (q.Clip > 0.5 || q.Mean > 238) return "Blown out";
            return q.Sharp < Levels[level] ? "Blurry" : null;
        }
    }
}
