using MouseBridge.Platform.Mac;
using MouseBridge.Platform.Windows;
using MouseBridge.Clipboard;
using MouseBridge.Transfer;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;

namespace MouseBridge;

public static class SelfTest
{
    public static int Run()
    {
        TestWireRoundTrip();
        TestClipboardTextLimit();
        TestCoordinateMapping();
        TestEdgeGeometry();
        TestEdgeReturn();
        TestCliOptions();
        TestStartupCommand();
        TestHostSettings();
        TestProjectInfo();
        TestUpdateCheckerAsync().GetAwaiter().GetResult();
        TestKeyboardHandoff();
        TestMacKeyMap();
        TestMacClickSequence();
        TestNativeLayouts();
        TestTransferPlanner();
        TestFileTransferRoundTrip();
        TestFileTransferCancel();
        TestTextClipboardSync();
        TestWindowsClipboardRead();
        TestMacClipboardInterop();
        SecuritySelfTest.Run();
        Log.Info("selftest PASS");
        return 0;
    }

    private static void TestWireRoundTrip()
    {
        WireMessage[] messages =
        [
            new HelloMessage(
                Role.Host,
                "test-pc",
                1920,
                1080,
                PairingRequired: false,
                Nonce: Convert.ToBase64String(new byte[32])),
            new EnterRemoteMessage(Edge.Right, 0.5f),
            new EnterRemoteMessage(Edge.Top, 0.25f),
            new LeaveRemoteMessage(),
            new MouseMoveMessage(-3, 7),
            new MouseButtonMessage(MouseButton.Left, true),
            new MouseWheelMessage(-120, false),
            new KeyMessage(0x41, 0x1E, true, false, KeySource.WindowsVk),
            new KeyboardStateMessage(CapsLock: true),
            new ClipboardTextMessage("你好 MouseBridge 👋\nline 2"),
            new FileOfferMessage(
                "0123456789abcdef",
                12,
                [
                    new TransferEntry("a.txt", TransferEntryKind.File, 12, 123),
                    new TransferEntry("folder", TransferEntryKind.Directory, 0, 456)
                ]),
            new FileAcceptMessage("0123456789abcdef", 2 * 1024 * 1024),
            new FileCreditMessage("0123456789abcdef", 512 * 1024),
            new FileFinishMessage("0123456789abcdef"),
            new FileResultMessage("0123456789abcdef", true, "ok"),
            new FileCancelMessage("0123456789abcdef", "cancel"),
            new PairProofMessage(Convert.ToBase64String(new byte[32])),
            new PairResultMessage(true, "ok"),
            new HeartbeatMessage()
        ];

        foreach (var message in messages)
        {
            using var stream = new MemoryStream();
            Wire.Write(stream, message);
            stream.Position = 0;
            var decoded = Wire.Read(stream);
            var same = message switch
            {
                FileOfferMessage offer =>
                    decoded is FileOfferMessage other &&
                    offer.TransferId == other.TransferId &&
                    offer.TotalBytes == other.TotalBytes &&
                    offer.Entries.SequenceEqual(other.Entries),
                _ => Equals(message, decoded)
            };
            if (!same)
            {
                throw new InvalidOperationException($"协议往返失败: {message} != {decoded}");
            }
        }

        var chunk = new FileChunkMessage(
            "0123456789abcdef",
            1,
            4096,
            [1, 2, 3, 4, 5]);
        using var chunkStream = new MemoryStream();
        Wire.Write(chunkStream, chunk);
        chunkStream.Position = 0;
        var decodedChunk = Wire.Read(chunkStream) as FileChunkMessage;
        if (decodedChunk is null ||
            decodedChunk.TransferId != chunk.TransferId ||
            decodedChunk.FileIndex != chunk.FileIndex ||
            decodedChunk.Offset != chunk.Offset ||
            !decodedChunk.Data.SequenceEqual(chunk.Data))
        {
            throw new InvalidOperationException("FileChunk 协议往返失败");
        }
    }

    private static void TestCoordinateMapping()
    {
        var (nx, ny) = ScreenMath.NormalizeAbsolute(960, 540, 0, 0, 1920, 1080);
        var expectedX = (int)Math.Round(960 * 65535.0 / 1919);
        var expectedY = (int)Math.Round(540 * 65535.0 / 1079);
        if (nx != expectedX || ny != expectedY)
        {
            throw new InvalidOperationException($"坐标归一化异常: {nx}, {ny}");
        }

        var (x, y) = ScreenMath.DenormalizeAbsolute(nx, ny, 0, 0, 1920, 1080);
        if (Math.Abs(x - 960) > 2 || Math.Abs(y - 540) > 2)
        {
            throw new InvalidOperationException($"坐标反归一化异常: {x}, {y}");
        }
    }

    private static void TestClipboardTextLimit()
    {
        try
        {
            using var stream = new MemoryStream();
            Wire.Write(
                stream,
                new ClipboardTextMessage(
                    new string('a', Wire.MaxClipboardTextBytes + 1)));
            throw new InvalidOperationException("超限剪贴板文本未被拒绝");
        }
        catch (ArgumentException)
        {
            // 预期：超过协议上限的文本会在编码阶段失败。
        }
    }

