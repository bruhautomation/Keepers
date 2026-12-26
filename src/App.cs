using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

[assembly: AssemblyTitle("Keepers")]
[assembly: AssemblyProduct("Keepers")]
[assembly: AssemblyCompany("BRUH Automation")]
[assembly: AssemblyCopyright("Copyright (c) 2026 BRUH Automation. MIT licence.")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace Keepers
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            ThreadPool.SetMinThreads(16, 8); var app = new Application(); Settings.Load(); var w = new MainWindow();
            app.DispatcherUnhandledException += (s, e) => { e.Handled = true; w.Toast("Something went wrong: " + e.Exception.Message, 8); };
            app.SessionEnding += delegate { w.ForceClose = true; };   // Windows is shutting down: marks are saved, so don't hold it up
            if (args.Length > 0) w.ContentRendered += delegate { w.Open(args[0]); };
            app.Run(w);
        }
    }

    /// Recent folders and preferences, in %APPDATA%\Keepers.
    public static class Settings
    {
        /// With a file called portable.txt beside Keepers.exe, settings stay in that folder instead, so it can live on a USB stick.
        public static string Dir = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable.txt")) ? AppDomain.CurrentDomain.BaseDirectory
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Keepers");
        public static List<string> Recent = new List<string>(); public static bool Advance; public static Order Order;
        public static void Load()
        {
            try { foreach (var l in File.ReadAllLines(Path.Combine(Dir, "settings.txt"))) if (l == "advance") Advance = true; else if (l.StartsWith("sort ")) Order = (Order)Enum.Parse(typeof(Order), l.Substring(5)); else if (l.StartsWith("folder ")) Recent.Add(l.Substring(7)); } catch (Exception) { }
        }
        public static void Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllLines(Path.Combine(Dir, "settings.txt"), (Advance ? new[] { "advance" } : new string[0]).Concat(new[] { "sort " + Order }).Concat(Recent.Select(r => "folder " + r))); } catch (Exception) { }
        }
        public static void AddRecent(string f) { Recent.RemoveAll(r => string.Equals(r, f, StringComparison.OrdinalIgnoreCase)); Recent.Insert(0, f); if (Recent.Count > 6) Recent.RemoveRange(6, Recent.Count - 6); Save(); }
    }

    /// The normal Windows folder dialog (WPF on .NET Framework doesn't expose it).
    public static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class Dialog { }
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner); void SetFileTypes(uint n, IntPtr t); void SetFileTypeIndex(uint i); void GetFileTypeIndex(out uint i); void Advise(IntPtr e, out uint c); void Unadvise(uint c);
            void SetOptions(uint o); void GetOptions(out uint o); void SetDefaultFolder(IShellItem i); void SetFolder(IShellItem i); void GetFolder(out IShellItem i); void GetCurrentSelection(out IShellItem i);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string n); void GetFileName(out IntPtr n); void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string t); void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string t);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string t); void GetResult(out IShellItem i);
        }
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { void BindToHandler(IntPtr c, ref Guid b, ref Guid r, out IntPtr p); void GetParent(out IShellItem i); void GetDisplayName(uint k, [MarshalAs(UnmanagedType.LPWStr)] out string n); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string p, IntPtr c, ref Guid r, out IShellItem i);

        public static string Show(Window owner, string from)
        {
            var d = (IFileDialog)new Dialog(); uint o; d.GetOptions(out o); d.SetOptions(o | 0x20 | 0x40); d.SetTitle("Choose a folder of photos"); IShellItem it;
            try { if (from != null && Directory.Exists(from)) { var g = typeof(IShellItem).GUID; SHCreateItemFromParsingName(from, IntPtr.Zero, ref g, out it); d.SetFolder(it); } } catch (Exception) { }
            if (d.Show(new WindowInteropHelper(owner).Handle) != 0) return null; d.GetResult(out it); string p; it.GetDisplayName(0x80058000, out p); return p;
        }
    }
}
