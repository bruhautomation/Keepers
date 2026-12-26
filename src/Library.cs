// One open folder: its photos, marks, scores, undo history, saved state and the Selected folder on disk.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Keepers
{
    public enum Mark { None, Selected, Discarded }
    public enum View { All, Selected, Unselected, Discarded }
    public enum Order { Oldest, Newest, BestScore, Name }

    public class Photo
    {
        public volatile string Path; public string Name; public long Size;
        public bool HasRaw; public volatile bool Failed;
        public Mark Mark; public int Score;
        public volatile Meta Meta; public volatile Quality Quality;
        public volatile byte[] Thumb; public volatile bool ThumbGood;
        public DateTime Modified; public DateTime? SavedTaken; public int Place;   // Place: position in the current sort order
        public DateTime Date { get { var m = Meta; return m != null && m.Taken != null ? m.Taken.Value : SavedTaken ?? Modified; } }
        public volatile bool InSelected;   // the file itself is in the Selected folder right now
        public bool Pending { get { return (Mark == Mark.Selected) != InSelected; } }   // waiting for Finish to move it
    }

    public struct Change { public Photo P; public Mark M0, M1; public int S0, S1; }
    public class Step { public List<Change> Changes = new List<Change>(); public View View; public Photo At; public string Text; }

    public class Library
    {
        public const string SelectedName = "Selected";
        const string StateName = ".keepers";
        public readonly string Folder;
        /// Always in sort order. Sorting swaps in a new list, because the save timer reads this from another thread.
        public List<Photo> Photos { get { return photos; } }
        volatile List<Photo> photos = new List<Photo>(); public Order Order { get; private set; }
        public string LastPhoto;
        public static bool HasState(string folder) { return File.Exists(System.IO.Path.Combine(folder, StateName)); }
        public string SelectedFolder { get { return System.IO.Path.Combine(Folder, SelectedName); } }
        readonly Stack<Step> undo = new Stack<Step>(), redo = new Stack<Step>();
        readonly object saveLock = new object();

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);

        public Library(string folder, Order order = Order.Oldest)
        {
            Folder = System.IO.Path.GetFullPath(folder);
            var files = new DirectoryInfo(Folder).GetFiles().ToList(); int own = files.Count;
            if (Directory.Exists(SelectedFolder)) files.AddRange(new DirectoryInfo(SelectedFolder).GetFiles());
            Func<string, string> stem = n => System.IO.Path.GetFileNameWithoutExtension(n); var ic = StringComparer.OrdinalIgnoreCase;
            var ok = files.Select((f, i) => new { f, sel = i >= own }).Where(x => Imaging.IsPhoto(x.f.Name) && !x.f.Name.StartsWith("._")).ToList();
            var normal = new HashSet<string>(ok.Where(x => !Imaging.IsRaw(x.f.Name)).Select(x => stem(x.f.Name)), ic); var raws = new HashSet<string>(ok.Where(x => Imaging.IsRaw(x.f.Name)).Select(x => stem(x.f.Name)), ic);
            foreach (var x in ok)
            {
                bool raw = Imaging.IsRaw(x.f.Name); if (raw && normal.Contains(stem(x.f.Name))) continue;   // RAW + JPG pair: show the JPG only
                Photos.Add(new Photo { Path = x.f.FullName, Name = x.f.Name, Size = x.f.Length, Modified = x.f.LastWriteTime, HasRaw = !raw && raws.Contains(stem(x.f.Name)), InSelected = x.sel, Mark = x.sel ? Mark.Selected : Mark.None });
            }
            LoadState(); Sort(order);
        }

        public int Pending { get { return Photos.Count(p => p.Pending); } }

        /// Puts every file where its mark says: selected photos into the Selected folder, un-selected ones back out.
        /// These are plain renames on the same drive. Nothing is overwritten; a photo that can't move stays put and is reported.
        public string Finish(out int moved, out int back)
        {
            moved = back = 0; string error = null; int failed = 0;
            foreach (var p in Photos.Where(x => x.Pending).ToList())
            {
                bool into = p.Mark == Mark.Selected; string to = System.IO.Path.Combine(into ? SelectedFolder : Folder, p.Name);
                try
                {
                    if (into) Directory.CreateDirectory(SelectedFolder);
                    if (File.Exists(to)) throw new IOException("There is already a file called " + p.Name + (into ? " in Selected." : " in the main folder."));
                    File.Move(p.Path, to); p.Path = to; p.InSelected = into; if (into) moved++; else back++;
                }
                catch (Exception e) { failed++; if (error == null) error = e.Message; }
            }
            Save(); return failed == 0 ? null : failed + (failed == 1 ? " photo" : " photos") + " couldn't be moved and stayed put. " + error;
        }

        /// Puts the photos in the given order. Returns false if they already were.
        public bool Sort(Order o)
        {
            Order = o; var l = new List<Photo>(photos); Comparison<Photo> name = (a, b) => { int c = StrCmpLogicalW(a.Name, b.Name); return c != 0 ? c : a.InSelected.CompareTo(b.InSelected); };
            Comparison<Photo> old = (a, b) => { int c = a.Date.CompareTo(b.Date); return c != 0 ? c : name(a, b); };
            l.Sort(o == Order.Name ? name : o == Order.Oldest ? old : o == Order.Newest ? (a, b) => old(b, a) : (Comparison<Photo>)((a, b) => { int c = b.Score.CompareTo(a.Score); return c != 0 ? c : old(a, b); }));
            bool changed = false; for (int i = 0; i < l.Count; i++) { if (photos[i] != l[i]) changed = true; l[i].Place = i; } photos = l; return changed;
        }
        public static bool Shows(View v, Photo p)
        {
            return v == View.All ? p.Mark != Mark.Discarded : v == View.Selected ? p.Mark == Mark.Selected : v == View.Unselected ? p.Mark == Mark.None : p.Mark == Mark.Discarded;
        }
        public List<Photo> InView(View v, int minScore) { return Photos.Where(p => p.Score >= minScore && Shows(v, p)).ToList(); }
        public int Count(Mark m) { int n = 0; foreach (var p in Photos) if (p.Mark == m) n++; return n; }

        // ---- marks, scores, undo ----

        public Step Apply(IEnumerable<Photo> photos, Mark? mark, int? score, View view, Photo at, string text)
        {
            var s = new Step { View = view, At = at, Text = text };
            foreach (var p in photos)
            {
                var c = new Change { P = p, M0 = p.Mark, M1 = mark ?? p.Mark, S0 = p.Score, S1 = score ?? p.Score };
                if (c.M0 != c.M1 || c.S0 != c.S1) s.Changes.Add(c);
            }
            if (s.Changes.Count == 0) return null;
            Run(s, true); undo.Push(s); redo.Clear(); return s;
        }
        public Step Undo() { if (undo.Count == 0) return null; var s = undo.Pop(); Run(s, false); redo.Push(s); return s; }
        public Step Redo() { if (redo.Count == 0) return null; var s = redo.Pop(); Run(s, true); undo.Push(s); return s; }

        void Run(Step s, bool forward)
        {
            foreach (var c in s.Changes)
            {
                c.P.Mark = forward ? c.M1 : c.M0; c.P.Score = forward ? c.S1 : c.S0;
            }
            SaveSoon();
        }

        // ---- saved state (one small hidden file in the photo folder) ----

        string StatePath { get { return System.IO.Path.Combine(Folder, StateName); } }
        Timer saver;
        public void SaveSoon()
        {
            lock (saveLock) { if (saver == null) saver = new Timer(delegate { Save(); }); saver.Change(700, Timeout.Infinite); }
        }
        public string SaveError;
        public void Save()
        {
            lock (saveLock)
            {
                try
                {
                    var sb = new StringBuilder("keepers 1\t" + LastPhoto + "\n"); var ic = CultureInfo.InvariantCulture; bool any = false;
                    foreach (var p in Photos)
                    {
                        var q = p.Quality; int mk = p.Mark == Mark.Discarded ? 1 : p.Mark == Mark.Selected ? 2 : 0; var tk = p.Meta != null && p.Meta.Taken != null ? p.Meta.Taken : p.SavedTaken; if (q == null && p.Score == 0 && mk == 0 && !p.InSelected && tk == null) continue; any = true;
                        sb.Append(Key(p)).Append('\t').Append(p.Size).Append('\t').Append(p.Score).Append('\t').Append(mk).Append('\t');
                        if (q != null) sb.AppendFormat(ic, "{0:0.####}\t{1:0.#}\t{2:0.####}\t{3:0}", q.Sharp, q.Mean, q.Clip, q.P99); else sb.Append("\t\t\t");
                        if (tk != null) sb.Append('\t').Append(tk.Value.Ticks);
                        sb.Append('\n');
                    }
                    if (!any && !File.Exists(StatePath)) return;
                    string tmp = StatePath + "-new"; File.WriteAllText(tmp, sb.ToString());
                    if (File.Exists(StatePath)) File.Delete(StatePath);
                    File.Move(tmp, StatePath); File.SetAttributes(StatePath, FileAttributes.Hidden); SaveError = null;
                }
                catch (Exception e) { SaveError = e.Message; }
            }
        }
        // The same name can exist both in the folder and in Selected, so the place is part of the key.
        static string Key(Photo p) { return p.InSelected ? SelectedName + "\\" + p.Name : p.Name; }
        void LoadState()
        {
            string f = File.Exists(StatePath) ? StatePath : StatePath + "-new"; if (!File.Exists(f)) return;
            try
            {
                var by = Photos.ToDictionary(Key, StringComparer.OrdinalIgnoreCase); var ic = CultureInfo.InvariantCulture; bool first = true;
                foreach (var line in File.ReadAllLines(f))
                {
                    var c = line.Split('\t'); if (first) { first = false; if (c.Length > 1) LastPhoto = c[1]; continue; }
                    Photo p; if (c.Length < 5) continue; string alt = c[0].StartsWith(SelectedName + "\\") ? c[0].Substring(SelectedName.Length + 1) : SelectedName + "\\" + c[0];
                    bool same = by.TryGetValue(c[0], out p); if (!same && !by.TryGetValue(alt, out p)) continue;   // moved by hand since: keep the score, trust the place
                    p.Score = Math.Max(0, Math.Min(5, int.Parse(c[2], ic))); if (same) p.Mark = c[3] == "1" ? Mark.Discarded : c[3] == "2" ? Mark.Selected : Mark.None;
                    long tk; if (c.Length >= 9 && long.TryParse(c[8], out tk)) p.SavedTaken = new DateTime(tk);
                    if (c.Length >= 8 && c[4] != "" && long.Parse(c[1], ic) == p.Size)
                        p.Quality = new Quality { Sharp = double.Parse(c[4], ic), Mean = double.Parse(c[5], ic), Clip = double.Parse(c[6], ic), P99 = double.Parse(c[7], ic) };
                }
            }
            catch { }   // a damaged state file only loses scores and cached checks, never photos
        }
    }
}
