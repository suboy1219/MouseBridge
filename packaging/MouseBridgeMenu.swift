import Cocoa

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var statusItem: NSStatusItem!
    private var statusMenuItem: NSMenuItem!
    private var toggleMenuItem: NSMenuItem!
    private var checkUpdateItem: NSMenuItem!
    private var launchAtLoginItem: NSMenuItem!
    private var process: Process?
    private var updateProcess: Process?
    private var logHandle: FileHandle?
    private var refreshTimer: Timer?
    private var isCheckingUpdate = false
    private var restartWorkItem: DispatchWorkItem?
    private var restartAttempt = 0
    private var clientStartedAt: Date?
    private var desiredRunning = false
    private var isQuitting = false

    private let fileManager = FileManager.default
    private let projectURL = URL(string: "https://github.com/suboy1219/MouseBridge")!
    private let readmeURL = URL(string: "https://github.com/suboy1219/MouseBridge#readme")!
    private let releasesURL = URL(string: "https://github.com/suboy1219/MouseBridge/releases")!
    private let launchAgentLabel = "com.mousebridge.menubar.login"

    private var homeURL: URL {
        fileManager.homeDirectoryForCurrentUser
    }

    private var launchAgentURL: URL {
        homeURL.appendingPathComponent(
            "Library/LaunchAgents/\(launchAgentLabel).plist")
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
        isQuitting = true
        desiredRunning = false
        restartWorkItem?.cancel()
        restartWorkItem = nil
        if let task = updateProcess, task.isRunning {
            task.terminate()
        }
        updateProcess = nil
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

        launchAtLoginItem = NSMenuItem(
            title: "开机启动",
            action: #selector(toggleLaunchAtLogin),
            keyEquivalent: "")
        launchAtLoginItem.target = self
        menu.addItem(launchAtLoginItem)

        menu.addItem(.separator())

        let helpMenu = NSMenu()
        helpMenu.autoenablesItems = false

        let githubItem = NSMenuItem(
            title: "GitHub 项目主页",
            action: #selector(openProjectPage),
            keyEquivalent: "")
        githubItem.target = self
        helpMenu.addItem(githubItem)

        let readmeItem = NSMenuItem(
            title: "使用说明",
            action: #selector(openReadme),
            keyEquivalent: "")
        readmeItem.target = self
        helpMenu.addItem(readmeItem)

        checkUpdateItem = NSMenuItem(
            title: "检测更新...",
            action: #selector(checkForUpdates),
            keyEquivalent: "")
        checkUpdateItem.target = self
        helpMenu.addItem(checkUpdateItem)

        let aboutItem = NSMenuItem(
            title: "关于 MouseBridge",
            action: #selector(showAbout),
            keyEquivalent: "")
        aboutItem.target = self
        helpMenu.addItem(aboutItem)

        let helpItem = NSMenuItem(title: "帮助", action: nil, keyEquivalent: "")
        helpItem.submenu = helpMenu
        menu.addItem(helpItem)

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
        if process?.isRunning == true || restartWorkItem != nil {
            stopClient()
        } else {
            startClient(userInitiated: true)
        }
    }

    private func startClient(userInitiated: Bool = false) {
        if isQuitting {
            return
        }
        desiredRunning = true
        restartWorkItem?.cancel()
        restartWorkItem = nil
        if userInitiated {
            restartAttempt = 0
        }

        if process?.isRunning == true {
            updateMenu()
            return
        }

        let shouldAlert = userInitiated || restartAttempt == 0
        if !fileManager.fileExists(atPath: clientURL.path) {
            appendLog("Client binary not found: \(clientURL.path)")
            if shouldAlert {
                showError("找不到客户端程序：\(clientURL.path)")
            }
            scheduleClientRestart(reason: "找不到客户端程序")
            updateMenu()
            return
        }

        closeLogHandle()
        ensureLogFile()
        guard let handle = try? FileHandle(forWritingTo: logURL) else {
            appendLog("Unable to open client log: \(logURL.path)")
            if shouldAlert {
                showError("无法写入日志：\(logURL.path)")
            }
            scheduleClientRestart(reason: "无法写入日志")
            updateMenu()
            return
        }
        handle.seekToEndOfFile()
        logHandle = handle

        let task = Process()
        task.executableURL = clientURL
        task.arguments = ["client", "--bind", "0.0.0.0:24800"]
        task.standardOutput = handle
        task.standardError = handle
        task.terminationHandler = { [weak self] finishedTask in
            DispatchQueue.main.async {
                self?.handleClientExit(finishedTask)
            }
        }

        do {
            try task.run()
            process = task
            clientStartedAt = Date()
            appendLog("Menubar app started client (pid \(task.processIdentifier)).")
        } catch {
            appendLog("Failed to launch client: \(error.localizedDescription)")
            closeLogHandle()
            if shouldAlert {
                showError("MouseBridge 客户端启动失败：\(error.localizedDescription)")
            }
            scheduleClientRestart(reason: "启动失败")
        }
        updateMenu()
    }

    private func stopClient() {
        let wasWaitingToRestart = restartWorkItem != nil
        desiredRunning = false
        restartWorkItem?.cancel()
        restartWorkItem = nil
        restartAttempt = 0

        guard let task = process, task.isRunning else {
            process = nil
            closeLogHandle()
            if wasWaitingToRestart {
                appendLog("Menubar app canceled pending client restart.")
            }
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
        desiredRunning = false
        restartWorkItem?.cancel()
        restartWorkItem = nil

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

    private func handleClientExit(_ task: Process) {
        guard process === task else {
            return
        }

        let ranFor = clientStartedAt.map { Date().timeIntervalSince($0) } ?? 0
        process = nil
        clientStartedAt = nil
        closeLogHandle()

        let reason = task.terminationReason == .uncaughtSignal
            ? "signal \(task.terminationStatus)"
            : "exit \(task.terminationStatus)"
        appendLog(
            "Menubar app client exited (\(reason), ran \(Int(ranFor))s, " +
            "automatic restart=\(desiredRunning && !isQuitting)).")

        if ranFor >= 60 {
            restartAttempt = 0
        }
        updateMenu()
        if desiredRunning && !isQuitting {
            scheduleClientRestart(reason: "客户端已退出")
        }
    }

    private func scheduleClientRestart(reason: String) {
        guard desiredRunning, !isQuitting, restartWorkItem == nil else {
            return
        }

        let delay = min(pow(2.0, Double(restartAttempt)), 30.0)
        restartAttempt += 1
        appendLog(
            "Scheduling client restart in \(Int(delay))s " +
            "(attempt \(restartAttempt)): \(reason)")

        let item = DispatchWorkItem { [weak self] in
            guard let self = self else { return }
            self.restartWorkItem = nil
            guard self.desiredRunning, !self.isQuitting else { return }
            self.startClient(userInitiated: false)
        }
        restartWorkItem = item
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: item)
        updateMenu()
    }

    @objc private func refresh() {
        if let task = process, !task.isRunning {
            handleClientExit(task)
        }
        updateMenu()
    }

    private func updateMenu() {
        let running = process?.isRunning == true
        let waitingToRestart = restartWorkItem != nil
        statusMenuItem?.title = running
            ? "MouseBridge：运行中"
            : (waitingToRestart
                ? "MouseBridge：等待重试"
                : "MouseBridge：已停止")
        toggleMenuItem?.title = running
            ? "停止客户端"
            : (waitingToRestart ? "取消重试" : "启动客户端")
        statusItem?.button?.toolTip = running
            ? "MouseBridge 客户端运行中"
            : (waitingToRestart
                ? "MouseBridge 客户端将在后台自动重试"
                : "MouseBridge 客户端已停止")
        updateLaunchAtLoginState()
        updateCheckMenuState()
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

    @objc private func toggleLaunchAtLogin() {
        if fileManager.fileExists(atPath: launchAgentURL.path) {
            runLaunchctl([
                "bootout",
                "gui/\(getuid())",
                launchAgentURL.path
            ])
            do {
                try fileManager.removeItem(at: launchAgentURL)
                showInfo("已关闭开机启动。")
            } catch {
                showError("关闭开机启动失败：\(error.localizedDescription)")
            }
            updateLaunchAtLoginState()
            return
        }

        do {
            try fileManager.createDirectory(
                at: launchAgentURL.deletingLastPathComponent(),
                withIntermediateDirectories: true)
            let plist: [String: Any] = [
                "Label": launchAgentLabel,
                "ProgramArguments": [
                    "/usr/bin/open",
                    "-a",
                    Bundle.main.bundleURL.path
                ],
                "RunAtLoad": true,
                "LimitLoadToSessionType": "Aqua"
            ]
            let data = try PropertyListSerialization.data(
                fromPropertyList: plist,
                format: .xml,
                options: 0)
            try data.write(to: launchAgentURL, options: .atomic)
            runLaunchctl([
                "bootstrap",
                "gui/\(getuid())",
                launchAgentURL.path
            ])
            showInfo("已开启开机启动，下次登录 macOS 时自动启动。")
        } catch {
            showError("设置开机启动失败：\(error.localizedDescription)")
        }
        updateLaunchAtLoginState()
    }

    private func runLaunchctl(_ arguments: [String]) {
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/bin/launchctl")
        task.arguments = arguments
        do {
            try task.run()
            task.waitUntilExit()
        } catch {
            appendLog("launchctl failed: \(error.localizedDescription)")
        }
    }

    private func updateLaunchAtLoginState() {
        let enabled = fileManager.fileExists(atPath: launchAgentURL.path)
        launchAtLoginItem?.state = enabled ? .on : .off
        launchAtLoginItem?.title = "开机启动"
    }

    @objc private func openProjectPage() {
        openProjectURL(projectURL)
    }

    @objc private func openReadme() {
        openProjectURL(readmeURL)
    }

    @objc private func showAbout() {
        let version = Bundle.main.object(
            forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "未知"
        let alert = NSAlert()
        alert.messageText = "MouseBridge \(version)"
        alert.informativeText =
            "跨 Windows / macOS 的软件 KVM 原型。\n\n" +
            "GitHub 项目主页：\n\(projectURL.absoluteString)"
        alert.alertStyle = .informational
        alert.addButton(withTitle: "打开 GitHub")
        alert.addButton(withTitle: "关闭")
        NSApp.activate(ignoringOtherApps: true)
        if alert.runModal() == .alertFirstButtonReturn {
            openProjectURL(projectURL)
        }
    }

    @objc private func checkForUpdates() {
        guard !isCheckingUpdate else { return }
        let client = clientURL
        if !fileManager.fileExists(atPath: client.path) {
            showError("找不到客户端程序：\(client.path)")
            return
        }

        isCheckingUpdate = true
        updateCheckMenuState()

        let task = Process()
        task.executableURL = client
        task.arguments = ["check-update", "--json"]
        let outputPipe = Pipe()
        let errorPipe = Pipe()
        task.standardOutput = outputPipe
        task.standardError = errorPipe
        updateProcess = task

        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            var result: UpdateResult?
            var failure: String?
            let semaphore = DispatchSemaphore(value: 0)
            task.terminationHandler = { _ in semaphore.signal() }
            do {
                try task.run()
                if semaphore.wait(timeout: .now() + .seconds(20)) == .timedOut {
                    failure = "检测更新超时，请检查网络后重试。"
                    task.terminate()
                    if semaphore.wait(timeout: .now() + .seconds(2)) == .timedOut {
                        kill(task.processIdentifier, SIGKILL)
                        _ = semaphore.wait(timeout: .now() + .seconds(2))
                    }
                }

                if failure == nil && task.isRunning {
                    failure = "检测更新进程没有正常退出。"
                }
                if failure == nil {
                    let output = outputPipe.fileHandleForReading.readDataToEndOfFile()
                    let errorOutput = errorPipe.fileHandleForReading.readDataToEndOfFile()
                    if let decoded = try? JSONDecoder().decode(
                        UpdateResult.self,
                        from: output) {
                        result = decoded
                    } else {
                        let stderr = String(data: errorOutput, encoding: .utf8)?
                            .trimmingCharacters(in: .whitespacesAndNewlines)
                        if let stderr = stderr, !stderr.isEmpty {
                            failure = stderr
                        } else {
                            failure = "客户端没有返回有效的检测结果。"
                        }
                    }
                }
            } catch {
                failure = error.localizedDescription
            }

            DispatchQueue.main.async {
                guard let self = self else { return }
                self.updateProcess = nil
                self.isCheckingUpdate = false
                self.updateCheckMenuState()
                if let result = result {
                    self.showUpdateResult(result)
                } else {
                    let detail = failure ?? "未知错误"
                    self.showError("检测更新失败：\(detail)")
                }
            }
        }
    }

    private func updateCheckMenuState() {
        checkUpdateItem?.title = isCheckingUpdate
            ? "正在检测更新..."
            : "检测更新..."
        checkUpdateItem?.isEnabled = !isCheckingUpdate
    }

    private func showUpdateResult(_ result: UpdateResult) {
        switch result.status {
        case "update":
            let alert = NSAlert()
            alert.messageText = "发现新版本"
            alert.informativeText = result.message
            alert.alertStyle = .informational
            alert.addButton(withTitle: "打开 GitHub 发布页")
            alert.addButton(withTitle: "稍后")
            NSApp.activate(ignoringOtherApps: true)
            if alert.runModal() == .alertFirstButtonReturn {
                openReleasePage(result.releaseUrl)
            }
        case "latest":
            showInfo(result.message)
        case "none":
            askOpenReleases(
                title: "暂无正式发布版",
                message: result.message,
                urlString: result.releaseUrl)
        case "error":
            askOpenReleases(
                title: "检测更新失败",
                message: result.message,
                urlString: result.releaseUrl)
        default:
            showError("检测更新失败：客户端返回了未知状态。")
        }
    }

    private func askOpenReleases(
        title: String,
        message: String,
        urlString: String?) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = message
        alert.alertStyle = title == "检测更新失败" ? .warning : .informational
        alert.addButton(withTitle: "打开 Releases 页面")
        alert.addButton(withTitle: "关闭")
        NSApp.activate(ignoringOtherApps: true)
        if alert.runModal() == .alertFirstButtonReturn {
            openReleasePage(urlString)
        }
    }

    private func openReleasePage(_ urlString: String?) {
        let candidate = urlString.flatMap { URL(string: $0) } ?? releasesURL
        openProjectURL(candidate)
    }

    private func openProjectURL(_ url: URL) {
        guard isProjectURL(url) else {
            showError("拒绝打开非项目地址：\n\(url.absoluteString)")
            return
        }
        if !NSWorkspace.shared.open(url) {
            showError("无法打开浏览器。请手动复制地址：\n\(url.absoluteString)")
        }
    }

    private func isProjectURL(_ url: URL) -> Bool {
        guard url.scheme == "https",
              url.host?.caseInsensitiveCompare("github.com") == .orderedSame else {
            return false
        }
        let segments = url.path.split(
            separator: "/",
            omittingEmptySubsequences: true).map { String($0) }
        guard segments.count >= 2,
              segments[0].caseInsensitiveCompare("suboy1219") == .orderedSame,
              segments[1].caseInsensitiveCompare("MouseBridge") == .orderedSame else {
            return false
        }
        return !segments.contains { $0 == "." || $0 == ".." }
    }

    private func showInfo(_ message: String) {
        let alert = NSAlert()
        alert.messageText = "MouseBridge"
        alert.informativeText = message
        alert.alertStyle = .informational
        alert.addButton(withTitle: "好")
        NSApp.activate(ignoringOtherApps: true)
        alert.runModal()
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

private struct UpdateResult: Decodable {
    let status: String
    let current: String
    let latest: String?
    let releaseUrl: String?
    let message: String

    enum CodingKeys: String, CodingKey {
        case status
        case current
        case latest
        case message
        case releaseUrl = "release_url"
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.run()
