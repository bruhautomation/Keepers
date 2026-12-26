// Test runner. Works on scratch copies only:  KeepersTest.exe lib|img|ui|speed <folder> [output folder]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Keepers
{
    public static class Tests
    {
        static int bad;
        static void Is(bool ok, string what) { Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what); if (!ok) bad++; }

        [STAThread]
        public static int Main(string[] a)
        {
            ThreadPool.SetMinThreads(16, 8);
            if (a[0] == "lib") Lib(a[1]); else if (a[0] == "img") Img(a[1]); else if (a[0] == "ui") Ui(a[1], a[2]); else if (a[0] == "pictures") Pictures(a[1], a[2]); else if (a[0] == "speed") { Files.PretendHardDrive = a.Length > 2; Speed(a[1]); }
            Console.WriteLine(bad == 0 ? "PASS " + a[0] : bad + " FAILED in " + a[0]); return bad;
        }

        static void Lib(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
            for (int i = 1; i <= 12; i++) File.WriteAllBytes(Path.Combine(dir, "P" + i + ".JPG"), Enumerable.Repeat((byte)i, 5000 + i).ToArray());
            File.WriteAllText(Path.Combine(dir, "P3.ARW"), "raw"); File.WriteAllText(Path.Combine(dir, "Q.ARW"), "raw"); File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
            Func<string> print = () => string.Join(";", new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories).Where(f => !f.Name.StartsWith(".keepers")).OrderBy(f => f.Name).Select(f => f.Name + f.Length + f.LastWriteTimeUtc.Ticks + "-" + File.ReadAllBytes(f.FullName).Sum(x => (long)x))); string before = print();
            for (int i = 1; i <= 12; i++) File.SetLastWriteTime(Path.Combine(dir, "P" + i + ".JPG"), new DateTime(2026, 1, 1).AddMinutes(i == 12 ? 0 : i)); before = print();
            var L = new Library(dir, Order.Name); var P = L.Photos; int mv, bk; Func<string, bool> inSel = n => File.Exists(Path.Combine(dir, "Selected", n)), inMain = n => File.Exists(Path.Combine(dir, n)); Action<int, Mark> mark = (i, m) => L.Apply(new[] { P[i] }, m, null, View.All, P[i], "");
            Is(P.Count == 13, "13 photos (RAW+JPG pair shown once, text file ignored)"); Is(P[1].Name == "P2.JPG" && P[9].Name == "P10.JPG", "natural name order"); Is(P[2].HasRaw, "pair flagged");
            Func<string> names = () => string.Join(" ", L.Photos.Take(3).Select(x => x.Name)); L.Sort(Order.Oldest); Is(names() == "P12.JPG P1.JPG P2.JPG", "oldest first: " + names()); L.Sort(Order.Newest); Is(L.Photos[1].Name == "P11.JPG" && L.Photos[12].Name == "P12.JPG", "newest first"); Is(!L.Sort(Order.Newest), "sorting again changes nothing");
            P[6].Score = 5; P[7].Score = 3; L.Sort(Order.BestScore); Is(L.Photos[0] == P[6] && L.Photos[1] == P[7], "best score first"); P[6].Score = P[7].Score = 0; L.Sort(Order.Name); Is(L.Photos.SequenceEqual(P) && L.Photos.Select(x => x.Place).SequenceEqual(Enumerable.Range(0, 13)), "back to name order");
            P[2].SavedTaken = new DateTime(2020, 5, 5, 1, 2, 3); L.Save(); Is(new Library(dir, Order.Oldest).Photos[0].Name == "P3.JPG", "photo dates are remembered"); P[2].SavedTaken = null;
            mark(0, Mark.Selected); mark(1, Mark.Selected); mark(2, Mark.Selected); mark(3, Mark.Discarded); Is(!Directory.Exists(L.SelectedFolder) && L.Pending == 3, "selecting moves nothing yet");
            L.Undo(); Is(P[3].Mark == Mark.None, "undo discard"); L.Undo(); Is(P[2].Mark == Mark.None && L.Pending == 2, "undo select"); L.Redo(); L.Redo(); Is(L.Pending == 3 && P[3].Mark == Mark.Discarded, "redo"); Is(L.InView(View.Selected, 0).Count == 3 && L.InView(View.Unselected, 0).Count == 9 && L.InView(View.All, 0).Count == 12 && L.InView(View.Discarded, 0).Count == 1, "Selected + Not selected = All, discarded apart");
            L.Save(); var R = new Library(dir, Order.Name); Is(R.Pending == 3 && R.Count(Mark.Discarded) == 1, "unmoved picks are remembered after quitting");
            Is(L.Finish(out mv, out bk) == null && mv == 3 && bk == 0, "finish moves 3"); Is(inSel("P1.JPG") && !inMain("P1.JPG") && inSel("P2.JPG") && inSel("P3.JPG"), "selected are in Selected and gone from the main folder"); Is(inMain("P4.JPG") && Enumerable.Range(5, 8).All(i => inMain("P" + i + ".JPG")), "discarded and all others stay in the main folder"); Is(inMain("P3.ARW") && !inSel("P3.ARW"), "RAW partner stays");
            Is(print() == before, "every file still exists, same contents and dates"); R = new Library(dir, Order.Name); Is(R.Photos.Count == 13 && R.Count(Mark.Selected) == 3 && R.Pending == 0 && R.Count(Mark.Discarded) == 1, "reopening shows the same 13 photos, 3 selected");
            while (P[2].Mark == Mark.Selected) L.Undo(); Is(L.Pending == 1, "undo still works after finishing"); L.Finish(out mv, out bk); Is(bk == 1 && inMain("P3.JPG") && !inSel("P3.JPG"), "finishing again moves it back");
            L.Apply(P.Skip(6).Take(4), Mark.Discarded, null, View.All, P[6], ""); Is(L.Count(Mark.Discarded) == 4, "bulk discard"); L.Undo(); Is(L.Count(Mark.Discarded) == 0, "one undo restores the whole batch");
            L.Apply(new[] { P[0] }, null, 4, View.All, P[0], ""); L.Apply(new[] { P[0] }, null, 5, View.All, P[0], ""); L.Undo(); Is(P[0].Score == 4, "undo restores previous score"); Is(L.InView(View.All, 4).Count == 1, "score filter"); Is(L.Apply(new[] { P[0] }, null, 4, View.All, P[0], "") == null, "no-op adds no undo step");
            L.LastPhoto = "P7.JPG"; L.Save(); R = new Library(dir, Order.Name); Is(R.Photos[0].Score == 4 && R.LastPhoto == "P7.JPG", "score of a moved photo and last place remembered");
            File.WriteAllText(Path.Combine(L.SelectedFolder, "P12.JPG"), "someone else's"); mark(11, Mark.Selected); mark(10, Mark.Selected); var err = L.Finish(out mv, out bk); Is(err != null && mv == 1 && inMain("P12.JPG") && File.ReadAllText(Path.Combine(L.SelectedFolder, "P12.JPG")) == "someone else's", "name clash: nothing overwritten, the rest still move: " + err);
            R = new Library(dir, Order.Name); Is(R.Photos.Count(p => p.Name == "P12.JPG") == 2, "both files with the same name are listed");
            using (File.Open(P[4].Path, FileMode.Open, FileAccess.Read, FileShare.None)) { mark(4, Mark.Selected); err = L.Finish(out mv, out bk); Is(err != null && inMain("P5.JPG") && P[4].Pending, "a locked file stays put and stays pending"); }
            File.Move(Path.Combine(L.SelectedFolder, "P1.JPG"), Path.Combine(dir, "P1.JPG")); R = new Library(dir, Order.Name); Is(R.Photos[0].Score == 4 && R.Photos[0].Mark == Mark.None, "file moved by hand in Explorer: score kept, place trusted");
            var fi = new FileInfo(Path.Combine(dir, ".keepers")); fi.Attributes = FileAttributes.Normal; File.WriteAllText(fi.FullName, "junk\n\tx\ty\nP1.JPG\tq\tw\te\tr"); Is(new Library(dir, Order.Name).Photos.Count == 14, "damaged state file is survivable");
        }

        static void Img(string dir)
        {
            foreach (var f in Directory.GetFiles(dir).Where(Imaging.IsPhoto))
            {
                var d = File.ReadAllBytes(f); Meta m; var w = Stopwatch.StartNew();
                try
                {
                    var b = Imaging.Decode(f, d, d.Length, 1600, 1000, out m); long t = w.ElapsedMilliseconds; w.Restart(); var q = Imaging.Analyze(Imaging.DecodeUnrotated(f, d, d.Length, 3000, 3000, out m)); long t2 = w.ElapsedMilliseconds;
                    Console.WriteLine("  {0,-26} {1}x{2} o{3} icc={4} -> {5}x{6} {7} ms | check {8} ms sharp {9:0.000} mean {10:0} | {11:g} 1/{12:0} f{13} iso{14}", Path.GetFileName(f), m.W, m.H, m.Orient, m.HasIcc, b.PixelWidth, b.PixelHeight, t, t2, q.Sharp, q.Mean, m.Taken, m.Exposure > 0 ? 1 / m.Exposure : 0, m.FNumber, m.Iso);
                    File.WriteAllBytes(Path.Combine(dir, "out_" + Path.GetFileName(f) + ".thumb"), Imaging.MakeThumb(b, 480, 1)); Is(b.PixelWidth <= 1600 && b.PixelHeight <= 1000, "fits");
                }
                catch (Exception e) { Is(false, Path.GetFileName(f) + ": " + e.Message); }
            }
        }

        // ---- the real window, off screen, driven by key presses ----

        static void Pump(int ms) { var f = new DispatcherFrame(); var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += delegate { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f); }
        static bool Until(Func<bool> ok, int ms) { var s = Stopwatch.StartNew(); while (!ok()) { if (s.ElapsedMilliseconds > ms) return false; Pump(4); } return true; }
        static MainWindow Win()
        {
            new Application(); Settings.Dir = Path.Combine(Path.GetTempPath(), "keepers-test-" + Process.GetCurrentProcess().Id);
            var w = new MainWindow { WindowState = WindowState.Normal, WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = 0, Width = 2560, Height = 1440, ShowActivated = false, ShowInTaskbar = false };
            // Windows won't make a window larger than the screen by itself, and build machines have small screens.
            w.SourceInitialized += delegate { HwndSource.FromHwnd(new WindowInteropHelper(w).Handle).AddHook(AnySize); }; w.Show(); w.Width = 2559; w.Width = 2560; w.Height = 1439; w.Height = 1440; Pump(100); return w;
        }
        static IntPtr AnySize(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (msg == 0x24) { for (int at = 8; at <= 32; at += 24) { System.Runtime.InteropServices.Marshal.WriteInt32(lp, at, 6000); System.Runtime.InteropServices.Marshal.WriteInt32(lp, at + 4, 6000); } handled = true; } return IntPtr.Zero;
        }
        static void Shot(Window w, string f)
        {
            w.UpdateLayout(); Pump(150); var r = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32); r.Render((Visual)w.Content); BitmapEncoder e = f.EndsWith(".png") ? (BitmapEncoder)new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 88 }; e.Frames.Add(BitmapFrame.Create(r)); using (var s = File.Create(f)) e.Save(s);
        }
        /// Takes the pictures used in the README and on the website, from a folder of sample photos.
        static void Pictures(string dir, string outDir)
        {
            var w = Win(); Action<Key> K = k => { w.Press(k, false, false, false); Pump(15); }; Action<Key> Sh = k => { w.Press(k, false, true, false); Pump(15); }; bool full = false; Func<Photo, bool> sharp = p => p == null || w.Loader.Get(p, out full) != null && full;
            Action<string> snap = f => { Until(() => w.ToastMessage == null, 9000); Until(() => sharp(w.Cur) && sharp(w.LeftPhoto), 8000); Shot(w, Path.Combine(outDir, f + ".png")); };
            w.Open(dir); Until(() => w.Scan.Finished, 90000); Pump(900); foreach (var p in w.List) Console.WriteLine("  {0} sharp {1:0.000} mean {2:0} {3}", p.Name, p.Quality.Sharp, p.Quality.Mean, Judge.Problem(p, Judge.Default));
            Action<int> at = i => { K(Key.Home); for (int n = 0; n < i; n++) K(Key.Right); };
            foreach (int i in new[] { 0, 7, 13, 19, 22 }) { at(i); K(Key.Space); } at(3); K(Key.D5); K(Key.Space); K(Key.Left); snap("photo");
            at(3); K(Key.C); snap("compare"); K(Key.C); w.Width = 1500; w.Height = 640; Pump(300); K(Key.B); K(Key.Right); K(Key.Space); snap("bad"); K(Key.Escape); w.Width = 2560; w.Height = 1440; Pump(300);
            at(13); K(Key.D4); at(2); K(Key.G); for (int n = 0; n < 4; n++) Sh(Key.Right); snap("grid"); K(Key.Escape); K(Key.Escape); at(3); w.Width = 1500; w.Height = 640; Pump(300); K(Key.F); snap("finish"); K(Key.Escape); K(Key.F1); snap("help");
        }
        static void Ui(string dir, string outDir)
        {
            foreach (var n in new[] { ".keepers", ".keepers-new" }) if (File.Exists(Path.Combine(dir, n))) File.Delete(Path.Combine(dir, n)); var sel = Path.Combine(dir, "Selected"); if (Directory.Exists(sel)) { foreach (var f in Directory.GetFiles(sel)) { var to = Path.Combine(dir, Path.GetFileName(f)); if (File.Exists(to)) File.Delete(f); else File.Move(f, to); } Directory.Delete(sel); }
            var w = Win(); Shot(w, Path.Combine(outDir, "0-start.jpg")); Action<Key> K = k => { w.Press(k, false, false, false); Pump(15); }; Action<Key> Sh = k => { w.Press(k, false, true, false); Pump(15); }; Action<string> snap = f => Shot(w, Path.Combine(outDir, f + ".jpg"));
            w.Open(dir); int all = w.List.Count; bool full = false; Func<Photo, bool> sharp = p => w.Loader.Get(p, out full) != null && full; Is(all == 38, all + " photos open"); Is(Until(() => sharp(w.Cur), 5000), "first photo at full quality");
            Is(Until(() => w.Scan.Finished, 40000), "background check finished"); Pump(700); var by = w.List.Select(p => p.Date).ToList(); Is(by.SequenceEqual(by.OrderBy(d => d)) && w.List.All(p => p.Meta != null && p.Meta.Taken != null), "oldest first, by the date inside every file"); K(Key.Home); Until(() => sharp(w.Cur), 5000);
            // toggle
            var p0 = w.Cur; Is(w.Bar.Shown.StartsWith("Space=Select, then next|"), "bar says Select"); K(Key.Space); Is(p0.Mark == Mark.Selected && w.Index == 1, "Space selects and moves on"); K(Key.Left); Is(w.Cur == p0 && w.Bar.Shown.StartsWith("Space=Unselect|"), "back on it, bar says Unselect"); snap("1-selected");
            K(Key.Space); Is(p0.Mark == Mark.None && w.Cur == p0, "Space again unselects and stays"); K(Key.Back); Is(p0.Mark == Mark.Selected, "undo"); K(Key.Right); K(Key.Right); K(Key.Space); w.Press(Key.Space, false, false, true); Is(w.List.Count(p => p.Mark == Mark.Selected) == 2, "holding Space changes only one");
            K(Key.Right); K(Key.Space); K(Key.D4); snap("2-photo"); var p3 = w.Cur; K(Key.X); Is(p3.Mark == Mark.Discarded && w.List.Count == all - 1, "X discards"); K(Key.Back); Is(w.Cur == p3 && w.List.Count == all, "undo discard returns to it");
            // views
            K(Key.S); Is(w.View == View.Selected && w.List.Count == 3 && w.List.All(p => p.Mark == Mark.Selected), "S shows only the 3 selected"); K(Key.Tab); Is(w.View == View.Unselected && w.List.Count == all - 3 && w.List.All(p => p.Mark == Mark.None), "Tab flips to the " + (all - 3) + " not selected"); K(Key.Tab); Is(w.View == View.Selected, "Tab flips back");
            var s0 = w.Cur; K(Key.Space); Is(s0.Mark == Mark.None && w.List.Count == 2, "Space in Selected takes it out"); K(Key.Back); Is(w.List.Count == 3 && w.Cur == s0, "undo puts it back"); K(Key.N); Is(w.View == View.Unselected, "N shows not selected"); var u0 = w.Cur; int ui = w.Index; K(Key.Space); Is(u0.Mark == Mark.Selected && !w.List.Contains(u0) && w.Index == ui, "selecting there removes it, next slides in"); K(Key.Back); K(Key.A); Is(w.View == View.All && w.List.Count == all, "A shows all");
            // sorting
            var keep = w.Cur; w.Press(Key.T, false, false, false); by = w.List.Select(p => p.Date).ToList(); Is(by.SequenceEqual(by.OrderByDescending(d => d)) && w.Index == 0, "T: newest first"); K(Key.T); Is(w.List[0].Score == 4, "T: best score first"); K(Key.T); K(Key.T); Is(w.Lib.Order == Order.Oldest, "T comes round to oldest first");
            // compare
            K(Key.Home); K(Key.C); Is(w.PairOn && w.LeftPhoto == w.List[0] && w.Cur == w.List[1], "C on the first photo pairs 1 and 2"); K(Key.Right); K(Key.Right); Is(w.LeftPhoto == w.List[2] && w.Cur == w.List[3], "advancing: new photo right, previous one left"); K(Key.Left); Is(w.LeftPhoto == w.List[1] && w.Cur == w.List[2], "going back: left photo moves right, earlier one appears left");
            for (int i = 0; i < 6; i++) K(Key.Right); Is(w.Target == w.Cur, "keys act on the right photo"); Is(Until(() => sharp(w.Cur) && sharp(w.LeftPhoto), 5000), "both at full quality"); Photo a = w.LeftPhoto, b = w.Cur; K(Key.Space); Is(b.Mark == Mark.Selected && w.Cur == b, "Space selects right, pair stays"); K(Key.Up); Is(w.Target == a, "up arrow switches to the left photo"); snap("3-compare"); K(Key.D3); Is(a.Score == 3 && w.Target == a, "score goes to the left photo, which stays active");
            var nx = w.List[w.Index + 1]; K(Key.X); Is(a.Mark == Mark.Discarded && w.LeftPhoto == b && w.Cur == nx, "discard left: survivor faces the next photo"); K(Key.Back); Is(a.Mark == Mark.None, "undo in compare"); Until(() => w.LeftPhoto != null && sharp(w.Cur) && sharp(w.LeftPhoto), 5000);
            var rgt = w.Cur; var lft = w.LeftPhoto; nx = w.List[w.Index + 1]; K(Key.X); Is(rgt.Mark == Mark.Discarded && w.LeftPhoto == lft && w.Cur == nx, "discard right: survivor stays left, new photo right"); K(Key.Back); K(Key.Z); Is(Until(() => w.LeftPic.Big != null && w.RightPic.Big != null, 6000) && w.LeftPic.Lens == w.RightPic.Lens, "zoom shows both at 100%, same spot"); snap("4-compare-zoom"); K(Key.Escape); K(Key.Escape); Is(!w.PairOn, "Esc closes zoom, then compare");
            K(Key.End); K(Key.C); K(Key.X); Is(w.PairOn && w.Cur == w.List[w.List.Count - 1], "discarding the last photo in compare"); K(Key.Back); K(Key.C); w.Press(Key.D4, false, true, false); K(Key.C); Is(!w.PairOn && w.List.Count == 1, "compare refuses a single photo: " + w.ToastMessage); w.Press(Key.D0, false, true, false);
            // batch select
            K(Key.Home); K(Key.G); int was = w.Lib.Count(Mark.Selected); K(Key.Right); K(Key.Right); Sh(Key.Right); Sh(Key.Right); Sh(Key.Down); int nMark = w.Grid.Marked.Count; Is(nMark == 3 + w.Grid.Cols, "Shift+arrows highlights " + nMark); Pump(500); snap("5-batch");
            var group = w.Grid.Marked.ToList(); int had = group.Count(p => p.Mark == Mark.Selected); K(Key.Space); Is(group.All(p => p.Mark == Mark.Selected) && w.Grid.Marked.Count == 0, "Space selects them all: " + w.ToastMessage); K(Key.Back); Is(group.Count(p => p.Mark == Mark.Selected) == had && w.Lib.Count(Mark.Selected) == was, "one undo restores each one's earlier state");
            w.Press(Key.A, true, false, false); Is(w.Grid.Marked.Count == all, "Ctrl+A highlights all"); K(Key.U); Is(w.Lib.Count(Mark.Selected) == 0, "U marks all not selected"); K(Key.Back); Is(w.Lib.Count(Mark.Selected) == was, "undo"); w.Press(Key.A, true, false, false); K(Key.Escape); Is(w.GridOn && w.Grid.Marked.Count == 0, "Esc clears the highlight first"); K(Key.Escape); Is(!w.GridOn, "then closes the grid");
            // the rest
            K(Key.F1); snap("6-help"); K(Key.Escape); K(Key.H); Pump(400); Is(w.Bar.Visibility == Visibility.Collapsed && w.Pic.SideInset == 0, "H hides everything: " + w.ToastMessage); K(Key.Escape); Is(w.Bar.Visibility == Visibility.Visible && w.Lib != null && w.ToastMessage == null, "Esc brings it back");
            K(Key.Home); K(Key.B); Is(w.CullOn, "bad-photo finder opens"); int c0 = w.Grid.Items.Count; for (int i = 0; i < 6; i++) K(Key.OemPlus); int c1 = w.Grid.Items.Count; Is(c1 > c0, "strictness widens the list: " + c0 + " -> " + c1); Is(w.Grid.Items.All(p => p.Mark == Mark.None), "selected photos are never suggested"); K(Key.Space); Pump(500); snap("7-bad"); Is(w.Bar.Shown.Contains("Discard it after all") && w.Bar.Shown.StartsWith("Enter=Discard " + (c1 - 1) + " photo"), "bar counts what Enter discards"); K(Key.Enter); Is(w.Lib.Count(Mark.Discarded) == c1 - 1, "Enter discards all but the kept one"); K(Key.R); Is(w.List.Count == c1 - 1, "R shows discarded"); K(Key.R); K(Key.Back); Is(w.Lib.Count(Mark.Discarded) == 0, "one undo restores all");
            Is(!Directory.Exists(sel), "no file has moved so far"); K(Key.F); snap("8-finish"); K(Key.Escape); Is(!Directory.Exists(sel), "Esc cancels finishing"); K(Key.F); K(Key.Enter); Is(Directory.GetFiles(sel).Length == was && Directory.GetFiles(dir).Count(Imaging.IsPhoto) == all - was, "F, Enter moves " + was + ", leaves " + (all - was)); snap("8b-moved"); K(Key.S); Is(w.List.Count == was && Until(() => sharp(w.Cur), 5000), "moved photos still show under S");
            w.Width = 1400; w.Height = 860; Pump(300); K(Key.A); Until(() => sharp(w.Cur), 5000); snap("9-small"); var bar = w.Bar; Is(bar.ActualHeight < 110, "keys fit a small window: " + bar.ActualHeight + " tall"); K(Key.S);
            var o1 = w.Cur; K(Key.Space); w.Close(); Pump(100); Is(w.IsVisible, "closing with unmoved changes asks first"); K(Key.Enter); Pump(300); Is(!w.IsVisible && File.Exists(Path.Combine(dir, o1.Name)), "Enter moves it back, then quits"); Is(Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Count(Imaging.IsPhoto) == all, "all " + all + " files still exist");
        }

        static void Speed(string dir)
        {
            if (File.Exists(Path.Combine(dir, ".keepers"))) File.Delete(Path.Combine(dir, ".keepers"));
            var w = Win(); var proc = Process.GetCurrentProcess(); bool full = false; var t = Stopwatch.StartNew(); w.Open(dir); Until(() => w.Pic.Img != null, 5000); long first = t.ElapsedMilliseconds; Until(() => w.Loader.Get(w.Cur, out full) != null && full, 5000);
            Console.WriteLine("  open: something on screen {0} ms, sharp {1} ms", first, t.ElapsedMilliseconds); Pump(1200);
            foreach (int gap in new[] { 400, 120, 33 })
            {
                int hit = 0, some = 0, n = 0; double worst = 0; var press = new Stopwatch();
                for (int i = 0; i < (gap == 400 ? 20 : 45); i++) { press.Restart(); w.Press(Key.Right, false, false, true); worst = Math.Max(worst, press.Elapsed.TotalMilliseconds); n++; if (w.Loader.Get(w.Cur, out full) != null) { some++; if (full) hit++; } Pump(gap); }
                Console.WriteLine("  a photo every {0} ms: full quality instantly {1}/{2}, any picture instantly {3}/{2}, slowest key press {4:0.0} ms", gap, hit, n, some, worst); Pump(500);
            }
            t.Restart(); w.Press(Key.Home, false, false, false); Until(() => w.Loader.Get(w.Cur, out full) != null, 5000); long q = t.ElapsedMilliseconds; Until(() => w.Loader.Get(w.Cur, out full) != null && full, 5000); Console.WriteLine("  jump to far photo: preview {0} ms, sharp {1} ms", q, t.ElapsedMilliseconds);
            Pump(800); w.Press(Key.C, false, false, false); Pump(900); { int both = 0, any = 0; for (int i = 0; i < 25; i++) { w.Press(Key.Right, false, false, true); bool l, rr; var x = w.Loader.Get(w.LeftPhoto, out l); var y = w.Loader.Get(w.Cur, out rr); if (x != null && y != null) any++; if (l && rr) both++; Pump(200); } Console.WriteLine("  compare, a flip every 200 ms: both full quality instantly {0}/25, both showing {1}/25", both, any); }
            proc.Refresh(); long peak = proc.PeakWorkingSet64 >> 20; Until(() => w.Scan.Finished, 40000); Pump(3000); proc.Refresh(); Console.WriteLine("  memory: {0} MB now, {1} MB peak; background check {2}/{3} done", proc.WorkingSet64 >> 20, peak, w.Scan.Done, w.Scan.Total); w.Close(); Pump(200);
        }
    }
}