    private static void TestMacKeyMap()
    {
        if (!MacKeyMap.TryMapWindowsVk(0x41, 0x1E, false, true, out var key, out var modifier))
        {
            throw new InvalidOperationException("无法映射 VK_A");
        }
        if (key != 0 || modifier != MacModifier.None)
        {
            throw new InvalidOperationException($"VK_A 映射异常: key={key}, modifier={modifier}");
        }

        if (!MacKeyMap.TryMapWindowsVk(0x09, 0x0F, false, true, out key, out modifier) ||
            key != 48 ||
            modifier != MacModifier.None)
        {
            throw new InvalidOperationException(
                $"VK_TAB 映射异常: key={key}, modifier={modifier}");
        }

        if (!MacKeyMap.TryMapWindowsVk(0x14, 0x3A, false, true, out key, out modifier) ||
            key != 57 ||
            modifier != MacModifier.CapsLock ||
            MacKeyMap.FlagFor(modifier) != MacNative.kCGEventFlagMaskAlphaShift)
        {
            throw new InvalidOperationException(
                $"VK_CAPITAL 映射异常: key={key}, modifier={modifier}");
        }

        if (!MacKeyMap.TryMapWindowsVk(0xA0, 0x2A, false, true, out key, out modifier) ||
            key != 56 ||
            modifier != MacModifier.Shift ||
            MacKeyMap.FlagFor(modifier) != MacNative.kCGEventFlagMaskShift)
        {
            throw new InvalidOperationException(
                $"VK_LSHIFT 映射异常: key={key}, modifier={modifier}");
        }
    }

    private static void TestMacClickSequence()
    {
        var sequence = new MacClickSequence();
        var start = Stopwatch.GetTimestamp();
        var step = Math.Max(1, Stopwatch.Frequency / 10);

        if (sequence.RegisterDown(10, 10, start) != 1 ||
            sequence.RegisterDown(11, 10, start + step) != 2 ||
            sequence.RegisterDown(11, 11, start + step * 2) != 3)
        {
            throw new InvalidOperationException("macOS 连击计数异常");
        }

        sequence.Reset();
        if (sequence.CurrentCount != 1)
        {
            throw new InvalidOperationException("macOS 连击重置异常");
        }

        if (sequence.RegisterDown(10, 10, start) != 1 ||
            sequence.RegisterDown(30, 30, start + step) != 1 ||
            sequence.RegisterDown(30, 30, start + step * 7) != 1)
        {
            throw new InvalidOperationException("macOS 连击距离或时间判断异常");
        }
    }

    private static void TestEdgeReturn()
    {
        if (!ScreenMath.ReachedReturnEdge(Edge.Right, 2047, 2048, 5))
        {
            throw new InvalidOperationException("Mac 右边缘向外滑时，应返回 Windows");
        }
        if (ScreenMath.ReachedReturnEdge(Edge.Right, 2047, 2048, -5))
        {
            throw new InvalidOperationException("从右边缘向内滑时，不应返回");
        }
        if (!ScreenMath.ReachedReturnEdge(Edge.Left, 0, 1920, -5))
        {
            throw new InvalidOperationException("Mac 左边缘向外滑时，应返回 Windows");
        }
        if (ScreenMath.ReachedReturnEdge(Edge.Left, 0, 1920, 5))
        {
            throw new InvalidOperationException("从左边缘向内滑时，不应返回");
        }
        if (ScreenMath.ReachedReturnEdge(Edge.Right, 1024, 2048, 5))
        {
            throw new InvalidOperationException("屏幕中间不应触发返回");
        }
        if (!ScreenMath.ReachedReturnEdge(Edge.Bottom, 100, 799, 1000, 800, 0, 5))
        {
            throw new InvalidOperationException("Mac 下边缘向下滑时，应返回 Windows");
        }
        if (ScreenMath.ReachedReturnEdge(Edge.Bottom, 100, 799, 1000, 800, 0, -5))
        {
            throw new InvalidOperationException("从下边缘向内滑时，不应返回");
        }
        if (!ScreenMath.ReachedReturnEdge(Edge.Top, 100, 0, 1000, 800, 0, -5))
        {
            throw new InvalidOperationException("Mac 上边缘向上滑时，应返回 Windows");
        }
        if (ScreenMath.ReachedReturnEdge(Edge.Top, 100, 0, 1000, 800, 0, 5))
        {
            throw new InvalidOperationException("从上边缘向内滑时，不应返回");
        }
    }

