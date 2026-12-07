import Cocoa

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var statusItem: NSStatusItem!
    private var statusMenuItem: NSMenuItem!
    private var toggleMenuItem: NSMenuItem!
    private var process: Process?
    private var logHandle: FileHandle?
    private var refreshTimer: Timer?

    private let fileManager = FileManager.default

    private var homeURL: URL {
        fileManager.homeDirectoryForCurrentUser
    }

    private var logURL: URL {
        homeURL.appendingPathComponent("Library/Logs/MouseBridge-client.log")
    }

    private var dataURL: URL {
        homeURL.appendingPathComponent(
            "Library/Application Support/MouseBridge",
            isDirectory: true)
    }

    private var clientURL: URL {
        let executable = Bundle.main.executableURL
            ?? URL(fileURLWithPath: CommandLine.arguments[0])
        return executable.deletingLastPathComponent()
            .appendingPathComponent("MouseBridge")
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        setupStatusItem()
        startClient()
        refreshTimer = Timer.scheduledTimer(
            timeInterval: 1.0,
            target: self,
            selector: #selector(refresh),
            userInfo: nil,
            repeats: true)
        updateMenu()
    }

    func applicationWillTerminate(_ notification: Notification) {
        refreshTimer?.invalidate()
        stopClientAndWait()
    }

    private func setupStatusItem() {
        statusItem = NSStatusBar.system.statusItem(
            withLength: NSStatusItem.variableLength)
        statusItem.isVisible = true

        if let button = statusItem.button {
            if let image = statusImage() {
                button.image = image
                button.imagePosition = .imageOnly
            } else {
                button.title = "MB"
                button.font = NSFont.systemFont(ofSize: 12, weight: .semibold)
            }
            button.toolTip = "MouseBridge"
        }

        let menu = NSMenu()
        menu.autoenablesItems = false

        statusMenuItem = NSMenuItem(
            title: "MouseBridge",
            action: nil,
            keyEquivalent: "")
        statusMenuItem.isEnabled = false
        menu.addItem(statusMenuItem)
        menu.addItem(.separator())

        toggleMenuItem = NSMenuItem(
            title: "停止客户端",
            action: #selector(toggleClient),
            keyEquivalent: "")
        toggleMenuItem.target = self
        menu.addItem(toggleMenuItem)

        let logItem = NSMenuItem(
            title: "打开日志",
            action: #selector(openLog),
            keyEquivalent: "")
        logItem.target = self
        menu.addItem(logItem)

        let dataItem = NSMenuItem(
            title: "打开数据目录",
            action: #selector(openDataFolder),
            keyEquivalent: "")
        dataItem.target = self
        menu.addItem(dataItem)

        menu.addItem(.separator())
        let quitItem = NSMenuItem(
            title: "退出 MouseBridge",
            action: #selector(quitApp),
            keyEquivalent: "q")
        quitItem.target = self
        menu.addItem(quitItem)

        statusItem.menu = menu
    }

    private func statusImage() -> NSImage? {
        if let image = NSImage(named: "MenuBarIcon") {
            image.isTemplate = true
            image.size = NSSize(width: 18, height: 18)
            return image
        }

        if let url = Bundle.main.url(
            forResource: "MenuBarIcon",
            withExtension: "png"),
            let image = NSImage(contentsOf: url) {
            image.isTemplate = true
            image.size = NSSize(width: 18, height: 18)
            return image
        }

        let symbol = NSImage(
            systemSymbolName: "computermouse",
            accessibilityDescription: "MouseBridge")
            ?? NSImage(
                systemSymbolName: "mouse",
                accessibilityDescription: "MouseBridge")
        symbol?.isTemplate = true
        return symbol
    }

    @objc private func toggleClient() {
        if process?.isRunning == true {
            stopClient()
        } else {
            startClient()
        }
    }

    private func startClient() {
        if process?.isRunning == true {
            return
        }
        if !fileManager.fileExists(atPath: clientURL.path) {
            showError("找不到客户端程序：\(clientURL.path)")
            return
        }

        ensureLogFile()
        guard let handle = try? FileHandle(forWritingTo: logURL) else {
            showError("无法写入日志：\(logURL.path)")
            return
        }
        handle.seekToEndOfFile()
        logHandle = handle

        let task = Process()
        task.executableURL = clientURL
        task.arguments = ["client", "--bind", "0.0.0.0:24800"]
        task.standardOutput = handle
        task.standardError = handle
        task.terminationHandler = { [weak self] _ in
            DispatchQueue.main.async {
                guard let self = self else { return }
                if self.process === task {
                    self.process = nil
                    self.closeLogHandle()
                }
                self.updateMenu()
            }
        }

        do {
            try task.run()
            process = task
            appendLog("Menubar app started client (pid \(task.processIdentifier)).")
        } catch {
            appendLog("Failed to launch client: \(error.localizedDescription)")
            closeLogHandle()
            showError("MouseBridge 客户端启动失败：\(error.localizedDescription)")
        }
        updateMenu()
    }

    private func stopClient() {
        guard let task = process, task.isRunning else {
            process = nil
            updateMenu()
            return
        }

        appendLog("Menubar app stopping client (pid \(task.processIdentifier)).")
        task.terminate()
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.0) { [weak self] in
            if task.isRunning {
                kill(task.processIdentifier, SIGKILL)
            }
            if self?.process === task {
                self?.process = nil
                self?.closeLogHandle()
            }
            self?.updateMenu()
        }
        updateMenu()
    }

    private func stopClientAndWait() {
        guard let task = process, task.isRunning else {
            process = nil
            closeLogHandle()
            return
        }

        appendLog("Menubar app quitting; stopping client.")
        task.terminate()
        let deadline = Date().addingTimeInterval(2.0)
        while task.isRunning && Date() < deadline {
            RunLoop.current.run(until: Date().addingTimeInterval(0.05))
        }
        if task.isRunning {
            kill(task.processIdentifier, SIGKILL)
        }
        process = nil
        closeLogHandle()
    }

    @objc private func refresh() {
        if let task = process, !task.isRunning {
            process = nil
            closeLogHandle()
        }
        updateMenu()
    }

    private func updateMenu() {
        let running = process?.isRunning == true
        statusMenuItem?.title = running
            ? "MouseBridge：运行中"
            : "MouseBridge：已停止"
        toggleMenuItem?.title = running ? "停止客户端" : "启动客户端"
        statusItem?.button?.toolTip = running
            ? "MouseBridge 客户端运行中"
            : "MouseBridge 客户端已停止"
    }

    private func ensureLogFile() {
        try? fileManager.createDirectory(
            at: logURL.deletingLastPathComponent(),
            withIntermediateDirectories: true)
        if !fileManager.fileExists(atPath: logURL.path) {
            fileManager.createFile(atPath: logURL.path, contents: nil)
        }
    }

    private func appendLog(_ message: String) {
        ensureLogFile()
        let line = "[\(ISO8601DateFormatter().string(from: Date()))] \(message)\n"
        guard let data = line.data(using: .utf8) else {
            return
        }
        guard let handle = try? FileHandle(forWritingTo: logURL) else {
            return
        }
        handle.seekToEndOfFile()
        handle.write(data)
        try? handle.close()
    }

    private func closeLogHandle() {
        try? logHandle?.close()
        logHandle = nil
    }

    @objc private func openLog() {
        ensureLogFile()
        NSWorkspace.shared.open(logURL)
    }

    @objc private func openDataFolder() {
        if !fileManager.fileExists(atPath: dataURL.path) {
            try? fileManager.createDirectory(
                at: dataURL,
                withIntermediateDirectories: true)
        }
        NSWorkspace.shared.open(dataURL)
    }

    @objc private func quitApp() {
        NSApp.terminate(nil)
    }

    private func showError(_ message: String) {
        let alert = NSAlert()
        alert.messageText = "MouseBridge"
        alert.informativeText = message
        alert.alertStyle = .warning
        alert.addButton(withTitle: "好")
        NSApp.activate(ignoringOtherApps: true)
        alert.runModal()
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.run()
