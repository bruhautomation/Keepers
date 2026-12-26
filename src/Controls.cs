// The drawn parts of the window: the photo itself, the side strip and the thumbnail grid.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Keepers
{
    public static class Look
    {
        public static readonly Brush Back = B(0x0B, 0x0B, 0x0C), Panel = B(0x19, 0x19, 0x1B), Line = B(0x33, 0x33, 0x36), Text = B(0xEC, 0xEC, 0xEE), Dim = B(0xBE, 0xBE, 0xC4),
            Good = B(0x5B, 0xD0, 0x8A), Bad = B(0xF0, 0x6E, 0x5A), Star = B(0xF4, 0xBC, 0x4E), Cap = B(0xF1, 0xF1, 0xF3), CapEdge = B(0xA9, 0xA9, 0xB0), Ink = B(0x14, 0x14, 0x16), Raised = B(0x26, 0x26, 0x29), Blue = B(0x5A, 0xA9, 0xFF), Faint = B(0x6A, 0x6A, 0x6E), Plate = new SolidColorBrush(Color.FromArgb(200, 11, 11, 12)).Frozen(), BlueTint = new SolidColorBrush(Color.FromArgb(48, 0x3C, 0x8C, 0xF0)).Frozen(), Shade = new SolidColorBrush(Color.FromArgb(170, 11, 11, 12)).Frozen();
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI"), Symbols = new FontFamily("Segoe UI Symbol");
        static Brush B(byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r, g, b)).Frozen(); }
        static T Frozen<T>(this T f) where T : Freezable { f.Freeze(); return f; }
        public static FormattedText Label(string s, double size, Brush b, FontFamily f = null)
        {
#pragma warning disable 618
            return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(f ?? Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, b);
#pragma warning restore 618
        }
    }

    /// Decoded thumbnails, most recently used first out last. UI thread only.
    public static class Thumbs
    {
        class Entry { public BitmapSource Bmp; public byte[] From; public LinkedListNode<Photo> Node; }
        static readonly Dictionary<Photo, Entry> map = new Dictionary<Photo, Entry>(); static readonly LinkedList<Photo> lru = new LinkedList<Photo>();
        static readonly HashSet<Photo> busy = new HashSet<Photo>();
        public static event Action Changed;
        public static void Clear() { map.Clear(); lru.Clear(); }
        public static BitmapSource Get(Photo p, System.Windows.Threading.Dispatcher ui)
        {
            Entry e; var src = p.Thumb;
            if (map.TryGetValue(p, out e)) { lru.Remove(e.Node); lru.AddFirst(e.Node); }
            if (src != null && (e == null || e.From != src) && busy.Add(p))
                Task.Run(delegate
                {
                    BitmapSource b = null; try { b = Imaging.FromJpeg(src); } catch (Exception) { }
                    ui.BeginInvoke(new Action(delegate
                    {
                        busy.Remove(p); if (b == null) return; Entry o;
                        if (map.TryGetValue(p, out o)) { o.Bmp = b; o.From = src; }
                        else
                        {
                            map[p] = new Entry { Bmp = b, From = src, Node = lru.AddFirst(p) };
                            if (lru.Count > 160) { map.Remove(lru.Last.Value); lru.RemoveLast(); }
                        }
                        if (Changed != null) Changed();
                    }));
                });
            return e == null ? null : e.Bmp;
        }

        public static void Draw(DrawingContext dc, Rect cell, Photo p, bool current, bool faded, bool marked, string tag, System.Windows.Threading.Dispatcher ui)
        {
            var b = Get(p, ui); double ar = b != null ? b.PixelWidth / (double)b.PixelHeight : p.Meta != null ? p.Meta.OW / (double)p.Meta.OH : 1.5;
            double w = Math.Min(cell.Width, cell.Height * ar), h = w / ar;
            var r = new Rect(Math.Round(cell.X + (cell.Width - w) / 2), Math.Round(cell.Y + (cell.Height - h) / 2), Math.Round(w), Math.Round(h));
            if (b != null) dc.DrawImage(b, r); else dc.DrawRectangle(Look.Panel, null, r);
            if (p.Failed && b == null) { var t = Look.Label("Can't open", 11, Look.Dim); dc.DrawText(t, new Point(r.X + 8, r.Y + 8)); }
            if (faded) dc.DrawRectangle(Look.Shade, null, r);
            if (marked) { dc.DrawRectangle(Look.BlueTint, null, r); }
            if (p.Mark == Mark.Selected) { var g = r; g.Inflate(-1.5, -1.5); dc.DrawRectangle(null, new Pen(Look.Good, 3), g); g.Inflate(-2, -2); dc.DrawRectangle(null, new Pen(Look.Back, 1), g); }   // the dark line keeps the frame visible on white photos
            if (p.Mark != Mark.None)
            {
                var c = new Point(r.Right - 16, r.Y + 16); bool sel = p.Mark == Mark.Selected;
                dc.DrawEllipse(sel ? Look.Good : Look.Bad, new Pen(Look.Back, 1.5), c, 11.5, 11.5); var pen = new Pen(Look.Back, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                if (sel) { dc.DrawLine(pen, new Point(c.X - 4, c.Y), new Point(c.X - 1, c.Y + 3)); dc.DrawLine(pen, new Point(c.X - 1, c.Y + 3), new Point(c.X + 4, c.Y - 3)); }
                else { dc.DrawLine(pen, new Point(c.X - 3, c.Y - 3), new Point(c.X + 3, c.Y + 3)); dc.DrawLine(pen, new Point(c.X - 3, c.Y + 3), new Point(c.X + 3, c.Y - 3)); }
            }
            string foot = tag ?? (p.Score > 0 ? new string('★', p.Score) : null);
            if (foot != null)
            {
                var t = Look.Label(foot, tag != null ? 15 : 14, tag != null ? Look.Text : Look.Star, tag != null ? Look.Font : Look.Symbols);
                dc.DrawRectangle(Look.Plate, null, new Rect(r.X, r.Bottom - t.Height - 4, Math.Min(r.Width, t.Width + 12), t.Height + 4)); dc.DrawText(t, new Point(r.X + 6, r.Bottom - t.Height - 2));
            }
            if (marked) { dc.DrawRectangle(null, new Pen(Look.Blue, 4), r); var g = r; g.Inflate(-2.5, -2.5); dc.DrawRectangle(null, new Pen(Look.Back, 1), g); }
            if (current) { r.Inflate(4, 4); dc.DrawRectangle(null, new Pen(Look.Text, 2.5), r); }
        }
    }

    /// Zoom position. Both photos of a comparison share one, so they always show the same spot.
    public class Lens { public bool Zoomed; public Point At = new Point(.5, .5), Under; }

    public class PhotoView : FrameworkElement
    {
        public Photo Photo, BigFor; public BitmapSource Img, Big; public double SideInset, Pad = 7; public Lens Lens = new Lens();
        bool drag, moved; Point last;
        public bool Zoomed { get { return Lens.Zoomed; } }
        public event Action ZoomChanged, Moved, Pressed;
        public PhotoView() { RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); ClipToBounds = true; }
        double Dpi { get { var s = PresentationSource.FromVisual(this); return s == null ? 1 : s.CompositionTarget.TransformToDevice.M11; } }
        public int PxW { get { return (int)Math.Max(200, (ActualWidth - 2 * (SideInset + Pad)) * Dpi); } }
        public int PxH { get { return (int)Math.Max(200, (ActualHeight - 2 * Pad) * Dpi); } }

        Rect Place()
        {
            double d = Dpi, ow, oh; var m = Photo.Meta;
            if (m != null && m.OW > 0) { ow = m.OW; oh = m.OH; } else { ow = Img.PixelWidth; oh = Img.PixelHeight; }
            if (!Zoomed)
            {
                double k = Math.Min(1, Math.Min(PxW / ow, PxH / oh)), w = Math.Round(ow * k), h = Math.Round(oh * k);
                return new Rect(Math.Floor((ActualWidth * d - w) / 2) / d, Math.Floor((ActualHeight * d - h) / 2) / d, w / d, h / d);
            }
            double zw = ow / d, zh = oh / d, x = Lens.Under.X - Lens.At.X * zw, y = Lens.Under.Y - Lens.At.Y * zh;
            x = zw <= ActualWidth ? (ActualWidth - zw) / 2 : Math.Min(0, Math.Max(ActualWidth - zw, x));
            y = zh <= ActualHeight ? (ActualHeight - zh) / 2 : Math.Min(0, Math.Max(ActualHeight - zh, y));
            return new Rect(Math.Round(x * d) / d, Math.Round(y * d) / d, zw, zh);
        }
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Look.Back, null, new Rect(RenderSize));
            var b = Zoomed && Big != null ? Big : Img;
            if (Photo != null && b != null && Img != null)
            {
                var r = Place(); dc.DrawImage(b, r); if (Photo.Mark == Mark.None) return;
                // The frame says at a glance whether this photo is in.
                var f = Zoomed ? new Rect(RenderSize) : r; f.Inflate(Zoomed ? -2.5 : 2.5, Zoomed ? -2.5 : 2.5); dc.DrawRectangle(null, new Pen(Photo.Mark == Mark.Selected ? Look.Good : Look.Bad, 5), f);
            }
            else if (Photo != null && Photo.Failed) { bool heic = Photo.Name.EndsWith(".heic", StringComparison.OrdinalIgnoreCase) || Photo.Name.EndsWith(".heif", StringComparison.OrdinalIgnoreCase); var t = Look.Label(heic ? "Windows can't open HEIC photos yet. Get HEIF Image Extensions from the Microsoft Store." : "This photo couldn't be opened", 18, Look.Dim); dc.DrawText(t, new Point((ActualWidth - t.Width) / 2, ActualHeight / 2)); }
        }
        public void ToggleZoom(Point? p)
        {
            if (Photo == null || Img == null) return;
            if (!Zoomed) { var r = Place(); Lens.Under = p ?? new Point(ActualWidth / 2, ActualHeight / 2); Lens.At = new Point(C((Lens.Under.X - r.X) / r.Width), C((Lens.Under.Y - r.Y) / r.Height)); }
            Lens.Zoomed = !Lens.Zoomed; if (ZoomChanged != null) ZoomChanged();
        }
        static double C(double v) { return Math.Max(0, Math.Min(1, v)); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (Pressed != null) Pressed(); drag = true; moved = false; last = e.GetPosition(this); CaptureMouse(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!drag) return; var p = e.GetPosition(this); if (!moved && (p - last).Length < 4) return; moved = true;
            if (Zoomed && Photo != null && Img != null)
            {
                var r = Place(); Lens.Under = p; Lens.At = new Point((last.X - r.X) / r.Width, (last.Y - r.Y) / r.Height); if (Moved != null) Moved();
            }
            last = p;
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (!drag) return; drag = false; ReleaseMouseCapture(); if (!moved) ToggleZoom(e.GetPosition(this)); }
    }

    /// Thumbnails down the right-hand margin, with the current photo in the middle.
    public class Strip : FrameworkElement
    {
        public List<Photo> Items = new List<Photo>(); public int Index; public bool Pair; public event Action<int> Picked;
        public Strip() { RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); Cursor = Cursors.Hand; ClipToBounds = true; }
        double CellH { get { return Math.Round(ActualWidth * 0.68) + 10; } }
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); if (Items.Count == 0) return;
            double h = CellH, mid = Math.Round((ActualHeight - h) / 2); int n = (int)(ActualHeight / h / 2) + 1;
            for (int i = Math.Max(0, Index - n); i <= Math.Min(Items.Count - 1, Index + n); i++)
                Thumbs.Draw(dc, new Rect(4, mid + (i - Index) * h + 5, ActualWidth - 8, h - 10), Items[i], i == Index || Pair && i == Index - 1, false, false, null, Dispatcher);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            int i = Index + (int)Math.Floor((e.GetPosition(this).Y - (ActualHeight - CellH) / 2) / CellH);
            if (i >= 0 && i < Items.Count && Picked != null) Picked(i);
        }
    }

    public class GridView : FrameworkElement
    {
        public List<Photo> Items = new List<Photo>(); public int Index; public HashSet<Photo> Spared; public readonly HashSet<Photo> Marked = new HashSet<Photo>(); int dragFrom = -1, dragTo; public Func<Photo, string> TagFor;
        int top; public event Action<int, bool, bool, bool> Clicked;   // index, Ctrl, Shift, double-click
        public event Action<int, int> Dragged; public event Action<int> Wheeled;
        public GridView() { RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); ClipToBounds = true; }
        public int Cols { get { return Math.Max(2, (int)(ActualWidth / 290)); } }
        double CellW { get { return ActualWidth / Cols; } }
        double CellH { get { return CellW * 0.68 + 6; } }
        int Rows { get { return Math.Max(1, (int)(ActualHeight / CellH)); } }
        public int PageSize { get { return Rows * Cols; } }
        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Look.Back, null, new Rect(RenderSize)); if (Items.Count == 0) return;
            int row = Index / Cols, last = (Items.Count - 1) / Cols; if (row < top) top = row; if (row >= top + Rows) top = row - Rows + 1; top = Math.Max(0, Math.Min(top, Math.Max(0, last - Rows + 1)));
            for (int i = top * Cols; i < Math.Min(Items.Count, (top + Rows + 1) * Cols); i++)
            {
                bool sp = Spared != null && Spared.Contains(Items[i]);
                Thumbs.Draw(dc, new Rect(i % Cols * CellW + 8, (i / Cols - top) * CellH + 8, CellW - 16, CellH - 16), Items[i], i == Index, sp, Marked.Contains(Items[i]), sp ? "Keeping this one" : TagFor == null ? null : TagFor(Items[i]), Dispatcher);
            }
        }
        int At(Point p) { return (top + (int)Math.Floor(Math.Max(0, p.Y) / CellH)) * Cols + Math.Max(0, Math.Min(Cols - 1, (int)(p.X / CellW))); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            int i = At(e.GetPosition(this)); if (i < 0 || i >= Items.Count || Clicked == null) return; var m = Keyboard.Modifiers;
            bool plain = (m & (ModifierKeys.Control | ModifierKeys.Shift)) == 0; if (plain && e.ClickCount == 1) { dragFrom = dragTo = i; CaptureMouse(); }
            Clicked(i, (m & ModifierKeys.Control) != 0, (m & ModifierKeys.Shift) != 0, e.ClickCount > 1);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragFrom < 0 || Items.Count == 0) return; int i = Math.Max(0, Math.Min(Items.Count - 1, At(e.GetPosition(this)))); if (i == dragTo) return; dragTo = i; if (Dragged != null) Dragged(dragFrom, i);
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (dragFrom >= 0) { dragFrom = -1; ReleaseMouseCapture(); } }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            e.Handled = true; if (Wheeled == null || Items.Count == 0) return;
            Wheeled(Math.Max(0, Math.Min(Items.Count - 1, Index + (e.Delta > 0 ? -Cols : Cols))));
        }
    }
}