    private static void TestEdgeGeometry()
    {
        if (ScreenMath.Opposite(Edge.Left) != Edge.Right ||
            ScreenMath.Opposite(Edge.Right) != Edge.Left ||
            ScreenMath.Opposite(Edge.Top) != Edge.Bottom ||
            ScreenMath.Opposite(Edge.Bottom) != Edge.Top)
        {
            throw new InvalidOperationException("边缘反向映射异常");
        }

        var left = ScreenMath.EdgePoint(Edge.Left, 0.5, 1000, 801);
        if (left.X != 0 || Math.Abs(left.Y - 400) > 0.001)
        {
            throw new InvalidOperationException($"左边进入坐标异常: {left}");
        }

        var top = ScreenMath.EdgePoint(Edge.Top, 0.5, 1001, 800);
        if (Math.Abs(top.X - 500) > 0.001 || top.Y != 0)
        {
            throw new InvalidOperationException($"上边进入坐标异常: {top}");
        }

        var right = ScreenMath.EdgePoint(Edge.Right, 0.25, 1000, 801);
        if (right.X != 999 || Math.Abs(right.Y - 200) > 0.001)
        {
            throw new InvalidOperationException($"右边进入坐标异常: {right}");
        }

        var bottom = ScreenMath.EdgePoint(Edge.Bottom, 0.75, 1001, 800);
        if (Math.Abs(bottom.X - 750) > 0.001 || bottom.Y != 799)
        {
            throw new InvalidOperationException($"下边进入坐标异常: {bottom}");
        }

        if (ScreenMath.EdgeRatio(Edge.Left, 0, 400, 0, 0, 1000, 801) != 0.5f ||
            ScreenMath.EdgeRatio(Edge.Top, 500, 0, 0, 0, 1001, 800) != 0.5f ||
            ScreenMath.EdgeRatio(Edge.Right, 999, 800, 0, 0, 1000, 801) != 1f ||
            ScreenMath.EdgeRatio(Edge.Bottom, 1000, 799, 0, 0, 1001, 800) != 1f)
        {
            throw new InvalidOperationException("边缘比例映射异常");
        }
    }

    private static void TestCliOptions()
    {
        var defaults = CliOptions.Parse([]);
        if (defaults.AllowSystemSleep ||
            defaults.EdgeSpecified ||
            defaults.Edge != Edge.Right)
        {
            throw new InvalidOperationException("默认选项异常");
        }

        var allowSleep = CliOptions.Parse(["--allow-system-sleep"]);
        if (!allowSleep.AllowSystemSleep)
        {
            throw new InvalidOperationException("--allow-system-sleep 解析失败");
        }

        if (CliOptions.Parse(["--edge", "left"]).Edge != Edge.Left ||
            CliOptions.Parse(["--edge", "right"]).Edge != Edge.Right ||
            CliOptions.Parse(["--edge", "top"]).Edge != Edge.Top ||
            CliOptions.Parse(["--edge", "up"]).Edge != Edge.Top ||
            CliOptions.Parse(["--edge", "bottom"]).Edge != Edge.Bottom ||
            CliOptions.Parse(["--edge", "down"]).Edge != Edge.Bottom)
        {
            throw new InvalidOperationException("--edge 方向解析失败");
        }

        if (!CliOptions.Parse(["--edge", "top"]).EdgeSpecified)
        {
            throw new InvalidOperationException("--edge 未标记为显式指定");
        }

        if (defaults.FileDirectorySpecified ||
            !CliOptions.Parse(["--file-dir", Path.GetTempPath()])
                .FileDirectorySpecified)
        {
            throw new InvalidOperationException("--file-dir 显式标记异常");
        }
    }

