// The main window: keyboard handling and layout.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Keepers
{
    public class MainWindow : Window
    {
        static readonly string[] ViewNames = { "All", "Selected", "Not selected", "Discarded" }, ViewKeys = { "A", "S", "N", "R" }, OrderNames = { "Oldest first", "Newest first", "Best score first", "By file name" };
        public Library Lib; public Loader Loader = new Loader(); public Scanner Scan; public View View; public int MinScore, Index; public List<Photo> List = new List<Photo>();
        public readonly PhotoView Pic = new PhotoView(), LeftPic = new PhotoView(), RightPic = new PhotoView(); public readonly GridView Grid = new GridView(); readonly Strip strip = new Strip();
        public readonly KeyBar Bar = new KeyBar(); readonly PaneHead leftHead = new PaneHead(), rightHead = new PaneHead();
        readonly Grid root = new Grid(), gridPage = new Grid(), pairPage = new Grid(), help = new Grid(), start = new Grid(), ask = new Grid();
        readonly StackPanel info = new StackPanel(), foot = new StackPanel(), recents = new StackPanel(), askKeys = new StackPanel { Orientation = Orientation.Horizontal }, startKeys = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Border[] tabs = new Border[4]; readonly TextBlock[] tabName = new TextBlock[4], tabCount = new TextBlock[4]; readonly Border pill = new Border();
        readonly TextBlock folder = T(17, Look.Text), sortName = T(16, Look.Text), pos = T(34, Look.Text), posOf = T(16, Look.Dim), name = T(16, Look.Text), detail = T(14, Look.Dim), stars = T(26, Look.Star), warn = T(15, Look.Bad),
            filter = T(15, Look.Star), last = T(17, Look.Text), progress = T(14, Look.Dim), empty = T(20, Look.Dim), gridTitle = T(24, Look.Text), gridSub = T(15, Look.Dim), startNote = T(15, Look.Bad), toastText = T(17, Look.Text), askTitle = T(26, Look.Text), askBody = T(16, Look.Dim);
        readonly Border toast; Border sortRow;
        readonly DispatcherTimer tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
        double side = 220; int ticks, lastDir = 1, sortedAt; bool dirty, chrome = true, gridOn, cullOn, pairOn, leftActive, saved, toldDiscard; public bool ForceClose; Action askThen; DateTime toastEnd;
        int level = Judge.Default, anchor; readonly HashSet<Photo> spared = new HashSet<Photo>();
        public string ToastMessage { get { return toast.Visibility == Visibility.Visible ? toastText.Text : null; } }
        public bool GridOn { get { return gridOn; } }
        public bool CullOn { get { return cullOn; } }
        public bool PairOn { get { return pairOn; } }
        public Photo Cur { get { return Index >= 0 && Index < List.Count ? List[Index] : null; } }
        public Photo LeftPhoto { get { return pairOn && Index > 0 && Index < List.Count ? List[Index - 1] : null; } }
        /// The photo that Space, X and the scores act on.
        public Photo Target { get { return leftActive && LeftPhoto != null ? LeftPhoto : Cur; } }

        static TextBlock T(double size, Brush b) { return new TextBlock { FontSize = size, Foreground = b, FontFamily = Look.Font, TextWrapping = TextWrapping.Wrap }; }
        static T Put<T>(T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
        static void Trim(TextBlock t) { t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; }
        Hint H(string keys, string text, Key k, Brush color = null) { return new Hint { Keys = keys, Text = text, Color = color, Do = () => Press(k, false, false, false) }; }

        public MainWindow()
        {
            Title = "Keepers"; Background = Look.Back; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; AllowDrop = true; UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display); Content = root; FocusVisualStyle = null;
            root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            root.Children.Add(Pic);
            info.HorizontalAlignment = HorizontalAlignment.Left; info.VerticalAlignment = VerticalAlignment.Top; Put(info, 14, 16, 0, 0);
            Trim(folder); folder.FontWeight = FontWeights.SemiBold; info.Children.Add(Put(folder, 6, 0, 0, 10));
            for (int i = 0; i < 4; i++)
            {
                var key = (Key)Enum.Parse(typeof(Key), ViewKeys[i]); var d = new DockPanel(); var cap = KeyUi.Cap(ViewKeys[i], 15); DockPanel.SetDock(cap, Dock.Left); d.Children.Add(cap);
                tabCount[i] = T(16, Look.Dim); tabCount[i].VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(tabCount[i], Dock.Right); d.Children.Add(tabCount[i]);
                tabName[i] = T(16, Look.Text); Trim(tabName[i]); tabName[i].Text = ViewNames[i]; tabName[i].VerticalAlignment = VerticalAlignment.Center; d.Children.Add(Put(tabName[i], 9, 0, 4, 1));
                tabs[i] = new Border { Child = d, CornerRadius = new CornerRadius(7), Padding = new Thickness(6, 5, 10, 5), Cursor = Cursors.Hand, BorderThickness = new Thickness(2), Background = Brushes.Transparent }; tabs[i].MouseLeftButtonDown += delegate { Press(key, false, false, false); }; info.Children.Add(Put(tabs[i], 0, 1, 0, 1));
            }
            var sd = new DockPanel(); var sc = KeyUi.Cap("T", 15); DockPanel.SetDock(sc, Dock.Left); sd.Children.Add(sc); Trim(sortName); sortName.VerticalAlignment = VerticalAlignment.Center; sd.Children.Add(Put(sortName, 9, 0, 0, 1));
            var sb = sortRow = new Border { Child = sd, Padding = new Thickness(8, 5, 8, 5), Cursor = Cursors.Hand, Background = Brushes.Transparent }; sb.MouseLeftButtonDown += delegate { Press(Key.T, false, false, false); }; info.Children.Add(Put(sb, 0, 12, 0, 0));
            info.Children.Add(Put(filter, 8, 8, 0, 0)); info.Children.Add(Put(pill, 0, 24, 0, 0));
            var ps = new StackPanel { Orientation = Orientation.Horizontal }; ps.Children.Add(pos); posOf.VerticalAlignment = VerticalAlignment.Bottom; ps.Children.Add(Put(posOf, 9, 0, 0, 6)); info.Children.Add(Put(ps, 6, 16, 0, 6));
            stars.FontFamily = Look.Symbols; stars.TextWrapping = TextWrapping.NoWrap; stars.HorizontalAlignment = HorizontalAlignment.Left; stars.Cursor = Cursors.Hand; stars.MouseLeftButtonDown += (o, e) => { int n = Math.Max(1, Math.Min(5, 1 + (int)(e.GetPosition(stars).X * 5 / stars.ActualWidth))); if (Target != null) Score(Target.Score == n ? 0 : n); }; info.Children.Add(Put(stars, 5, 0, 0, 8)); name.FontWeight = FontWeights.SemiBold; Trim(name); info.Children.Add(Put(name, 6, 0, 0, 0)); info.Children.Add(Put(detail, 6, 3, 0, 0)); info.Children.Add(Put(warn, 6, 8, 0, 0));
            foot.HorizontalAlignment = HorizontalAlignment.Left; foot.VerticalAlignment = VerticalAlignment.Bottom; Put(foot, 20, 0, 0, 14); foot.Children.Add(last); foot.Children.Add(Put(progress, 0, 8, 0, 0));
            root.Children.Add(info); root.Children.Add(foot); strip.HorizontalAlignment = HorizontalAlignment.Right; root.Children.Add(Put(strip, 0, 0, 14, 0));
            empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Center; empty.TextAlignment = TextAlignment.Center;

            gridPage.Background = Look.Back; gridPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); gridPage.RowDefinitions.Add(new RowDefinition());
            var head = new StackPanel(); head.Children.Add(gridTitle); head.Children.Add(Put(gridSub, 0, 3, 0, 0)); gridTitle.FontWeight = FontWeights.SemiBold; gridPage.Children.Add(Put(head, 14, 14, 24, 8));
            System.Windows.Controls.Grid.SetRow(Grid, 1); gridPage.Children.Add(Put(Grid, 6, 0, 10, 4)); gridPage.Visibility = Visibility.Collapsed; root.Children.Add(gridPage); root.Children.Add(empty);

            // Side-by-side comparison: the earlier photo on the left, the later one on the right, like pages of a book.
            pairPage.Background = Look.Line; pairPage.Visibility = Visibility.Collapsed; pairPage.ColumnDefinitions.Add(new ColumnDefinition()); pairPage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) }); pairPage.ColumnDefinitions.Add(new ColumnDefinition());
            var lens = new Lens(); LeftPic.Lens = RightPic.Lens = lens;
            for (int i = 0; i < 2; i++)
            {
                bool l = i == 0; var h = l ? leftHead : rightHead; var v = l ? LeftPic : RightPic; var pane = new Grid(); pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); pane.RowDefinitions.Add(new RowDefinition());
                pane.Children.Add(h); System.Windows.Controls.Grid.SetRow(v, 1); pane.Children.Add(v); System.Windows.Controls.Grid.SetColumn(pane, i * 2); pairPage.Children.Add(pane); h.MouseLeftButtonDown += delegate { Side(l); }; v.Pressed += delegate { Side(l); };
            }
            root.Children.Add(pairPage); System.Windows.Controls.Grid.SetRow(Bar, 1); root.Children.Add(Bar);

            BuildStart(); BuildHelp(); ask.Background = help.Background; ask.Visibility = Visibility.Collapsed; askTitle.FontWeight = FontWeights.SemiBold;
            var box = new StackPanel { Width = 640, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; box.Children.Add(askTitle); box.Children.Add(Put(askBody, 0, 10, 0, 22)); box.Children.Add(Put(askKeys, -13, 0, 0, 0)); ask.Children.Add(box);
            foreach (var o in new[] { start, help, ask }) { System.Windows.Controls.Grid.SetRowSpan(o, 2); root.Children.Add(o); }
            toast = new Border { Background = Look.Raised, BorderBrush = Look.Dim, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(22, 12, 22, 14), Child = toastText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 900, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            root.Children.Add(Put(toast, 0, 0, 0, 30));

            strip.Picked += i => Go(i, i < Index ? -1 : 1);
            Grid.Wheeled += i => { if (cullOn) SetGridIndex(i); else Go(i, i < Index ? -1 : 1); }; Grid.Clicked += GridClick; Grid.Dragged += (a, b) => { if (!cullOn) { MarkRange(a, b); SetGridIndex(b); } };
            Loader.Ready += p => Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(delegate { if (p == Cur || p == LeftPhoto) ShowPicture(); }));
            Thumbs.Changed += delegate { dirty = true; };
            Action zoomed = delegate { ShowPicture(); ShowInfo(); }; Pic.ZoomChanged += zoomed; LeftPic.ZoomChanged += zoomed; RightPic.ZoomChanged += zoomed;
            Action redraw = delegate { Pic.InvalidateVisual(); LeftPic.InvalidateVisual(); RightPic.InvalidateVisual(); }; Pic.Moved += redraw; LeftPic.Moved += redraw; RightPic.Moved += redraw;
            tick.Tick += OnTick; tick.Start(); SizeChanged += delegate { Arrange(); }; Pic.SizeChanged += delegate { Refocus(); }; RightPic.SizeChanged += delegate { Refocus(); };
            Drop += delegate(object s, DragEventArgs e) { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && f.Length > 0) Open(f[0]); };
            ShowStart();
        }

        /// The side panels use the margins that a 3:2 photo leaves on a wide screen, so they cost it no size.
        void Arrange()
        {
            Bar.Fit(ActualWidth);
            side = Math.Max(208, Math.Min(270, (ActualWidth - (ActualHeight - 76) * 1.5) / 2)); info.Width = side - 28; foot.Width = side - 34; strip.Width = side - 40; toastText.MaxWidth = Math.Max(300, Math.Min(820, ActualWidth - 2 * side - 70)); Put(gridPage, chrome ? side : 0, 0, 0, 0);
            Pic.SideInset = chrome ? side : 0; Pic.Pad = LeftPic.Pad = RightPic.Pad = chrome ? 7 : 0; Refocus();
        }
        void Refocus() { if (Lib == null) return; var v = pairOn ? RightPic : Pic; Loader.Focus(List, Index, lastDir, v.PxW, v.PxH, pairOn); v.InvalidateVisual(); }

        // ---- start screen and help ----

        void BuildStart()
        {
            start.Background = Look.Back; var c = new StackPanel { Width = 620, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var t = T(48, Look.Text); t.Text = "Keepers"; t.FontWeight = FontWeights.SemiBold; c.Children.Add(t);
            var d = T(18, Look.Dim); d.Text = "Flip through a folder and select the good photos. When you finish, they move into a Selected folder inside it. Nothing is ever deleted."; c.Children.Add(Put(d, 0, 4, 0, 26));
            c.Children.Add(KeyUi.Item(new Hint { Keys = "O", Text = "Open a folder", Color = Look.Good, Do = Browse }, 20));
            var h = T(16, Look.Dim); h.Text = "Or drop a folder anywhere on this screen."; c.Children.Add(Put(h, 0, 8, 0, 24)); c.Children.Add(startNote); c.Children.Add(recents); c.Children.Add(Put(startKeys, -13, 26, 0, 0)); start.Children.Add(c);
        }
        void ShowStart()
        {
            start.Visibility = Visibility.Visible; toast.Visibility = Visibility.Collapsed; startNote.Text = ""; recents.Children.Clear(); int i = 0; var keys = new List<Hint>(); if (Lib != null) keys.Add(H("Esc", "Back to your photos", Key.Escape)); keys.Add(H("F1", "All shortcuts", Key.F1)); keys.Add(H("Q", "Quit", Key.Q)); KeyUi.Fill(startKeys, keys, 15, 26);
            foreach (var r in Settings.Recent) { string path = r; i++; var it = KeyUi.Item(new Hint { Keys = i.ToString(), Text = path, Do = () => Open(path) }, 15); recents.Children.Add(it); }
        }
        void BuildHelp()
        {
            help.Background = new SolidColorBrush(Color.FromArgb(242, 11, 11, 12)); help.Visibility = Visibility.Collapsed; help.MouseLeftButtonDown += delegate { help.Visibility = Visibility.Collapsed; };
            string[][] cols = {
                new[] { "Choosing", "Space|Select, or unselect if it's already selected", "→|Next photo", "←|Previous photo", "X|Discard", "Backspace|Undo, as often as you like", "Ctrl+Y|Redo", "1 – 5|Score (0 clears it)", "M|Move on after scoring: on / off", "F|Finish: move selected photos to the Selected folder" },
                new[] { "Showing", "Tab|Flip between Selected and Not selected", "S|Only selected", "N|Only not selected", "A|All photos except discarded", "R|Discarded photos", "T|Sort: oldest, newest, best score, name", "Shift+1 – 5|Only that score and up (Shift+0: every score)", "B|Find blurry and bad photos", "E|Open the Selected folder in Explorer" },
                new[] { "Looking", "C|Compare two photos side by side", "↑  ↓|In compare: switch between left and right", "Z|Zoom to 100%, or click (drag to move)", "Home  End|First / last photo", "PgUp  PgDn|Jump ten photos", "H|Hide everything but the photo", "F11|Full screen: on / off", "O|Open another folder", "Esc|Go back, up to the start screen (Q quits there)" },
                new[] { "Many at once", "G|Thumbnail grid", "Shift+arrows|Highlight a run of photos", "Ctrl+click|Highlight one more", "Shift+click|Highlight up to here", "Drag|Highlight everything you drag across", "Ctrl+A|Highlight all", "Space|Select them all (or unselect them)", "U|Mark them all not selected", "X|Discard them all" } };
            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            foreach (var col in cols)
            {
                var sp = new StackPanel { Width = 440, Margin = new Thickness(24, 14, 24, 14) }; var t = T(22, Look.Text); t.Text = col[0]; t.FontWeight = FontWeights.SemiBold; sp.Children.Add(Put(t, 0, 0, 0, 12));
                foreach (var l in col.Skip(1))
                {
                    var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(134) }); g.ColumnDefinitions.Add(new ColumnDefinition()); var a = l.Split('|');
                    var k = KeyUi.Cap(a[0], 15); k.HorizontalAlignment = HorizontalAlignment.Left; var v = T(16, Look.Text); v.Text = a[1]; v.VerticalAlignment = VerticalAlignment.Center; System.Windows.Controls.Grid.SetColumn(v, 1); g.Children.Add(k); g.Children.Add(v); sp.Children.Add(Put(g, 0, 5, 0, 5));
                }
                row.Children.Add(sp);
            }
            var close = T(15, Look.Dim); close.Text = "Press any key to close"; close.HorizontalAlignment = HorizontalAlignment.Center; var page = new StackPanel(); page.Children.Add(row); page.Children.Add(Put(close, 0, 6, 0, 0));
            help.Children.Add(new Viewbox { Child = page, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(16) }); SizeChanged += delegate { row.MaxWidth = ActualWidth >= 2000 ? 2000 : 1000; };
        }

        // ---- opening ----

        void Browse()
        {
            string from = Settings.Recent.Count > 0 ? System.IO.Path.GetDirectoryName(Settings.Recent[0]) : null; var f = FolderPicker.Show(this, from); if (f != null) Open(f);
        }
        public void Open(string path) { Unmoved("open another folder", delegate { OpenNow(path); }); }
        void OpenNow(string path)
        {
            try
            {
                string at = null; if (File.Exists(path)) { at = System.IO.Path.GetFileName(path); path = System.IO.Path.GetDirectoryName(path); }
                path = path.Length > 3 ? path.TrimEnd('\\', '/') : path; var v = View.All;
                // Opening a "Selected" folder made here: open its parent on the Selected view, so taking photos out and undo still work.
                string up = System.IO.Path.GetDirectoryName(path); if (up != null && string.Equals(System.IO.Path.GetFileName(path), Library.SelectedName, StringComparison.OrdinalIgnoreCase) && Library.HasState(up)) { path = up; v = View.Selected; }
                var lib = new Library(path, Settings.Order);
                if (lib.Photos.Count == 0) { Say("No photos directly in " + path + ". Keepers doesn't look inside subfolders, so open the one with your photos."); return; }
                CloseLib(); Lib = lib; View = v; MinScore = 0; saved = false; sortedAt = 0; Settings.AddRecent(lib.Folder); cullOn = gridOn = pairOn = leftActive = false; gridPage.Visibility = pairPage.Visibility = Visibility.Collapsed;
                start.Visibility = Visibility.Collapsed; last.Text = ""; at = at ?? lib.LastPhoto; List = lib.InView(View, 0);
                if (List.Count == 0) { View = View.All; List = lib.InView(View, 0); }
                Index = Math.Max(0, List.FindIndex(p => string.Equals(p.Name, at, StringComparison.OrdinalIgnoreCase))); if (List.Count == 0) Index = -1;
                ShowInfo(); UpdateLayout(); Arrange(); Show(1);
                Scan = new Scanner(lib); Scan.Updated += delegate { dirty = true; }; Scan.Start(Cur == null ? 0 : Cur.Place);
            }
            catch (Exception e) { Say("Couldn't open that folder. " + e.Message); }
        }
        void CloseLib()
        {
            if (Lib == null) return; Scan.Stop(); if (Cur != null) Lib.LastPhoto = Cur.Name; Lib.Save(); Lib = null; List = new List<Photo>(); Index = -1; Thumbs.Clear(); Grid.Marked.Clear();
            foreach (var v in new[] { Pic, LeftPic, RightPic }) { v.Photo = null; v.Img = v.Big = null; v.Lens.Zoomed = false; } Loader.Focus(List, -1, 1, Pic.PxW, Pic.PxH);
        }
        void Say(string s) { if (start.Visibility == Visibility.Visible) startNote.Text = s; else Toast(s, 5); }
        public void Toast(string s, double secs) { toastText.Text = s; toast.Visibility = Visibility.Visible; toastEnd = DateTime.UtcNow.AddSeconds(secs); var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(toastText); if (peer != null) peer.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged); }

        // ---- moving around ----

        public void Go(int i, int dir)
        {
            if (List.Count == 0) return; int first = pairOn ? Math.Min(1, List.Count - 1) : 0; leftActive = false;
            if (i >= List.Count) { i = List.Count - 1; if (Index == i) { int n = Lib.Count(Mark.Selected); Toast(View != View.Selected && n > 0 ? "That's the last photo. S shows the " + n + " you selected, F finishes." : "That's the last photo.", 3.5); } }
            if (i < first) { i = first; if (Index == i) Toast("That's the first photo.", 1.5); }
            Index = i; Show(dir);
        }
        void Show(int dir)
        {
            lastDir = dir; if (Index >= List.Count) Index = List.Count - 1; if (Index < 0 && List.Count > 0) Index = 0;
            if (pairOn && List.Count < 2) { SetPair(false); return; }
            if (pairOn && Index == 0) { Index = 1; leftActive = true; }
            var v = pairOn ? RightPic : Pic; Loader.Focus(List, Index, dir, v.PxW, v.PxH, pairOn); ShowPicture(); ShowInfo();
            if (!cullOn) { Grid.Items = List; Grid.Index = Math.Max(0, Index); if (Grid.Marked.Count > 0) Grid.Marked.IntersectWith(List); }
            strip.Items = List; strip.Index = Index; strip.InvalidateVisual(); if (gridOn) Grid.InvalidateVisual(); ShowHead(); ShowKeys();
        }
        void Rebuild(Photo keep) { int old = Index; List = Lib.InView(View, MinScore); int i = keep == null ? -1 : List.IndexOf(keep); Index = i >= 0 ? i : Math.Min(old, List.Count - 1); Show(lastDir); }
        /// Refills the list and stays at this photo, or at the next one along if it is no longer shown.
        void Settle(Photo at) { List = Lib.InView(View, MinScore); Index = at == null ? 0 : List.FindIndex(p => p.Place >= at.Place); if (Index < 0) Index = List.Count - 1; Show(1); }
        void SetView(View v) { if (v == View) return; var at = Cur; View = v; Grid.Marked.Clear(); leftActive = false; Settle(at); }
        void SetSort(Order o)
        {
            Settings.Order = o; Settings.Save(); Lib.Sort(o); Grid.Marked.Clear(); List = Lib.InView(View, MinScore); Index = 0; leftActive = false; Show(1); Toast("Sorted: " + OrderNames[(int)o].ToLowerInvariant(), 1.6);
        }

        void ShowPicture()
        {
            if (pairOn) { Fill(LeftPic, LeftPhoto); Fill(RightPic, Cur); } else Fill(Pic, Cur);
        }
        void Fill(PhotoView v, Photo p)
        {
            if (v.Photo != p || !v.Zoomed) v.Big = null; bool full = false; v.Photo = p; v.Img = p == null ? null : Loader.Get(p, out full) ?? Thumbs.Get(p, Dispatcher); v.InvalidateVisual();
            if (p == null || !v.Zoomed || v.Big != null || v.BigFor == p) return; v.BigFor = p;
            Loader.LoadBig(p, b => Dispatcher.BeginInvoke(new Action(delegate { if (v.BigFor == p) v.BigFor = null; if (v.Photo == p && v.Zoomed) { v.Big = b; v.InvalidateVisual(); } })));
        }

        static string Detail(Photo p, string gap, bool date = true)
        {
            var m = p == null ? null : p.Meta; if (p == null) return ""; var l = new List<string>(); l.Add(p.Date.ToString(date ? "MMM d, h:mm:ss tt" : "h:mm:ss tt")); if (m == null) return l[0];
            if (m.Exposure > 0) l.Add((m.Exposure < 0.4 ? "1/" + Math.Round(1 / m.Exposure) : m.Exposure.ToString("0.#")) + " s" + (m.FNumber > 0 ? "   f/" + m.FNumber.ToString("0.#") : "")); if (m.Iso > 0) l.Add("ISO " + m.Iso); return string.Join(gap, l);
        }
        void ShowInfo()
        {
            if (Lib == null) return; var p = Cur; bool zoom = pairOn ? RightPic.Zoomed : Pic.Zoomed; var vis = chrome && !pairOn && (gridOn || !zoom) ? Visibility.Visible : Visibility.Collapsed;
            info.Visibility = foot.Visibility = vis; strip.Visibility = p == null ? Visibility.Collapsed : vis; Bar.Visibility = chrome ? Visibility.Visible : Visibility.Collapsed;
            folder.Text = System.IO.Path.GetFileName(Lib.Folder); if (folder.Text == "") folder.Text = Lib.Folder; folder.ToolTip = Lib.Folder;
            int s = Lib.Count(Mark.Selected), d = Lib.Count(Mark.Discarded), all = Lib.Photos.Count - d; int[] n = { all, s, all - s, d };
            for (int i = 0; i < 4; i++)
            {
                bool on = (int)View == i; Brush c = i == 1 ? Look.Good : i == 3 ? Look.Bad : Look.Text; tabCount[i].Text = n[i].ToString(); tabCount[i].Foreground = on ? c : Look.Dim; tabName[i].Foreground = on ? c : Look.Text; tabName[i].FontWeight = tabCount[i].FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
                tabs[i].Background = on ? Look.Raised : Brushes.Transparent; tabs[i].BorderBrush = on ? c : Brushes.Transparent; tabs[i].Opacity = cullOn ? .4 : 1; tabs[i].IsHitTestVisible = !cullOn;
            }
            // The bad-photo finder has its own list, so nothing here may describe or change the photo behind it.
            sortRow.Opacity = cullOn ? .4 : 1; sortRow.IsHitTestVisible = !cullOn; foreach (var x in new[] { pill, (FrameworkElement)pos.Parent, stars, name, detail, warn }) x.Visibility = cullOn ? Visibility.Collapsed : Visibility.Visible;
            sortName.Text = OrderNames[(int)Lib.Order]; filter.Text = MinScore == 0 ? "" : "Only " + MinScore + (MinScore < 5 ? "★ and up" : "★"); filter.Visibility = MinScore == 0 ? Visibility.Collapsed : Visibility.Visible;
            empty.Text = p != null || cullOn ? "" : MinScore > 0 ? "No photos here with that score.\nShift+0 shows every score." : View == View.Selected ? "Nothing selected yet.\nPress N, then Space on the photos you like." : View == View.Unselected ? "Nothing left here. Every photo is selected or discarded.\nPress S to see the selected ones." : View == View.Discarded ? "Nothing discarded.\nPress A to go back." : "Every photo here has been discarded.\nPress R to see them.";
            pill.Child = p == null ? null : PaneHead.StatePill(p, PillClick); pos.Text = p == null ? "" : (Index + 1).ToString(); posOf.Text = p == null ? "" : "of " + List.Count; name.Text = p == null ? "" : p.Name; name.ToolTip = p == null ? null : p.Path;
            detail.Text = Detail(p, "\n") + (p != null && p.HasRaw ? "\nIts RAW file stays in the folder" : ""); stars.Inlines.Clear(); if (p != null) { stars.Inlines.Add(new Run(new string('★', p.Score))); stars.Inlines.Add(new Run(new string('★', 5 - p.Score)) { Foreground = Look.Faint }); }
            var bad = p == null ? null : Judge.Problem(p, Judge.Default); warn.Text = bad == null ? "" : bad == "Blurry" ? "Looks blurry" : bad;
            if (pairOn) { leftHead.Show(LeftPhoto, leftActive, Detail(LeftPhoto, "    ", false), Index + " of " + List.Count, () => { Side(true); PillClick(); }); rightHead.Show(p, !leftActive, Detail(p, "    ", false), (Index + 1) + " of " + List.Count, () => { Side(false); PillClick(); }); }
        }

        /// The bar along the bottom always lists what the keys do right now.
        void ShowKeys()
        {
            if (Lib == null) return; var l = new List<Hint>(); var t = Target; bool sel = t != null && t.Mark == Mark.Selected;
            var undo = H("Backspace", "Undo", Key.Back); var flip = new Hint { Keys = "← →", Text = "Flip", Do = () => Press(Key.Right, false, false, false), First = () => Press(Key.Left, false, false, false) }; var score = new Hint { Keys = "1–5", Text = "Score" };
            string x = View == View.Discarded ? "Put back" : View == View.Selected ? "Take out" : "Discard"; if (Scan != null) ShowProgress(); Brush xc = x == "Discard" ? Look.Bad : null;
            int into = Lib.Photos.Count(p => p.Pending && p.Mark == Mark.Selected), back = Lib.Pending - into; var finish = H("F", into > 0 ? "Move " + into + " to Selected" : back > 0 ? "Move " + back + " back" : "Finish", Key.F);
            if (cullOn)
            {
                int n = Grid.Items.Count(p => !spared.Contains(p)); if (n > 0 && Scan.Finished) l.Add(H("Enter", "Discard " + N(n), Key.Enter, Look.Bad)); if (Grid.Items.Count > 0) l.Add(H("Space", spared.Contains(Grid.Items[Grid.Index]) ? "Discard it after all" : "Don't discard this", Key.Space, Look.Good));
                l.Add(H("–", "Find fewer", Key.OemMinus)); l.Add(H("+", "Find more", Key.OemPlus)); l.Add(H("Esc", "Cancel", Key.Escape));
            }
            else if (gridOn && Grid.Marked.Count > 0)
            {
                int n = Grid.Marked.Count; bool allSel = Grid.Marked.All(p => p.Mark == Mark.Selected); l.Add(H("Space", (allSel ? "Unselect " : "Select ") + n, Key.Space, Look.Good)); if (!allSel) l.Add(H("U", "Mark " + n + " not selected", Key.U));
                if (View != View.Selected) l.Add(H("X", x + " " + n, Key.X, xc)); score.Text = "Score " + n; l.Add(score); l.Add(undo); l.Add(H("Esc", "Clear highlight", Key.Escape));
            }
            else if (gridOn)
            {
                l.Add(H("Space", sel ? "Unselect" : "Select, then next", Key.Space, Look.Good)); if (View != View.Selected) l.Add(H("X", x, Key.X, xc)); l.Add(undo); l.Add(new Hint { Keys = "Shift ← →", Text = "or drag: highlight many" }); l.Add(new Hint { Keys = "Ctrl A", Text = "Highlight all", Do = () => Press(Key.A, true, false, false) });
                l.Add(H("Enter", "Open", Key.Enter)); l.Add(H("Tab", "Selected / not", Key.Tab)); l.Add(finish); l.Add(H("G", "Close grid", Key.G)); l.Add(H("F1", "All keys", Key.F1));
            }
            else if (pairOn)
            {
                string w = leftActive ? " left" : " right"; flip.Text = "Flip pages"; l.Add(flip); l.Add(H("↑ ↓", "Switch side", Key.Up)); l.Add(H("Space", (sel ? "Unselect" : "Select") + w, Key.Space, Look.Good)); if (View != View.Selected) l.Add(H("X", x + w, Key.X, xc)); l.Add(undo); score.Text = "Score" + w; l.Add(score);
                l.Add(H("Z", RightPic.Zoomed ? "Zoom out" : "Zoom both", Key.Z)); l.Add(H("Tab", "Selected / not", Key.Tab)); l.Add(H("C", "Close compare", Key.C)); l.Add(H("F1", "All keys", Key.F1));
            }
            else
            {
                l.Add(H("Space", sel ? "Unselect" : "Select, then next", Key.Space, Look.Good)); if (View != View.Selected) l.Add(H("X", x, Key.X, xc)); l.Add(undo); l.Add(flip); l.Add(score); l.Add(H("Tab", "Selected / not", Key.Tab)); l.Add(H("C", "Compare", Key.C)); l.Add(H("G", "Grid", Key.G)); l.Add(H("Z", Pic.Zoomed ? "Zoom out" : "Zoom", Key.Z));
                l.Add(H("B", "Find bad", Key.B)); l.Add(finish); l.Add(H("F1", "All keys", Key.F1)); l.Add(H("Esc", "Menu", Key.Escape));
            }
            Bar.Show(l);
        }

        // ---- choosing ----

        void Done(Step s) { bool sel = s.Changes.All(c => c.M1 == Mark.Selected && c.M0 != Mark.Selected); last.Text = (sel ? "✓ " : "") + s.Text; last.Foreground = sel ? Look.Good : Look.Text; dirty = true; if (!chrome || pairOn || Pic.Zoomed) Toast(s.Text, 1.2); }
        static string N(int n) { return n + (n == 1 ? " photo" : " photos"); }
        List<Photo> Batch { get { return gridOn && Grid.Marked.Count > 0 ? List.Where(Grid.Marked.Contains).ToList() : null; } }

        /// Space: selected or not, back and forth. Selecting moves on to the next photo; unselecting stays so you can see it.
        void Toggle()
        {
            var b = Batch; if (b != null) { SetMark(b.All(p => p.Mark == Mark.Selected) ? Mark.None : Mark.Selected); return; }
            if (Target != null) SetMark(Target.Mark == Mark.Selected ? Mark.None : Mark.Selected);
        }
        /// The state button: a discarded photo goes back, anything else toggles.
        void PillClick() { if (Target != null && Target.Mark == Mark.Discarded) SetMark(Mark.None); else Toggle(); }
        void SetMark(Mark m)
        {
            var b = Batch; var t = Target; if (t == null) return; string verb = m == Mark.Selected ? "Selected " : m == Mark.Discarded ? "Discarded " : View == View.Discarded ? "Put back " : "Unselected ";
            var s = Lib.Apply(b ?? new List<Photo> { t }, m, null, View, b != null ? b[0] : t, null); if (s != null) { s.Text = verb + (b != null ? N(s.Changes.Count) : t.Name); Done(s); if (b != null) Toast(s.Text + ". Backspace undoes it.", 3); }
            if (b != null) { Grid.Marked.Clear(); Settle(Cur); return; }
            if (m == Mark.Discarded && !toldDiscard) { toldDiscard = true; Toast("Discarded: hidden, not deleted. R shows it, Backspace undoes it.", 4); }
            bool stays = Library.Shows(View, t), end = Index == List.Count - 1;
            if (stays) { if (m == Mark.Selected && !pairOn) Go(Index + 1, 1); else Show(lastDir); return; }
            // It left this view. The next photo slides into its place; in a comparison the other photo ends up on the left, facing a new one.
            leftActive = false; lastDir = 1; Rebuild(null); if (end && List.Count > 0) Toast("That was the last photo.", 2.5);
        }
        void Score(int n)
        {
            var b = Batch; var t = Target; if (t == null) return; var s = Lib.Apply(b ?? new List<Photo> { t }, null, n, View, b != null ? b[0] : t, null);
            if (s != null) { s.Text = (n == 0 ? "Cleared score: " : "Scored " + n + ": ") + (b != null ? N(s.Changes.Count) : t.Name); Done(s); if (b != null) Toast(s.Text, 2); }
            int i = Index; bool la = leftActive; Rebuild(Cur); if (pairOn && la) Side(true); if (Settings.Advance && !pairOn && b == null && Cur == t && i < List.Count - 1) Go(Index + 1, 1);
        }
        void Undo(bool redo)
        {
            if (Lib == null) return; var s = redo ? Lib.Redo() : Lib.Undo(); if (s == null) { Toast(redo ? "Nothing to redo." : "Nothing to undo.", 1.5); return; }
            var at = s.At; if (at != null && !(Library.Shows(View, at) && at.Score >= MinScore)) { if (at.Score < MinScore) MinScore = 0; if (!redo && !Library.Shows(View, at)) View = Library.Shows(s.View, at) ? s.View : View.All; }
            leftActive = false; Settle(at); last.Text = (redo ? "Redid: " : "Undid: ") + s.Text; last.Foreground = Look.Star; int wait = s.Changes.Count(c => c.P.InSelected && c.P.Pending); Toast(last.Text + (wait > 0 ? ". Press F to move " + (wait == 1 ? "it" : "them") + " back." : ""), wait > 0 ? 4 : 1.6);
        }

        // ---- comparing two photos ----

        void SetPair(bool on)
        {
            if (on && List.Count < 2) { Toast("Comparing needs at least two photos in this view.", 2.5); return; }
            if (gridOn) ShowGrid(false); pairOn = on; leftActive = false; Pic.Lens.Zoomed = LeftPic.Lens.Zoomed = false; pairPage.Visibility = on ? Visibility.Visible : Visibility.Collapsed; UpdateLayout(); Show(1);
        }
        void Side(bool left) { if (!pairOn || leftActive == left) return; leftActive = left; ShowInfo(); ShowKeys(); }

        // ---- grid and bad-photo finder ----

        void ShowGrid(bool on)
        {
            if (on && pairOn) SetPair(false); gridOn = on; gridPage.Visibility = on ? Visibility.Visible : Visibility.Collapsed; Grid.Spared = null; Grid.TagFor = null; Grid.Marked.Clear(); if (on) Pic.Lens.Zoomed = false; ShowHead(); UpdateLayout(); Show(1);
        }
        void SetGridIndex(int i)
        {
            i = Math.Max(0, Math.Min(Grid.Items.Count - 1, i)); if (cullOn) { Grid.Index = i; Grid.InvalidateVisual(); ShowKeys(); } else Go(i, i < Index ? -1 : 1);
        }
        void MarkRange(int a, int b) { Grid.Marked.Clear(); for (int i = Math.Min(a, b); i <= Math.Max(a, b) && i < List.Count; i++) if (i >= 0) Grid.Marked.Add(List[i]); }
        void GridClick(int i, bool ctrl, bool shift, bool twice)
        {
            if (cullOn) { SetGridIndex(i); if (twice) ToggleSpare(); return; }
            if (twice) { Go(i, 1); ShowGrid(false); return; }
            if (ctrl) { if (Grid.Marked.Count == 0 && i != Index && Cur != null) Grid.Marked.Add(Cur); if (!Grid.Marked.Remove(List[i])) Grid.Marked.Add(List[i]); anchor = i; } else if (shift) MarkRange(Grid.Marked.Count > 0 ? anchor : anchor = Index, i); else { Grid.Marked.Clear(); anchor = i; }
            SetGridIndex(i);
        }
        void ShowHead()
        {
            if (!gridOn || Lib == null) return;
            if (!cullOn)
            {
                int m = Grid.Marked.Count; gridTitle.Text = m > 0 ? m + " highlighted" : ViewNames[(int)View] + "  " + List.Count + (MinScore > 0 ? "   " + MinScore + "★ and up" : ""); gridTitle.Foreground = m > 0 ? Look.Blue : Look.Text;
                gridSub.Text = m > 0 ? "The keys below change all of them at once." : "Green frames are selected. Highlight several photos to change them together."; return;
            }
            gridTitle.Foreground = Look.Text; int keep = Grid.Items.Count(p => spared.Contains(p)), n = Grid.Items.Count - keep;
            gridTitle.Text = (Grid.Items.Count == 0 ? (Scan.Finished ? "No bad photos found" : "No bad photos found so far") : "Discard " + n + (n == 1 ? " photo that looks bad?" : " photos that look bad?")) + (Scan.Finished ? "" : "    Still checking: " + Scan.Done + " of " + Scan.Total);
            gridSub.Text = "Strictness " + (level + 1) + " of " + (Judge.Max + 1) + (keep > 0 ? ".  Keeping " + keep : "") + ".  The files stay where they are, and Backspace undoes this.";
        }
        void FillCull()
        {
            var cur = Grid.Index < Grid.Items.Count ? Grid.Items[Grid.Index] : null;
            Grid.Items = Lib.Photos.Where(p => p.Mark == Mark.None && p.Score == 0 && Judge.Problem(p, level) != null).OrderBy(p => Judge.Problem(p, level) == "Blurry" ? p.Quality.Sharp : 0).ToList();
            int i = cur == null ? 0 : Grid.Items.IndexOf(cur); Grid.Index = Math.Max(0, i); ShowHead(); ShowKeys(); Grid.InvalidateVisual();
        }
        void OpenCull()
        {
            if (Lib == null) return; if (pairOn) SetPair(false); cullOn = gridOn = true; Pic.Lens.Zoomed = false; spared.Clear(); Grid.Marked.Clear(); level = Judge.Default; Grid.Items = new List<Photo>(); Grid.Index = 0; Grid.Spared = spared; Grid.TagFor = p => Judge.Problem(p, level); gridPage.Visibility = Visibility.Visible; ShowInfo(); UpdateLayout(); FillCull();
        }
        void CloseCull(bool discard)
        {
            if (discard && !Scan.Finished) { Toast("Still checking " + Scan.Done + " of " + Scan.Total + ". You can discard when it's done.", 3); return; }   // the list is still moving
            var bad = Grid.Items.Where(p => !spared.Contains(p)).ToList(); cullOn = false; ShowGrid(false); ShowInfo();
            if (!discard || bad.Count == 0) return; var at = Cur;
            var s = Lib.Apply(bad, Mark.Discarded, null, View, at, "Discarded " + bad.Count + " bad photo" + (bad.Count == 1 ? "" : "s")); if (s == null) return;
            Done(s); Settle(at); Toast(s.Text + ". Backspace undoes it.", 4);
        }
        void ToggleSpare() { if (Grid.Index >= Grid.Items.Count) return; var p = Grid.Items[Grid.Index]; if (!spared.Remove(p)) spared.Add(p); ShowHead(); ShowKeys(); Grid.InvalidateVisual(); }

        // ---- finishing: the only place files move ----

        void Finish(Action then, string leaving)
        {
            int into = Lib.Photos.Count(p => p.Pending && p.Mark == Mark.Selected), back = Lib.Photos.Count(p => p.Pending && p.Mark != Mark.Selected), stay = Lib.Photos.Count(p => p.Mark != Mark.Selected);
            string where = System.IO.Path.GetFileName(Lib.Folder); if (where == "") where = Lib.Folder;
            askTitle.Text = (into > 0 ? "Move " + N(into) + " to the Selected folder" : "Move " + N(back) + " back out of Selected") + (leaving == null ? "?" : " before you " + leaving + "?"); toast.Visibility = Visibility.Collapsed;
            int raws = Lib.Photos.Count(p => p.Pending && p.Mark == Mark.Selected && p.HasRaw);
            askBody.Text = (into > 0 && back > 0 ? N(back) + " you took out will move back. " : "") + "Selected is a folder inside " + where + ". The other " + N(stay) + " stay in " + where + ", including blurry and discarded ones." + (raws > 0 ? " Only the JPGs move: the RAW files of " + (raws == into ? "these" : raws + " of these") + " stay in " + where + "." : "") + (leaving == null ? "" : " If you " + leaving + " without moving, your picks are remembered.");
            var keys = new List<Hint> { H("Enter", leaving == null ? "Move" : "Move, then " + leaving.Replace(" another folder", ""), Key.Enter, Look.Good) }; if (leaving != null) keys.Add(H("N", char.ToUpper(leaving[0]) + leaving.Substring(1) + " without moving", Key.N)); keys.Add(H("Esc", "Cancel", Key.Escape)); KeyUi.Fill(askKeys, keys, 17, 26);
            askThen = then; ask.Visibility = Visibility.Visible;
        }
        /// Runs `then`, first asking about selected photos that haven't been moved yet.
        void Unmoved(string leaving, Action then) { if (Lib == null || Lib.Pending == 0) then(); else Finish(then, leaving); }
        void AskKey(Key k)
        {
            var then = askThen; if (k == Key.Escape) { ask.Visibility = Visibility.Collapsed; return; }
            if (k == Key.N && then != null) { ask.Visibility = Visibility.Collapsed; then(); return; }
            if (k != Key.Enter) return; ask.Visibility = Visibility.Collapsed; int moved, back; var err = Lib.Finish(out moved, out back); ShowInfo(); dirty = true;
            if (err != null) { Toast(err, 12); return; }
            if (then != null) { then(); return; }
            string did = (moved > 0 ? "Moved " + N(moved) + " to Selected. " : "") + (back > 0 ? "Moved " + N(back) + " back. " : ""); last.Text = did.Trim(); last.Foreground = Look.Good; ShowKeys();
            Toast(did + (moved > 0 ? "E opens the folder. To put one back, unselect it and press F." : ""), 7);
        }

        // ---- keys ----

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            var k = e.Key == Key.System ? e.SystemKey : e.Key; var m = Keyboard.Modifiers; if ((m & ModifierKeys.Alt) != 0 || (m & ModifierKeys.Windows) != 0) return;
            e.Handled = Press(k, (m & ModifierKeys.Control) != 0, (m & ModifierKeys.Shift) != 0, e.IsRepeat);
        }
        protected override void OnMouseWheel(MouseWheelEventArgs e) { if (Lib != null && start.Visibility != Visibility.Visible && ask.Visibility != Visibility.Visible && help.Visibility != Visibility.Visible) Go(Index + (e.Delta > 0 ? -1 : 1), e.Delta > 0 ? -1 : 1); }

        public bool Press(Key k, bool ctrl, bool shift, bool repeat)
        {
            if (k == Key.F11 && !repeat) { bool full = WindowStyle == WindowStyle.None; WindowState = WindowState.Normal; WindowStyle = full ? WindowStyle.SingleBorderWindow : WindowStyle.None; ResizeMode = full ? ResizeMode.CanResize : ResizeMode.NoResize; if (!full) WindowState = WindowState.Maximized; else { Width = 1500; Height = 950; } return true; }
            if (help.Visibility == Visibility.Visible) { if (!repeat) help.Visibility = Visibility.Collapsed; return true; }
            if (ask.Visibility == Visibility.Visible) { if (!repeat) AskKey(k); return true; }
            if (k == Key.F1 || k == Key.OemQuestion && shift) { toast.Visibility = Visibility.Collapsed; help.Visibility = Visibility.Visible; return true; }
            if (k == Key.O && !repeat) { Browse(); return true; }
            int digit = k >= Key.D0 && k <= Key.D9 ? k - Key.D0 : k >= Key.NumPad0 && k <= Key.NumPad9 ? k - Key.NumPad0 : -1;
            if (start.Visibility == Visibility.Visible)
            {
                if (k == Key.Escape && !repeat) { if (Lib != null) start.Visibility = Visibility.Collapsed; }
                else if (k == Key.Q && !repeat) Close();
                else if (digit >= 1 && digit <= Settings.Recent.Count && !repeat) Open(Settings.Recent[digit - 1]); return true;
            }
            // Movement repeats while a key is held; anything that marks a photo needs its own key press.
            int cols = gridOn ? Grid.Cols : 1, gi = cullOn ? Grid.Index : Index, end = Math.Max(0, Grid.Items.Count - 1);
            Action<int> move = i =>
            {
                if (cullOn) { SetGridIndex(i); return; }
                if (gridOn && shift) { if (Grid.Marked.Count == 0) anchor = Index; MarkRange(anchor, Math.Max(0, Math.Min(end, i))); } else if (gridOn) Grid.Marked.Clear();
                Go(i, i < Index ? -1 : 1);
            };
            switch (k)
            {
                case Key.Right: move(gi + 1); return true;
                case Key.Left: move(gi - 1); return true;
                case Key.Down: if (pairOn) { if (!repeat) Side(!leftActive); } else move(gridOn ? Math.Min(gi + cols, Math.Max(gi, end)) : gi + 1); return true;
                case Key.Up: if (pairOn) { if (!repeat) Side(!leftActive); } else move(gridOn ? (gi >= cols ? gi - cols : gi) : gi - 1); return true;
                case Key.PageDown: move(Math.Min(gi + (gridOn ? Grid.PageSize : 10), end)); return true;
                case Key.PageUp: move(Math.Max(0, gi - (gridOn ? Grid.PageSize : 10))); return true;
                case Key.Home: move(0); return true;
                case Key.End: move(end); return true;
            }
            if (repeat && !(k == Key.Back || ctrl && (k == Key.Z || k == Key.Y))) return true;
            if (cullOn)
            {
                if (k == Key.Space) ToggleSpare(); else if (k == Key.Enter) CloseCull(true); else if (k == Key.Escape || k == Key.B) CloseCull(false);
                else if (k == Key.OemPlus || k == Key.Add || k == Key.OemCloseBrackets) { level = Math.Min(Judge.Max, level + 1); FillCull(); }
                else if (k == Key.OemMinus || k == Key.Subtract || k == Key.OemOpenBrackets) { level = Math.Max(0, level - 1); FillCull(); }
                return true;
            }
            if (ctrl)
            {
                if (k == Key.Z) Undo(shift); else if (k == Key.Y) Undo(true);
                else if (k == Key.A) { if (!gridOn) ShowGrid(true); MarkRange(0, List.Count - 1); Show(lastDir); }
                return true;
            }
            if (digit >= 0 && digit <= 5) { if (shift) { MinScore = digit; Settle(Cur); } else Score(digit); return true; }
            switch (k)
            {
                case Key.Space: Toggle(); break;
                case Key.P: SetMark(Mark.Selected); break;
                case Key.U: SetMark(Mark.None); break;
                case Key.X: case Key.Delete: SetMark(View == View.All || View == View.Unselected ? Mark.Discarded : Mark.None); break;
                case Key.Back: Undo(false); break;
                case Key.Tab: SetView(View == View.Selected ? View.Unselected : View.Selected); break;
                case Key.S: SetView(View.Selected); break;
                case Key.N: SetView(View.Unselected); break;
                case Key.A: SetView(View.All); break;
                case Key.R: SetView(View == View.Discarded ? View.All : View.Discarded); break;
                case Key.T: SetSort((Order)(((int)Lib.Order + 1) % 4)); break;
                case Key.C: SetPair(!pairOn); break;
                case Key.G: ShowGrid(!gridOn); break;
                case Key.Z: if (!gridOn) { (pairOn ? (leftActive ? LeftPic : RightPic) : Pic).ToggleZoom(null); ShowKeys(); } break;
                case Key.Enter: if (gridOn) ShowGrid(false); break;
                case Key.B: OpenCull(); break;
                case Key.M: Settings.Advance = !Settings.Advance; Settings.Save(); Toast(Settings.Advance ? "Scoring now moves to the next photo." : "Scoring now stays on the photo.", 2.5); break;
                case Key.H: chrome = !chrome; ShowInfo(); UpdateLayout(); Arrange(); Show(lastDir); if (!chrome) Toast("Everything else is hidden. Press H to bring it back.", 4); else toast.Visibility = Visibility.Collapsed; break;
                case Key.F: if (Lib.Pending > 0) Finish(null, null); else Toast(Lib.Count(Mark.Selected) > 0 ? "Everything you selected is already in the Selected folder. Press E to open it." : "Nothing selected yet. Press Space on the photos you like.", 3.5); break;
                case Key.E: if (Directory.Exists(Lib.SelectedFolder)) Process.Start("explorer.exe", "\"" + Lib.SelectedFolder + "\""); else Toast("There's no Selected folder yet. Press F to move your selected photos into it.", 3); break;
                case Key.Escape:
                    if (!chrome) { Press(Key.H, false, false, false); break; }
                    if (pairOn && RightPic.Zoomed) RightPic.ToggleZoom(null); else if (!pairOn && Pic.Zoomed) Pic.ToggleZoom(null); else if (Grid.Marked.Count > 0) { Grid.Marked.Clear(); Show(lastDir); }
                    else if (pairOn) SetPair(false); else if (gridOn) ShowGrid(false); else if (View != View.All) SetView(View.All); else ShowStart(); ShowKeys(); break;
                default: return false;
            }
            return true;
        }

        // ---- housekeeping ----

        /// Dates arrive as files are read. Put the photos in order again when they do, without leaving the current one.
        void Resort() { if (Lib.Order == Order.BestScore || Lib.Order == Order.Name || !Lib.Sort(Lib.Order)) return; bool la = leftActive; var marks = Grid.Marked.ToList(); Rebuild(Cur); foreach (var p in marks) Grid.Marked.Add(p); if (la) Side(true); }

        void ShowProgress()
        {
            int wait = Lib.Pending; progress.Text = (wait > 0 ? wait + " to move when you finish" : "") + (Scan.Finished ? "" : (wait > 0 ? "\n" : "") + "Checking for blur: " + Scan.Done + " of " + Scan.Total);
        }
        void OnTick(object s, EventArgs e)
        {
            ticks++; if (toast.Visibility == Visibility.Visible && DateTime.UtcNow > toastEnd) toast.Visibility = Visibility.Collapsed;
            if (Lib == null || Scan == null) return;
            if (dirty) { dirty = false; strip.InvalidateVisual(); if (gridOn) Grid.InvalidateVisual(); if (Pic.Img == null || pairOn && (LeftPic.Img == null || RightPic.Img == null)) ShowPicture(); }
            if (ticks % 8 != 0) return;
            if (sortedAt < 1 && Scan.HeadersDone) { sortedAt = 1; Resort(); } if (sortedAt < 2 && Scan.Finished) { sortedAt = 2; Resort(); }
            ShowProgress();
            if (cullOn && !Scan.Finished) FillCull(); else if (cullOn) ShowHead();
            if (Scan.Finished && !saved) { saved = true; Lib.SaveSoon(); if (cullOn) FillCull(); }
            if (Cur != null && ((warn.Text == "") != (Judge.Problem(Cur, Judge.Default) == null) || !detail.Text.Contains("ISO") && Cur.Meta != null && Cur.Meta.Iso > 0)) ShowInfo();
            if (Lib.SaveError != null) { Toast("Scores and picks can't be saved in this folder. " + Lib.SaveError, 6); Lib.SaveError = null; }
        }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!ForceClose && Lib != null && Lib.Pending > 0) { e.Cancel = true; help.Visibility = Visibility.Collapsed; Finish(delegate { ForceClose = true; Dispatcher.BeginInvoke(new Action(Close)); }, "quit"); return; }
            CloseLib();
        }
    }
}
