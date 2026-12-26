// Starting up, the menu bar and quitting.
import AppKit

final class App: NSObject, NSApplicationDelegate {
    var main: Main!, waiting: String?
    func applicationDidFinishLaunching(_ n: Notification) {
        Settings.load(); let s = NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1400, height: 900)
        main = Main(frame: s.insetBy(dx: s.width * 0.06, dy: s.height * 0.06)); main.window.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true); main.window.toggleFullScreen(nil)
        if let w = waiting ?? CommandLine.arguments.dropFirst().first(where: { FileManager.default.fileExists(atPath: $0) }) { main.open(w) }
    }
    /// A folder dropped on the Dock icon, or opened with "Open With".
    func application(_ a: NSApplication, open urls: [URL]) { if let u = urls.first { if main == nil { waiting = u.path } else { main.open(u.path) } } }
    func applicationShouldTerminate(_ a: NSApplication) -> NSApplication.TerminateReply { main == nil || main.canQuit() ? .terminateNow : .terminateLater }
    func applicationSupportsSecureRestorableState(_ a: NSApplication) -> Bool { true }
    @objc func openFolder() { main.browse() }
    @objc func undoIt() { main.undo(redo: false) }
    @objc func redoIt() { main.undo(redo: true) }
    @objc func allIt() { main.highlightAll() }
    @objc func keys() { main.press("f1") }
    @objc func site() { NSWorkspace.shared.open(URL(string: "https://bruhautomation.com/keepers/")!) }

    func menu() -> NSMenu {
        let bar = NSMenu(); func sub(_ t: String) -> NSMenu { let i = NSMenuItem(), m = NSMenu(title: t); i.submenu = m; bar.addItem(i); return m }
        func add(_ m: NSMenu, _ t: String, _ a: Selector, _ k: String = "", _ mods: NSEvent.ModifierFlags = .command, mine: Bool = false) { let i = NSMenuItem(title: t, action: a, keyEquivalent: k); i.keyEquivalentModifierMask = mods; if mine { i.target = self }; m.addItem(i) }
        let a = sub("Keepers"); add(a, "About Keepers", #selector(NSApplication.orderFrontStandardAboutPanel(_:))); a.addItem(.separator()); add(a, "Hide Keepers", #selector(NSApplication.hide(_:)), "h"); add(a, "Hide Others", #selector(NSApplication.hideOtherApplications(_:)), "h", [.command, .option]); a.addItem(.separator()); add(a, "Quit Keepers", #selector(NSApplication.terminate(_:)), "q")
        let f = sub("File"); add(f, "Open Folder…", #selector(openFolder), "o", mine: true); add(f, "Close", #selector(NSWindow.performClose(_:)), "w")
        let e = sub("Edit"); add(e, "Undo", #selector(undoIt), "z", mine: true); add(e, "Redo", #selector(redoIt), "z", [.command, .shift], mine: true); add(e, "Highlight All", #selector(allIt), "a", mine: true)
        let w = sub("Window"); add(w, "Minimize", #selector(NSWindow.performMiniaturize(_:)), "m"); add(w, "Enter Full Screen", #selector(NSWindow.toggleFullScreen(_:)), "f", [.command, .control]); NSApp.windowsMenu = w
        let h = sub("Help"); add(h, "All Shortcuts", #selector(keys), "/", [.command, .shift], mine: true); add(h, "Keepers Website", #selector(site), mine: true); return bar
    }
}

@main enum Program {
    static func main() {
        let a = NSApplication.shared
        #if TESTS
        a.setActivationPolicy(.accessory); exit(Tests.run(Array(CommandLine.arguments.dropFirst())))
        #else
        let d = App(); a.delegate = d; a.setActivationPolicy(.regular); a.mainMenu = d.menu(); withExtendedLifetime(d) { a.run() }
        #endif
    }
}