    private static void TestStartupCommand()
    {
        var basic = StartupCommand.Build(
            @"C:\MouseBridge\MouseBridge.exe",
            "10.0.0.2:24800",
            fileSync: true,
            fileDirectory: null);
        if (basic !=
            @"C:\MouseBridge\MouseBridge.exe host --peer 10.0.0.2:24800")
        {
            throw new InvalidOperationException($"开机启动命令异常: {basic}");
        }

        var full = StartupCommand.Build(
            @"C:\Program Files\MouseBridge\MouseBridge.exe",
            "10.0.0.2:24800",
            fileSync: false,
            fileDirectory: @"C:\My Files\MouseBridge");
        var expected =
            "\"C:\\Program Files\\MouseBridge\\MouseBridge.exe\" " +
            "host --peer 10.0.0.2:24800 --no-file-sync " +
            "--file-dir \"C:\\My Files\\MouseBridge\"";
        if (full != expected)
        {
            throw new InvalidOperationException($"开机启动参数异常: {full}");
        }

        var trailingBackslash = StartupCommand.Quote(@"C:\My Dir\");
        if (trailingBackslash != "\"C:\\My Dir\\\\\"")
        {
            throw new InvalidOperationException(
                $"开机启动路径转义异常: {trailingBackslash}");
        }
    }

    private static void TestHostSettings()
    {
        var previous = Environment.GetEnvironmentVariable("MOUSEBRIDGE_DATA_DIR");
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"MouseBridge-selftest-settings-{Guid.NewGuid():N}");
        try
        {
            Environment.SetEnvironmentVariable("MOUSEBRIDGE_DATA_DIR", directory);
            HostSettings.SavePeer("10.20.3.14:24800");
            HostSettings.SaveEdge(Edge.Bottom);
            if (HostSettings.LoadEdge(Edge.Right) != Edge.Bottom)
            {
                throw new InvalidOperationException("切出方向设置持久化失败");
            }
            if (HostSettings.LoadPeer() != "10.20.3.14:24800")
            {
                throw new InvalidOperationException("上次连接地址持久化失败");
            }

            DeviceStore.Record("10.20.3.14:24800", "mac2");
            DeviceStore.Record("10.20.3.15:24800", "mac3");
            var devices = DeviceStore.Load();
            if (devices.Count != 2 ||
                devices.First(item => item.Endpoint == "10.20.3.14:24800").Name != "mac2")
            {
                throw new InvalidOperationException("Mac 列表持久化失败");
            }

            DeviceStore.Remove("10.20.3.15:24800");
            if (DeviceStore.Load().Count != 1)
            {
                throw new InvalidOperationException("Mac 列表删除失败");
            }

            DeviceStore.Remove("10.20.3.14:24800");
            if (DeviceStore.Load().Count != 0)
            {
                throw new InvalidOperationException("已删除的 Mac 被上次连接地址重新带回");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("MOUSEBRIDGE_DATA_DIR", previous);
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch
            {
            }
        }
    }

    private static void TestProjectInfo()
    {
        if (!ProjectInfo.IsProjectUrl(ProjectInfo.RepositoryUrl) ||
            !ProjectInfo.IsProjectUrl(ProjectInfo.ReadmeUrl) ||
            !ProjectInfo.IsProjectUrl(ProjectInfo.ReleasesUrl) ||
            !ProjectInfo.IsProjectUrl(
                "https://github.com/suboy1219/MouseBridge/releases/tag/v1.0.0"))
        {
            throw new InvalidOperationException("项目地址校验失败");
        }

        if (ProjectInfo.IsProjectUrl(
                "https://github.com/suboy1219/MouseBridge-evil") ||
            ProjectInfo.IsProjectUrl(
                "http://github.com/suboy1219/MouseBridge") ||
            ProjectInfo.IsProjectUrl(
                "https://example.com/suboy1219/MouseBridge") ||
            ProjectInfo.IsProjectUrl(
                "https://github.com/suboy1219/MouseBridge/../Other"))
        {
            throw new InvalidOperationException("非项目地址未被拒绝");
        }

        var newer = UpdateChecker.ParseVersion("v1.10.0");
        var older = UpdateChecker.ParseVersion("1.9.0");
        if (newer is null || older is null || newer <= older)
        {
            throw new InvalidOperationException("版本号数值比较失败");
        }

        if (UpdateChecker.ParseVersion("v1.0.0-beta") is not null ||
            UpdateChecker.ParseVersion("latest") is not null)
        {
            throw new InvalidOperationException("无效版本标签未被拒绝");
        }

        var json = new UpdateCheckResult(
            UpdateStatus.NoRelease,
            App.Version,
            null,
            ProjectInfo.ReleasesUrl,
            "暂无正式发布版。").ToJson();
        if (!json.Contains("\"status\":\"none\"", StringComparison.Ordinal) ||
            !json.Contains("\"release_url\"", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("更新结果 JSON 字段异常");
        }

        if (string.IsNullOrWhiteSpace(App.Version))
        {
            throw new InvalidOperationException("程序集版本读取失败");
        }
    }

    private static async Task TestUpdateCheckerAsync()
    {
        var noRelease = await CheckWithAsync(
            _ => new HttpResponseMessage(HttpStatusCode.NotFound));
        if (noRelease.Status != UpdateStatus.NoRelease ||
            noRelease.Message.Contains("最新", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("无正式版场景处理失败");
        }

        const string newerJson = """
            {"tag_name":"v99.0.0","html_url":"https://github.com/suboy1219/MouseBridge/releases/tag/v99.0.0","draft":false,"prerelease":false}
            """;
        var newer = await CheckWithAsync(_ => JsonResponse(newerJson));
        if (newer.Status != UpdateStatus.UpdateAvailable ||
            newer.LatestVersion != "99.0.0" ||
            !ProjectInfo.IsProjectUrl(newer.ReleaseUrl))
        {
            throw new InvalidOperationException("发现新版本场景处理失败");
        }

        var currentJson = $$"""
            {"tag_name":"v{{App.Version}}","html_url":"https://github.com/suboy1219/MouseBridge/releases/tag/v{{App.Version}}","draft":false,"prerelease":false}
            """;
        var latest = await CheckWithAsync(_ => JsonResponse(currentJson));
        if (latest.Status != UpdateStatus.UpToDate)
        {
            throw new InvalidOperationException("已是最新场景处理失败");
        }

        var forbidden = await CheckWithAsync(
            _ => new HttpResponseMessage(HttpStatusCode.Forbidden));
        if (forbidden.Status != UpdateStatus.Error)
        {
            throw new InvalidOperationException("GitHub 限流场景处理失败");
        }

        var networkFailure = await CheckWithAsync(
            _ => throw new HttpRequestException("offline"));
        if (networkFailure.Status != UpdateStatus.Error)
        {
            throw new InvalidOperationException("网络失败场景处理失败");
        }

        const string prereleaseJson = """
            {"tag_name":"v99.0.0","html_url":"https://github.com/suboy1219/MouseBridge/releases/tag/v99.0.0","draft":false,"prerelease":true}
            """;
        var prerelease = await CheckWithAsync(_ => JsonResponse(prereleaseJson));
        if (prerelease.Status != UpdateStatus.NoRelease)
        {
            throw new InvalidOperationException("预发布版本未被排除");
        }

        const string invalidTagJson = """
            {"tag_name":"release-99","html_url":"https://github.com/suboy1219/MouseBridge/releases/tag/release-99","draft":false,"prerelease":false}
            """;
        var invalidTag = await CheckWithAsync(_ => JsonResponse(invalidTagJson));
        if (invalidTag.Status != UpdateStatus.Error)
        {
            throw new InvalidOperationException("无效版本标签未被拒绝");
        }

        var invalidJson = await CheckWithAsync(
            _ => JsonResponse("not-json"));
        if (invalidJson.Status != UpdateStatus.Error)
        {
            throw new InvalidOperationException("无效 JSON 未被拒绝");
        }

        using var timeoutClient = new HttpClient(new SlowHandler())
        {
            Timeout = TimeSpan.FromMilliseconds(100)
        };
        var timeout = await UpdateChecker.CheckAsync(
            timeoutClient,
            ProjectInfo.LatestReleaseApi);
        if (timeout.Status != UpdateStatus.Error ||
            !timeout.Message.Contains("超时", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("更新检测超时处理失败");
        }
    }

    private static async Task<UpdateCheckResult> CheckWithAsync(
        Func<HttpRequestMessage, HttpResponseMessage> handler)
    {
        using var client = new HttpClient(new StubHandler(handler))
        {
            Timeout = TimeSpan.FromSeconds(2)
        };
        return await UpdateChecker.CheckAsync(
            client,
            ProjectInfo.LatestReleaseApi);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private static void TestKeyboardHandoff()
    {
        var tracker = new KeyboardKeyTracker();
        tracker.TrackLocal(0x41, 0x1E, down: true, extended: false);
        tracker.TrackLocal(0x42, 0x30, down: true, extended: false);
        tracker.TrackLocal(0x41, 0x1E, down: false, extended: false);

        var localHeld = tracker.ClearLocal();
        if (localHeld.Length != 1 ||
            localHeld[0].Code != 0x42 ||
            localHeld[0].Scan != 0x30 ||
            tracker.LocalCount != 0)
        {
            throw new InvalidOperationException("切到远程时本机按键清理异常");
        }

        tracker.TrackRemote(0x10, 0x2A, down: true, extended: false);
        tracker.TrackRemote(0x11, 0x1D, down: true, extended: true);
        tracker.TrackRemote(0x10, 0x2A, down: false, extended: false);

        var remoteHeld = tracker.ClearRemote();
        if (remoteHeld.Length != 1 ||
            remoteHeld[0].Code != 0x11 ||
            !remoteHeld[0].Extended ||
            tracker.RemoteCount != 0)
        {
            throw new InvalidOperationException("切回本机时远程按键清理异常");
        }
    }

    private static void TestNativeLayouts()
    {
        if (IntPtr.Size != 8)
        {
            return;
        }

        ExpectSize<Win32.MSLLHOOKSTRUCT>(32);
        ExpectSize<Win32.KBDLLHOOKSTRUCT>(24);
        ExpectSize<Win32.RAWINPUTHEADER>(24);
        ExpectSize<Win32.RAWMOUSE>(24);
        ExpectSize<Win32.RAWINPUT>(48);
        ExpectSize<Win32.INPUT>(40);
        ExpectSize<Win32.DROPFILES>(20);

        if (Marshal.OffsetOf<Win32.RAWMOUSE>(nameof(Win32.RAWMOUSE.lLastX)) != 12 ||
            Marshal.OffsetOf<Win32.RAWMOUSE>(nameof(Win32.RAWMOUSE.lLastY)) != 16)
        {
            throw new InvalidOperationException("RAWMOUSE 字段偏移异常");
        }
    }

    private static void TestTransferPlanner()
    {
        var root = CreateTestDirectory("planner");
        try
        {
            var left = Path.Combine(root, "left");
            var right = Path.Combine(root, "right");
            Directory.CreateDirectory(left);
            Directory.CreateDirectory(right);
            var first = Path.Combine(left, "same.txt");
            var second = Path.Combine(right, "same.txt");
            File.WriteAllText(first, "one");
            File.WriteAllText(second, "two");
            var tree = Path.Combine(root, "tree");
            Directory.CreateDirectory(Path.Combine(tree, "nested"));
            Directory.CreateDirectory(Path.Combine(tree, "empty"));
            File.WriteAllText(Path.Combine(tree, "nested", "内容.txt"), "hello");

            if (!FileTransferPlan.TryCreate(
                    [first, second, tree],
                    out var plan,
                    out var error) ||
                plan is null)
            {
                throw new InvalidOperationException($"文件清单生成失败: {error}");
            }

            var topLevel = plan.Entries
                .Where(entry => !entry.Entry.RelativePath.Contains('/'))
                .Select(entry => entry.Entry.RelativePath)
                .ToArray();
            if (topLevel.Length != 3 ||
                topLevel.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3 ||
                !topLevel.Contains("same.txt", StringComparer.OrdinalIgnoreCase) ||
                !topLevel.Contains("same (2).txt", StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"顶层重名处理异常: {string.Join(", ", topLevel)}");
            }
            if (plan.TotalBytes != 3 + 3 + 5)
            {
                throw new InvalidOperationException($"文件总大小异常: {plan.TotalBytes}");
            }
            if (!plan.Entries.Any(entry =>
                    entry.Entry.RelativePath.EndsWith(
                        "/nested/内容.txt",
                        StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("目录递归清单缺少嵌套文件");
            }
            if (!plan.Entries.Any(entry =>
                    entry.Entry.Kind == TransferEntryKind.Directory &&
                    entry.Entry.RelativePath.EndsWith("/empty", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("目录递归清单缺少空目录");
            }

            var longName = PortableNames.SanitizeComponent(
                new string('x', 190) + ".txt");
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                longName
            };
            var longUnique = PortableNames.MakeUnique(longName, usedNames);
            if (!PortableNames.IsPortableComponent(longUnique))
            {
                throw new InvalidOperationException(
                    $"长文件名重名处理后不兼容: {longUnique.Length} 字符");
            }
            if (PortableNames.SanitizeComponent("CON.txt") != "_CON.txt" ||
                PortableNames.SanitizeComponent("a:b?.txt") != "a_b_.txt")
            {
                throw new InvalidOperationException("Windows 兼容文件名转换异常");
            }
        }
        finally
        {
            DeleteTestDirectory(root);
        }
    }

    private static void TestFileTransferRoundTrip()
    {
        var root = CreateTestDirectory("transfer");
        try
        {
            var sourceA = Path.Combine(root, "source-a");
            var sourceB = Path.Combine(root, "source-b");
            var receiveA = Path.Combine(root, "receive-a");
            var receiveB = Path.Combine(root, "receive-b");
            Directory.CreateDirectory(sourceA);
            Directory.CreateDirectory(sourceB);

            var bigFile = Path.Combine(sourceA, "large.bin");
            var bigBytes = new byte[6 * 1024 * 1024 + 17];
            Random.Shared.NextBytes(bigBytes);
            File.WriteAllBytes(bigFile, bigBytes);
            var document = Path.Combine(sourceA, "文档.txt");
            File.WriteAllText(document, "hello mousebridge", new System.Text.UTF8Encoding(false));
            var folder = Path.Combine(sourceA, "folder");
            Directory.CreateDirectory(Path.Combine(folder, "nested"));
            Directory.CreateDirectory(Path.Combine(folder, "empty"));
            File.WriteAllText(Path.Combine(folder, "nested", "child.txt"), "child");
            var smallB = Path.Combine(sourceB, "from-b.txt");
            File.WriteAllText(smallB, "from-b");

            var clipboardA = new FakeClipboard();
            var clipboardB = new FakeClipboard();
            var toB = Channel.CreateUnbounded<WireMessage>();
            var toA = Channel.CreateUnbounded<WireMessage>();
            using var pumpCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            var syncA = new FileTransferSync(
                clipboardA,
                receiveA,
                message => toB.Writer.TryWrite(message),
                CancellationToken.None);
            var syncB = new FileTransferSync(
                clipboardB,
                receiveB,
                message => toA.Writer.TryWrite(message),
                CancellationToken.None);
            var pumpToB = Task.Run(async () =>
            {
                await foreach (var message in toB.Reader.ReadAllAsync(pumpCts.Token))
                {
                    syncB.TryHandle(message);
                }
            });
            var pumpToA = Task.Run(async () =>
            {
                await foreach (var message in toA.Reader.ReadAllAsync(pumpCts.Token))
                {
                    syncA.TryHandle(message);
                }
            });

            syncA.Start();
            syncB.Start();
            try
            {
                clipboardA.SetLocalFiles([bigFile, document, folder]);
                if (!WaitUntil(
                        () => clipboardB.Paths.Length == 3,
                        TimeSpan.FromSeconds(15)))
                {
                    throw new InvalidOperationException("A -> B 文件剪贴板同步超时");
                }

                var copiedBig = clipboardB.Paths.Single(path =>
                    path.EndsWith("large.bin", StringComparison.Ordinal));
                if (!File.ReadAllBytes(copiedBig).AsSpan().SequenceEqual(bigBytes))
                {
                    throw new InvalidOperationException("A -> B 大文件内容不一致");
                }
                var copiedDocument = clipboardB.Paths.Single(path =>
                    path.EndsWith("文档.txt", StringComparison.Ordinal));
                if (File.ReadAllText(copiedDocument) != "hello mousebridge")
                {
                    throw new InvalidOperationException("A -> B 文本文件内容不一致");
                }
                var copiedFolder = clipboardB.Paths.Single(path =>
                    path.EndsWith("folder", StringComparison.Ordinal));
                if (!File.Exists(Path.Combine(copiedFolder, "nested", "child.txt")) ||
                    !Directory.Exists(Path.Combine(copiedFolder, "empty")))
                {
                    throw new InvalidOperationException("A -> B 目录内容不完整");
                }

                clipboardB.SetLocalFiles([smallB]);
                if (!WaitUntil(
                        () => clipboardA.Paths.Length == 1,
                        TimeSpan.FromSeconds(10)))
                {
                    throw new InvalidOperationException("B -> A 文件剪贴板同步超时");
                }
                if (File.ReadAllText(clipboardA.Paths[0]) != "from-b")
                {
                    throw new InvalidOperationException("B -> A 文件内容不一致");
                }
            }
            finally
            {
                syncA.StopAsync().GetAwaiter().GetResult();
                syncB.StopAsync().GetAwaiter().GetResult();
                pumpCts.Cancel();
                try
                {
                    Task.WaitAll([pumpToA, pumpToB], TimeSpan.FromSeconds(2));
                }
                catch
                {
                    // 测试结束，忽略取消异常。
                }
            }
        }
        finally
        {
            DeleteTestDirectory(root);
        }
    }

    private static void TestFileTransferCancel()
    {
        var root = CreateTestDirectory("cancel");
        try
        {
            var source = Path.Combine(root, "source");
            var receive = Path.Combine(root, "receive");
            Directory.CreateDirectory(source);
            var largeFile = Path.Combine(source, "large.bin");
            File.WriteAllBytes(largeFile, new byte[16 * 1024 * 1024]);
            var replacement = Path.Combine(source, "replacement.txt");
            File.WriteAllText(replacement, "replacement");

            var clipboardSource = new FakeClipboard();
            var clipboardTarget = new FakeClipboard();
            var toTarget = Channel.CreateUnbounded<WireMessage>();
            var toSource = Channel.CreateUnbounded<WireMessage>();
            using var pumpCts = new CancellationTokenSource(TimeSpan.FromSeconds(25));

            var sourceSync = new FileTransferSync(
                clipboardSource,
                Path.Combine(root, "receive-source"),
                message => toTarget.Writer.TryWrite(message),
                CancellationToken.None);
            var targetSync = new FileTransferSync(
                clipboardTarget,
                receive,
                message => toSource.Writer.TryWrite(message),
                CancellationToken.None);
            var targetPump = Task.Run(async () =>
            {
                await foreach (var message in toTarget.Reader.ReadAllAsync(pumpCts.Token))
                {
                    if (message is FileChunkMessage)
                    {
                        await Task.Delay(10, pumpCts.Token);
                    }
                    targetSync.TryHandle(message);
                }
            });
            var sourcePump = Task.Run(async () =>
            {
                await foreach (var message in toSource.Reader.ReadAllAsync(pumpCts.Token))
                {
                    sourceSync.TryHandle(message);
                }
            });

            sourceSync.Start();
            targetSync.Start();
            try
            {
                clipboardSource.SetLocalFiles([largeFile]);
                if (!WaitUntil(
                        () => Directory.Exists(receive) &&
                              Directory.EnumerateDirectories(receive, ".incoming-*").Any(),
                        TimeSpan.FromSeconds(5)))
                {
                    throw new InvalidOperationException("取消测试：大文件传输未开始");
                }

                clipboardSource.SetLocalFiles([replacement]);
                if (!WaitUntil(
                        () => clipboardTarget.Paths.Length == 1 &&
                              clipboardTarget.Paths[0].EndsWith(
                                  "replacement.txt",
                                  StringComparison.Ordinal),
                        TimeSpan.FromSeconds(15)))
                {
                    throw new InvalidOperationException("取消测试：替换文件未完成传输");
                }
                if (File.ReadAllText(clipboardTarget.Paths[0]) != "replacement")
                {
                    throw new InvalidOperationException("取消测试：替换文件内容不一致");
                }
                if (!WaitUntil(
                        () => !Directory.EnumerateDirectories(receive, ".incoming-*").Any(),
                        TimeSpan.FromSeconds(5)))
                {
                    throw new InvalidOperationException("取消测试：临时目录未清理");
                }
            }
            finally
            {
                sourceSync.StopAsync().GetAwaiter().GetResult();
                targetSync.StopAsync().GetAwaiter().GetResult();
                pumpCts.Cancel();
                try
                {
                    Task.WaitAll([sourcePump, targetPump], TimeSpan.FromSeconds(2));
                }
                catch
                {
                    // 测试结束，忽略取消异常。
                }
            }
        }
        finally
        {
            DeleteTestDirectory(root);
        }
    }

    private static void TestTextClipboardSync()
    {
        var root = CreateTestDirectory("text");
        try
        {
            var clipboardA = new FakeClipboard();
            var clipboardB = new FakeClipboard();
            var toB = Channel.CreateUnbounded<WireMessage>();
            var toA = Channel.CreateUnbounded<WireMessage>();
            using var pumpCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var textMessages = 0;

            var syncA = new FileTransferSync(
                clipboardA,
                Path.Combine(root, "receive-a"),
                message => toB.Writer.TryWrite(message),
                CancellationToken.None);
            var syncB = new FileTransferSync(
                clipboardB,
                Path.Combine(root, "receive-b"),
                message => toA.Writer.TryWrite(message),
                CancellationToken.None);
            var pumpToB = Task.Run(async () =>
            {
                await foreach (var message in toB.Reader.ReadAllAsync(pumpCts.Token))
                {
                    if (message is ClipboardTextMessage)
                    {
                        Interlocked.Increment(ref textMessages);
                    }
                    syncB.TryHandle(message);
                }
            });
            var pumpToA = Task.Run(async () =>
            {
                await foreach (var message in toA.Reader.ReadAllAsync(pumpCts.Token))
                {
                    if (message is ClipboardTextMessage)
                    {
                        Interlocked.Increment(ref textMessages);
                    }
                    syncA.TryHandle(message);
                }
            });

            syncA.Start();
            syncB.Start();
            try
            {
                const string fromA = "你好，MouseBridge 👋\n第二行";
                clipboardA.SetLocalText(fromA);
                var expectedFromA = OperatingSystem.IsWindows()
                    ? fromA.Replace("\n", "\r\n", StringComparison.Ordinal)
                    : fromA;
                if (!WaitUntil(
                        () => clipboardB.Text == expectedFromA,
                        TimeSpan.FromSeconds(5)))
                {
                    throw new InvalidOperationException("A -> B 文本剪贴板同步超时");
                }

                const string fromB = "from-mac 中文 & emoji 🚀";
                clipboardB.SetLocalText(fromB);
                if (!WaitUntil(
                        () => clipboardA.Text == fromB,
                        TimeSpan.FromSeconds(5)))
                {
                    throw new InvalidOperationException("B -> A 文本剪贴板同步超时");
                }

                var largeText = new string('文', 256 * 1024);
                clipboardA.SetLocalText(largeText);
                if (!WaitUntil(
                        () => clipboardB.Text == largeText,
                        TimeSpan.FromSeconds(10)))
                {
                    throw new InvalidOperationException("大文本剪贴板同步超时");
                }

                Thread.Sleep(1000);
                if (Volatile.Read(ref textMessages) != 3)
                {
                    throw new InvalidOperationException(
                        $"文本剪贴板出现回环，消息数: {Volatile.Read(ref textMessages)}");
                }
            }
            finally
            {
                syncA.StopAsync().GetAwaiter().GetResult();
                syncB.StopAsync().GetAwaiter().GetResult();
                pumpCts.Cancel();
                try
                {
                    Task.WaitAll([pumpToA, pumpToB], TimeSpan.FromSeconds(2));
                }
                catch
                {
                    // 测试结束，忽略取消异常。
                }
            }
        }
        finally
        {
            DeleteTestDirectory(root);
        }
    }

    private static void TestWindowsClipboardRead()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var snapshot = new WindowsFileClipboard().ReadFiles();
        Log.Debug(snapshot.Valid
            ? $"Windows 剪贴板读取成功: {snapshot.Paths.Length} 个文件路径"
            : "Windows 剪贴板当前被占用，读取冒烟测试跳过");
        var textSnapshot = new WindowsFileClipboard().ReadText();
        Log.Debug(textSnapshot.Valid
            ? $"Windows 文本剪贴板读取成功: {textSnapshot.Text?.Length ?? 0} 个字符"
            : "Windows 文本剪贴板当前被占用，读取冒烟测试跳过");
    }

    private static void TestMacClipboardInterop()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        MacFileClipboard.ValidateFileUrlInterop();
        var textSnapshot = new MacFileClipboard().ReadText();
        Log.Debug(textSnapshot.Valid
            ? $"macOS 文本剪贴板读取成功: {textSnapshot.Text?.Length ?? 0} 个字符"
            : "macOS 文本剪贴板当前不可读，读取冒烟测试跳过");
        Log.Debug("macOS 文件剪贴板 URL 与文件列表互操作正常");
    }

    private sealed class FakeClipboard : IFileClipboard, ITextClipboard
    {
        private readonly object _lock = new();
        private uint _token;
        private string[] _paths = [];
        private string? _text;

        public string[] Paths
        {
            get
            {
                lock (_lock)
                {
                    return _paths.ToArray();
                }
            }
        }

        public string? Text
        {
            get
            {
                lock (_lock)
                {
                    return _text;
                }
            }
        }

        public ClipboardFileSnapshot ReadFiles()
        {
            lock (_lock)
            {
                return new ClipboardFileSnapshot(_token, _paths.ToArray(), Valid: true);
            }
        }

        public ClipboardTextSnapshot ReadText()
        {
            lock (_lock)
            {
                return new ClipboardTextSnapshot(_token, _text, Valid: true);
            }
        }

        public uint? TryGetChangeToken()
        {
            lock (_lock)
            {
                return _token;
            }
        }

        public uint WriteFiles(IReadOnlyList<string> paths)
        {
            lock (_lock)
            {
                _paths = paths.ToArray();
                _text = null;
                _token++;
                return _token;
            }
        }

        public uint WriteText(string text)
        {
            lock (_lock)
            {
                _text = text;
                _paths = [];
                _token++;
                return _token;
            }
        }

        public uint SetLocalFiles(IReadOnlyList<string> paths)
        {
            lock (_lock)
            {
                _paths = paths.ToArray();
                _text = null;
                _token++;
                return _token;
            }
        }

        public uint SetLocalText(string text)
        {
            lock (_lock)
            {
                _text = text;
                _paths = [];
                _token++;
                return _token;
            }
        }
    }

    private static bool WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }
            Thread.Sleep(50);
        }
        return condition();
    }

    private static string CreateTestDirectory(string name)
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"MouseBridge-selftest-{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTestDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // 测试清理尽力而为。
        }
    }

    private static void ExpectSize<T>(int expected) where T : struct
    {
        var actual = Marshal.SizeOf<T>();
        if (actual != expected)
        {
            throw new InvalidOperationException($"{typeof(T).Name} 大小异常: {actual}, 期望 {expected}");
        }
    }
}
