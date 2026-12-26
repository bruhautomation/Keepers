// Key-shaped buttons: used for the bar along the bottom, the side panel and the overlays.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Keepers
{
    /// One shortcut: "← →" makes two key caps. Clicking it does the same as pressing the key.
    /// With "← →", First belongs to the left-hand cap.
    public class Hint { public string Keys, Text; public Brush Color; public Action Do, First; }

    /// Lets screen readers find a hint and press it like a button.
    public class HintItem : StackPanel
    {
        public Hint Hint; protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }
        class Peer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            readonly Hint h; public Peer(HintItem i) : base(i) { h = i.Hint; }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Button; }
            protected override string GetNameCore() { return h.Text + ", " + h.Keys; }
            protected override bool IsControlElementCore() { return true; }
            public override object GetPattern(PatternInterface p) { return p == PatternInterface.Invoke && h.Do != null ? this : base.GetPattern(p); }
            public void Invoke() { h.Do(); }
        }
    }

    public static class KeyUi
    {
        public static TextBlock Text(string s, double size, Brush b, bool bold = false)
        { return new TextBlock { Text = s, FontSize = size, Foreground = b, FontFamily = Look.Font, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center }; }

        public static Border Cap(string key, double size, Brush color = null)
        {
            var t = Text(key, size, Look.Ink, true); t.HorizontalAlignment = HorizontalAlignment.Center;
            return new Border { Background = color ?? Look.Cap, CornerRadius = new CornerRadius(5), BorderBrush = Look.CapEdge, BorderThickness = new Thickness(0, 0, 0, color == null ? 3 : 0), Padding = new Thickness(size * .5, 2, size * .5, color == null ? 2 : 5), MinWidth = size * 1.9, Child = t, VerticalAlignment = VerticalAlignment.Center };
        }
        public static StackPanel Item(Hint h, double size)
        {
            var p = new HintItem { Hint = h, Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Margin = new Thickness(0, 4, 0, 4) };
            foreach (var k in h.Keys.Split(' ')) { var c = Cap(k, size, h.Color); c.Margin = new Thickness(0, 0, 4, 0); if (h.First != null && p.Children.Count == 0) c.MouseLeftButtonDown += (s, e) => { e.Handled = true; h.First(); }; p.Children.Add(c); }
            var t = Text(h.Text, size + 1, Look.Text); t.Margin = new Thickness(5, 0, 0, 1); p.Children.Add(t);
            if (h.Do != null) { p.Cursor = Cursors.Hand; p.MouseLeftButtonDown += (s, e) => { e.Handled = true; h.Do(); }; } return p;
        }
        public static void Fill(Panel into, IEnumerable<Hint> hints, double size, double gap)
        {
            into.Children.Clear(); foreach (var h in hints) { var i = Item(h, size); i.Margin = new Thickness(gap / 2, 4, gap / 2, 4); into.Children.Add(i); }
        }
    }

    /// A full-width bar of shortcuts that only rebuilds when they change.
    public class KeyBar : Border
    {
        readonly WrapPanel row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center }; string now;
        public string Shown { get { return now; } }
        public KeyBar() { Background = Look.Panel; BorderBrush = Look.Line; BorderThickness = new Thickness(0, 1, 0, 0); Padding = new Thickness(8, 6, 8, 6); Child = row; }
        public void Show(List<Hint> hints) { string sig = string.Join("|", hints.Select(h => h.Keys + "=" + h.Text)); if (sig == now) return; now = sig; list = hints; KeyUi.Fill(row, hints, size, size * 1.6); }
        List<Hint> list; double size = 16;
        public void Fit(double width) { double s = width >= 2300 ? 19 : width >= 1900 ? 16.5 : 14; if (s == size) return; size = s; if (list != null) KeyUi.Fill(row, list, size, size * 1.6); }
    }

    /// Heading above each photo in the comparison: whether it's in, and which one the keys act on.
    public class PaneHead : Border
    {
        readonly StackPanel left = new StackPanel { Orientation = Orientation.Horizontal }; readonly TextBlock info = KeyUi.Text("", 15, Look.Dim), stars = KeyUi.Text("", 20, Look.Star);
        public PaneHead() { Padding = new Thickness(14, 8, 14, 8); Height = 58; var d = new DockPanel(); DockPanel.SetDock(left, Dock.Left); d.Children.Add(left); info.HorizontalAlignment = HorizontalAlignment.Right; info.TextTrimming = TextTrimming.CharacterEllipsis; stars.FontFamily = Look.Symbols; stars.Margin = new Thickness(14, 0, 14, 0); DockPanel.SetDock(stars, Dock.Left); d.Children.Add(stars); d.Children.Add(info); Child = d; }
        public void Show(Photo p, bool active, string detail, string place, Action toggle)
        {
            Background = active ? Look.Raised : Look.Back; BorderBrush = active ? Look.Text : Look.Line; BorderThickness = new Thickness(0, 0, 0, active ? 3 : 1); left.Children.Clear(); if (p == null) { info.Text = stars.Text = ""; return; }
            left.Children.Add(StatePill(p, toggle)); var k = KeyUi.Item(active ? new Hint { Keys = "Space", Text = p.Mark == Mark.Selected ? "Unselect" : "Select", Do = toggle } : new Hint { Keys = "↑", Text = "Switch to this one" }, 14); k.Margin = new Thickness(16, 0, 0, 0); left.Children.Add(k);
            stars.Text = new string('★', p.Score); info.Inlines.Clear(); var bad = Judge.Problem(p, Judge.Default); if (bad != null) info.Inlines.Add(new System.Windows.Documents.Run((bad == "Blurry" ? "Looks blurry" : bad) + "    ") { Foreground = Look.Bad }); info.Inlines.Add(new System.Windows.Documents.Run(detail + "    " + p.Name + "    " + place));
        }
        public static Border StatePill(Photo p, Action toggle)
        {
            bool on = p.Mark == Mark.Selected, bad = p.Mark == Mark.Discarded; var t = KeyUi.Text(on ? "✓  Selected" : bad ? "✕  Discarded" : "Not selected", 17, on || bad ? Look.Ink : Look.Text, true); t.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new Border { Background = on ? Look.Good : bad ? Look.Bad : Look.Raised, BorderBrush = on ? Look.Good : bad ? Look.Bad : Look.Dim, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 6, 14, 7), Child = t, Cursor = Cursors.Hand };
            b.MouseLeftButtonDown += (s, e) => { e.Handled = true; toggle(); }; return b;
        }
    }
}
