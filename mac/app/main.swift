// DeckMate Mini — native Mac shell around DeckMate-Mini.html.
//
// The deck/playout logic lives entirely in the HTML page (so the browser version and the app
// stay identical). This file adds what a browser can't do well:
//   • a real app window with no tabs, and a native "decks are playing" confirmation on close/quit
//     (a sheet, so audio keeps playing while you decide)
//   • reading the chosen folder directly, and reopening it on the next launch
//   • keeping the Mac from idle-sleeping while a deck is playing
//
// The page is served from a private "deckmate://app/" scheme; audio files are served from the
// chosen folder at "deckmate://app/file?path=…" (optionally with start/end byte ranges).

import AVFoundation
import Cocoa
import WebKit

let audioExtensions: Set<String> = ["mp3", "m4a", "aac", "wav", "aif", "aiff", "flac", "ogg", "oga", "opus", "caf"]

// MARK: - Serving the page and audio files to the web view

final class AppSchemeHandler: NSObject, WKURLSchemeHandler {
    private let pageURL: URL
    /// Folders the operator has chosen this session; only audio files inside these are served.
    private var allowedRoots: [String] = []
    private var activeTasks = Set<ObjectIdentifier>()
    private let ioQueue = DispatchQueue(label: "deckmate.file-io", qos: .userInitiated, attributes: .concurrent)

    init(pageURL: URL) { self.pageURL = pageURL }

    func allow(root: URL) {
        let path = root.standardizedFileURL.path
        if !allowedRoots.contains(path) { allowedRoots.append(path) }
    }

    func webView(_ webView: WKWebView, start task: WKURLSchemeTask) {
        guard let url = task.request.url else { return finish(task, status: 400) }
        activeTasks.insert(ObjectIdentifier(task))

        switch url.path {
        case "", "/", "/index.html":
            serve(task, url: url, file: pageURL, mime: "text/html; charset=utf-8", range: nil)
        case "/file":
            var query: [String: String] = [:]
            for item in URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems ?? [] {
                query[item.name] = item.value ?? ""
            }
            guard let raw = query["path"], !raw.isEmpty else { return finish(task, status: 400) }
            let file = URL(fileURLWithPath: raw).standardizedFileURL
            guard audioExtensions.contains(file.pathExtension.lowercased()),
                  allowedRoots.contains(where: { file.path.hasPrefix($0.hasSuffix("/") ? $0 : $0 + "/") })
            else { return finish(task, status: 403) }
            var range: (Int, Int)?
            if let s = query["start"].flatMap(Int.init), let e = query["end"].flatMap(Int.init) { range = (s, max(s, e)) }
            serve(task, url: url, file: file, mime: mimeType(for: file), range: range)
        default:
            finish(task, status: 404)
        }
    }

    func webView(_ webView: WKWebView, stop task: WKURLSchemeTask) {
        activeTasks.remove(ObjectIdentifier(task))
    }

    private func serve(_ task: WKURLSchemeTask, url: URL, file: URL, mime: String, range: (Int, Int)?) {
        ioQueue.async {
            var data: Data?
            if let (start, end) = range {
                if let handle = try? FileHandle(forReadingFrom: file) {
                    defer { try? handle.close() }
                    if (try? handle.seek(toOffset: UInt64(start))) != nil {
                        data = (try? handle.read(upToCount: end - start)) ?? Data()
                    }
                }
            } else {
                data = try? Data(contentsOf: file, options: .mappedIfSafe)
            }
            DispatchQueue.main.async {
                guard self.activeTasks.contains(ObjectIdentifier(task)) else { return }
                guard let data else { return self.finish(task, status: 404) }
                let response = HTTPURLResponse(url: url, statusCode: 200, httpVersion: "HTTP/1.1", headerFields: [
                    "Content-Type": mime,
                    "Content-Length": String(data.count),
                    "Cache-Control": "no-store",
                ])!
                task.didReceive(response)
                task.didReceive(data)
                task.didFinish()
                self.activeTasks.remove(ObjectIdentifier(task))
            }
        }
    }

    private func finish(_ task: WKURLSchemeTask, status: Int) {
        guard activeTasks.contains(ObjectIdentifier(task)) || status == 400 else { return }
        activeTasks.remove(ObjectIdentifier(task))
        let response = HTTPURLResponse(url: task.request.url ?? URL(string: "deckmate://app/")!,
                                       statusCode: status, httpVersion: "HTTP/1.1",
                                       headerFields: ["Content-Length": "0"])!
        task.didReceive(response)
        task.didReceive(Data())
        task.didFinish()
    }

    private func mimeType(for file: URL) -> String {
        switch file.pathExtension.lowercased() {
        case "mp3": return "audio/mpeg"
        case "m4a", "aac": return "audio/mp4"
        case "wav": return "audio/wav"
        case "aif", "aiff": return "audio/aiff"
        case "flac": return "audio/flac"
        case "ogg", "oga", "opus": return "audio/ogg"
        case "caf": return "audio/x-caf"
        default: return "application/octet-stream"
        }
    }
}

// MARK: - Folder scanning

func scanFolder(_ root: URL) -> [[String: Any]] {
    let rootURL = root.standardizedFileURL
    let rootDepth = rootURL.pathComponents.count
    let keys: [URLResourceKey] = [.isRegularFileKey, .fileSizeKey]
    guard let enumerator = FileManager.default.enumerator(
        at: rootURL, includingPropertiesForKeys: keys,
        options: [.skipsHiddenFiles, .skipsPackageDescendants]) else { return [] }

    var files: [[String: Any]] = []
    for case let url as URL in enumerator {
        guard audioExtensions.contains(url.pathExtension.lowercased()),
              let values = try? url.resourceValues(forKeys: Set(keys)),
              values.isRegularFile == true else { continue }
        let file = url.standardizedFileURL
        let relative = [rootURL.lastPathComponent] + file.pathComponents.dropFirst(rootDepth)
        files.append(["path": file.path, "rel": relative.joined(separator: "/"), "size": values.fileSize ?? 0])
    }
    return files
}

// MARK: - App

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate,
    WKScriptMessageHandler, WKNavigationDelegate, WKUIDelegate {

    private var window: NSWindow!
    private var webView: WKWebView!
    private var schemeHandler: AppSchemeHandler!
    private var busy = false               // a deck is playing or paused
    private var sleepActivity: NSObjectProtocol?
    private var folderGeneration = 0
    private var pageReady = false
    private let defaults = UserDefaults.standard

    private let env = ProcessInfo.processInfo.environment
    private var selfTest: Bool { env["DECKMATE_SELFTEST"] == "1" }

    func applicationDidFinishLaunching(_ notification: Notification) {
        buildMenu()

        guard let page = Bundle.main.url(forResource: "DeckMate-Mini", withExtension: "html") else {
            let alert = NSAlert()
            alert.messageText = "DeckMate Mini is incomplete"
            alert.informativeText = "DeckMate-Mini.html is missing from the app bundle. Rebuild the app."
            alert.runModal()
            NSApp.terminate(nil)
            return
        }
        schemeHandler = AppSchemeHandler(pageURL: page)

        let config = WKWebViewConfiguration()
        config.setURLSchemeHandler(schemeHandler, forURLScheme: "deckmate")
        config.mediaTypesRequiringUserActionForPlayback = []
        config.userContentController.add(self, name: "deckmate")
        let savedSettings = defaults.string(forKey: "settings") ?? "null"
        config.userContentController.addUserScript(WKUserScript(
            source: "window.__deckmateNativeSettings = \(savedSettings);",
            injectionTime: .atDocumentStart, forMainFrameOnly: true))

        webView = WKWebView(frame: .zero, configuration: config)
        webView.navigationDelegate = self
        webView.uiDelegate = self
        if #available(macOS 13.3, *) { webView.isInspectable = true }

        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1280, height: 820),
                          styleMask: [.titled, .closable, .miniaturizable, .resizable],
                          backing: .buffered, defer: false)
        window.title = "DeckMate Mini"
        window.minSize = NSSize(width: 900, height: 600)
        window.contentView = webView
        window.delegate = self
        window.isReleasedWhenClosed = false
        window.center()
        window.setFrameAutosaveName("DeckMateMiniMain")
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)

        webView.load(URLRequest(url: URL(string: "deckmate://app/")!))

        if selfTest {
            DispatchQueue.main.asyncAfter(deadline: .now() + 60) {
                print("SELFTEST: timed out")
                exit(2)
            }
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    // MARK: Closing safely

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        guard busy else { return true }
        confirmStop(action: "Close") { [weak self] ok in
            guard ok, let self else { return }
            self.busy = false
            self.window.close()
        }
        return false
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard busy, window.isVisible || window.isMiniaturized else { return .terminateNow }
        confirmStop(action: "Quit") { ok in NSApp.reply(toApplicationShouldTerminate: ok) }
        return .terminateLater
    }

    /// Asks in a sheet, which doesn't interrupt the web view — audio keeps playing while it's up.
    private func confirmStop(action: String, completion: @escaping (Bool) -> Void) {
        if window.attachedSheet != nil { completion(false); return }
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = "Decks are still playing"
        alert.informativeText = "\(action == "Quit" ? "Quitting" : "Closing") DeckMate Mini will stop all audio."
        alert.addButton(withTitle: "Keep Playing")
        alert.addButton(withTitle: action)
        alert.beginSheetModal(for: window) { response in
            completion(response == .alertSecondButtonReturn)
        }
    }

    // MARK: Messages from the page

    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        guard let body = message.body as? [String: Any], let type = body["type"] as? String else { return }
        switch type {
        case "chooseFolder":
            chooseFolder(nil)
        case "state":
            busy = body["busy"] as? Bool ?? false
            setKeepAwake(body["playing"] as? Bool ?? false)
        case "saveSettings":
            if let settings = body["settings"],
               let data = try? JSONSerialization.data(withJSONObject: settings),
               let json = String(data: data, encoding: .utf8) {
                defaults.set(json, forKey: "settings")
            }
        default:
            break
        }
    }

    private func setKeepAwake(_ playing: Bool) {
        if playing, sleepActivity == nil {
            sleepActivity = ProcessInfo.processInfo.beginActivity(
                options: [.userInitiated, .idleSystemSleepDisabled],
                reason: "DeckMate Mini is playing audio")
        } else if !playing, let activity = sleepActivity {
            ProcessInfo.processInfo.endActivity(activity)
            sleepActivity = nil
        }
    }

    // MARK: Folder

    @objc func chooseFolder(_ sender: Any?) {
        guard window.attachedSheet == nil else { return }
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.prompt = "Choose"
        panel.message = "Choose the folder of audio to use"
        if let last = defaults.string(forKey: "lastFolder") {
            panel.directoryURL = URL(fileURLWithPath: last).deletingLastPathComponent()
        }
        panel.beginSheetModal(for: window) { [weak self] response in
            guard response == .OK, let url = panel.url else { return }
            self?.loadFolder(url, remember: true)
        }
    }

    private func loadFolder(_ url: URL, remember: Bool) {
        folderGeneration += 1
        let generation = folderGeneration
        schemeHandler.allow(root: url)
        if remember { defaults.set(url.path, forKey: "lastFolder") }

        DispatchQueue.global(qos: .userInitiated).async {
            let files = scanFolder(url)
            DispatchQueue.main.async {
                guard generation == self.folderGeneration else { return }
                self.callPage("folderLoaded", ["root": url.lastPathComponent, "files": files])
                if self.selfTest { self.runSelfTest() }
                self.measureDurations(files.compactMap { $0["path"] as? String }, generation: generation)
            }
        }
    }

    /// Track lengths for the library list, worked out natively in the background.
    private func measureDurations(_ paths: [String], generation: Int) {
        DispatchQueue.global(qos: .utility).async {
            var batch: [String: Double] = [:]
            func flush() {
                let send = batch
                batch = [:]
                DispatchQueue.main.async {
                    if generation == self.folderGeneration { self.callPage("durations", send) }
                }
            }
            for path in paths {
                if generation != self.folderGeneration { return }
                if let file = try? AVAudioFile(forReading: URL(fileURLWithPath: path)),
                   file.processingFormat.sampleRate > 0 {
                    batch[path] = Double(file.length) / file.processingFormat.sampleRate
                }
                if batch.count >= 25 { flush() }
            }
            if !batch.isEmpty { flush() }
        }
    }

    private func callPage(_ function: String, _ payload: Any) {
        guard let data = try? JSONSerialization.data(withJSONObject: payload),
              let json = String(data: data, encoding: .utf8) else { return }
        webView.evaluateJavaScript("window.deckmateNative && window.deckmateNative.\(function)(\(json))")
    }

    // MARK: Web view

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        guard !pageReady else { return }
        pageReady = true
        let args = ProcessInfo.processInfo.arguments
        if let i = args.firstIndex(of: "--folder"), i + 1 < args.count {
            loadFolder(URL(fileURLWithPath: args[i + 1]), remember: false)
        } else if let last = defaults.string(forKey: "lastFolder") {
            var isDir: ObjCBool = false
            if FileManager.default.fileExists(atPath: last, isDirectory: &isDir), isDir.boolValue {
                loadFolder(URL(fileURLWithPath: last), remember: false)
            } else {
                callPage("folderError", "Last folder not found: \(last) — choose a folder")
            }
        }
    }

    /// Only the app's own page may load in the window (e.g. a stray drop must never navigate away).
    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction,
                 decisionHandler: @escaping @MainActor @Sendable (WKNavigationActionPolicy) -> Void) {
        decisionHandler(action.request.url?.scheme == "deckmate" ? .allow : .cancel)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        pageReady = false
        busy = false
        setKeepAwake(false)
        webView.load(URLRequest(url: URL(string: "deckmate://app/")!))
    }

    func webView(_ webView: WKWebView, runJavaScriptConfirmPanelWithMessage message: String,
                 initiatedByFrame frame: WKFrameInfo, completionHandler: @escaping @MainActor @Sendable (Bool) -> Void) {
        guard window.attachedSheet == nil else { return completionHandler(false) }
        let alert = NSAlert()
        alert.messageText = message
        alert.addButton(withTitle: "OK")
        alert.addButton(withTitle: "Cancel")
        alert.beginSheetModal(for: window) { completionHandler($0 == .alertFirstButtonReturn) }
    }

    func webView(_ webView: WKWebView, runJavaScriptAlertPanelWithMessage message: String,
                 initiatedByFrame frame: WKFrameInfo, completionHandler: @escaping @MainActor @Sendable () -> Void) {
        guard window.attachedSheet == nil else { return completionHandler() }
        let alert = NSAlert()
        alert.messageText = message
        alert.beginSheetModal(for: window) { _ in completionHandler() }
    }

    func webView(_ webView: WKWebView, runOpenPanelWith parameters: WKOpenPanelParameters,
                 initiatedByFrame frame: WKFrameInfo, completionHandler: @escaping @MainActor @Sendable ([URL]?) -> Void) {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = parameters.allowsDirectories
        panel.canChooseFiles = !parameters.allowsDirectories
        panel.allowsMultipleSelection = parameters.allowsMultipleSelection
        panel.beginSheetModal(for: window) { completionHandler($0 == .OK ? panel.urls : nil) }
    }

    // MARK: Menu

    private func buildMenu() {
        let main = NSMenu()

        let appMenu = NSMenu()
        appMenu.addItem(withTitle: "About DeckMate Mini",
                        action: #selector(NSApplication.orderFrontStandardAboutPanel(_:)), keyEquivalent: "")
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Hide DeckMate Mini", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h")
        let hideOthers = appMenu.addItem(withTitle: "Hide Others",
                                         action: #selector(NSApplication.hideOtherApplications(_:)), keyEquivalent: "h")
        hideOthers.keyEquivalentModifierMask = [.command, .option]
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Quit DeckMate Mini", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        addSubmenu(appMenu, to: main)

        let fileMenu = NSMenu(title: "File")
        let choose = fileMenu.addItem(withTitle: "Choose Folder…", action: #selector(chooseFolder(_:)), keyEquivalent: "o")
        choose.target = self
        fileMenu.addItem(.separator())
        fileMenu.addItem(withTitle: "Close Window", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        addSubmenu(fileMenu, to: main)

        let editMenu = NSMenu(title: "Edit")
        editMenu.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
        let redo = editMenu.addItem(withTitle: "Redo", action: Selector(("redo:")), keyEquivalent: "z")
        redo.keyEquivalentModifierMask = [.command, .shift]
        editMenu.addItem(.separator())
        editMenu.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        editMenu.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        editMenu.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        editMenu.addItem(withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        addSubmenu(editMenu, to: main)

        let windowMenu = NSMenu(title: "Window")
        windowMenu.addItem(withTitle: "Minimize", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m")
        windowMenu.addItem(withTitle: "Zoom", action: #selector(NSWindow.performZoom(_:)), keyEquivalent: "")
        addSubmenu(windowMenu, to: main)
        NSApp.windowsMenu = windowMenu

        NSApp.mainMenu = main
    }

    private func addSubmenu(_ menu: NSMenu, to main: NSMenu) {
        let item = NSMenuItem()
        item.submenu = menu
        main.addItem(item)
    }

    // MARK: Automated check (used by the GitHub build, not by operators)

    private func runSelfTest() {
        let script = """
        const dm = window.__deckmate;
        const wait = ms => new Promise(r => setTimeout(r, ms));
        if (!dm.library.entries.length) return { ok: false, error: "no files listed" };
        const tagged = dm.library.entries.find(e => /\\.mp3$/i.test(e.file.name)) || dm.library.entries[0];
        const deck = dm.decks[0];
        await deck.load(tagged);
        if (deck.state !== "loaded") return { ok: false, error: "load failed: " + deck.status };
        deck.play();
        await wait(1500);
        const position = deck.position;
        for (let i = 0; i < 30 && dm.library.entries.some(e => e.duration == null); i++) await wait(200);
        let storage = false;
        try { localStorage.setItem("t", "1"); storage = localStorage.getItem("t") === "1"; } catch (e) {}
        return {
          ok: true, files: dm.library.entries.length, deckState: deck.state, position,
          audioContext: deck.gain ? deck.gain.context.state : "none",
          loadedTitle: deck.track.title, loadedArtist: deck.track.artist, introMs: deck.track.introMs,
          entries: dm.library.entries.map(e => ({ title: e.title, artist: e.artist, folder: e.folder,
            duration: e.duration, introMs: e.introMs, australian: e.australian, explicit: e.explicit })),
          localStorage: storage
        };
        """
        webView.callAsyncJavaScript(script, arguments: [:], in: nil, in: .page) { [weak self] result in
            var report: [String: Any]
            switch result {
            case .success(let value): report = value as? [String: Any] ?? ["ok": false, "error": "no result"]
            case .failure(let error): report = ["ok": false, "error": error.localizedDescription]
            }
            let data = (try? JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys])) ?? Data()
            let text = String(data: data, encoding: .utf8) ?? "{}"
            print("SELFTEST:\n\(text)")
            if let out = self?.env["DECKMATE_SELFTEST_OUT"] { try? text.write(toFile: out, atomically: true, encoding: .utf8) }
            let finish: () -> Void = { exit((report["ok"] as? Bool) == true ? 0 : 1) }
            guard let self, let shot = self.env["DECKMATE_SELFTEST_SHOT"] else { return finish() }
            self.webView.takeSnapshot(with: nil) { image, _ in
                if let tiff = image?.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
                   let png = rep.representation(using: .png, properties: [:]) {
                    try? png.write(to: URL(fileURLWithPath: shot))
                }
                finish()
            }
        }
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.regular)
app.run()
