using System.Net;
using System.Net.Sockets;
using MouseBridge.Security;

namespace MouseBridge;

internal static class SecuritySelfTest
{
    public static void Run()
    {
        TestPairingCode();
        TestPairingProof();
        TestPeerStore();
        TestIdentityPersistence();
        TestTlsPairingLoopback();
    }

    private static void TestPairingCode()
    {
        var code = Pairing.GenerateCode();
        if (code.Length != Pairing.CodeLength)
        {
            throw new InvalidOperationException($"配对码长度异常: {code.Length}");
        }

        var formatted = $"{code[..4]}-{code[4..]}";
        if (Pairing.NormalizeCode(formatted) != code)
        {
            throw new InvalidOperationException("配对码格式化/归一化失败");
        }

        if (!Pairing.TryNormalizeCode("abcd-efgh", out var normalized) ||
            normalized != "ABCDEFGH")
        {
            throw new InvalidOperationException("配对小写归一化失败");
        }

        if (Pairing.TryNormalizeCode("ABC", out _))
        {
            throw new InvalidOperationException("过短的配对码不应被接受");
        }

        if (Pairing.TryNormalizeCode("ABCD-EFG$", out _))
        {
            throw new InvalidOperationException("含非法字符的配对码不应被接受");
        }
    }

    private static void TestPairingProof()
    {
        var clientFingerprint = new string('a', 64);
        var hostFingerprint = new string('b', 64);
        var clientNonce = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
        var hostNonce = Enumerable.Range(32, 32).Select(value => (byte)value).ToArray();
        var transcript = Pairing.BuildTranscript(
            clientFingerprint,
            hostFingerprint,
            clientNonce,
            hostNonce,
            "client",
            "host");
        var key = Pairing.DeriveKey("ABCD-EFGH", transcript);
        var proof = Pairing.ComputeProof(key, "host", transcript);
        if (!Pairing.VerifyProof(key, "host", transcript, proof))
        {
            throw new InvalidOperationException("正确配对证明验证失败");
        }

        var wrongKey = Pairing.DeriveKey("ABCD-EFGJ", transcript);
        if (Pairing.VerifyProof(wrongKey, "host", transcript, proof))
        {
            throw new InvalidOperationException("错误配对码不应通过验证");
        }

        var otherTranscript = Pairing.BuildTranscript(
            clientFingerprint,
            hostFingerprint,
            clientNonce,
            hostNonce,
            "client2",
            "host");
        if (Pairing.VerifyProof(key, "host", otherTranscript, proof))
        {
            throw new InvalidOperationException("不同握手上下文不应复用配对证明");
        }
    }

    private static void TestPeerStore()
    {
        var root = CreateTempRoot();
        try
        {
            var path = Path.Combine(root, "peers.json");
            var fingerprint = new string('c', 64);
            var store = PeerStore.Load(path);
            store.Trust(fingerprint, "test-client", "client");
            store.Save();

            var reloaded = PeerStore.Load(path);
            if (reloaded.Count != 1 || !reloaded.IsTrusted(fingerprint))
            {
                throw new InvalidOperationException("配对存储重载失败");
            }
            if (reloaded.Find(fingerprint)?.Name != "test-client")
            {
                throw new InvalidOperationException("配对存储名称异常");
            }
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    private static void TestIdentityPersistence()
    {
        var root = CreateTempRoot();
        try
        {
            var path = Path.Combine(root, "identity.pfx");
            using var first = LocalIdentity.LoadOrCreate(path);
            using var second = LocalIdentity.LoadOrCreate(path);
            if (first.Fingerprint != second.Fingerprint)
            {
                throw new InvalidOperationException("身份证书未持久化");
            }
            if (!File.Exists(path))
            {
                throw new InvalidOperationException("身份证书文件不存在");
            }
        }
        finally
        {
            DeleteTempRoot(root);
        }
    }

    private static void TestTlsPairingLoopback()
    {
        var root = CreateTempRoot();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            using var clientIdentity = LocalIdentity.LoadOrCreate(Path.Combine(root, "client.pfx"));
            using var hostIdentity = LocalIdentity.LoadOrCreate(Path.Combine(root, "host.pfx"));
            var clientPeers = PeerStore.Load(Path.Combine(root, "client-peers.json"));
            var hostPeers = PeerStore.Load(Path.Combine(root, "host-peers.json"));
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            const string code = "ABCD-EFGH";

            Exception? serverError = null;
            Exception? hostError = null;
            var serverTask = Task.Run(() =>
            {
                try
                {
                    for (var attempt = 0; attempt < 2; attempt++)
                    {
                        var pairingMode = attempt == 0;
                        using var tcp = listener.AcceptTcpClient();
                        tcp.NoDelay = true;
                        using var tls = TlsSession.AcceptAsync(
                            tcp,
                            clientIdentity,
                            clientPeers,
                            pairingMode,
                            CancellationToken.None).GetAwaiter().GetResult();
                        var result = SecureHandshake.Client(
                            tls,
                            clientIdentity,
                            clientPeers,
                            "test-client",
                            1440,
                            900,
                            pairingMode ? code : null,
                            pairingMode,
                            CancellationToken.None);
                        if (result.Paired != pairingMode)
                        {
                            throw new InvalidOperationException(
                                $"客户端第 {attempt + 1} 次连接配对状态异常: {result.Paired}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    serverError = ex;
                }
            });

            var hostTask = Task.Run(() =>
            {
                try
                {
                    for (var attempt = 0; attempt < 2; attempt++)
                    {
                        var pairingMode = attempt == 0;
                        using var tcp = new TcpClient();
                        tcp.NoDelay = true;
                        tcp.Connect(IPAddress.Loopback, port);
                        using var tls = TlsSession.ConnectAsync(
                            tcp,
                            hostIdentity,
                            hostPeers,
                            pairingMode,
                            CancellationToken.None).GetAwaiter().GetResult();
                        var result = SecureHandshake.Host(
                            tls,
                            hostIdentity,
                            hostPeers,
                            "test-host",
                            1920,
                            1080,
                            pairingMode ? code : null,
                            pairingMode,
                            CancellationToken.None);
                        if (result.Paired != pairingMode)
                        {
                            throw new InvalidOperationException(
                                $"主机第 {attempt + 1} 次连接配对状态异常: {result.Paired}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    hostError = ex;
                }
            });

            if (!Task.WaitAll([serverTask, hostTask], TimeSpan.FromSeconds(30)))
            {
                throw new TimeoutException("TLS 配对回环测试超时");
            }
            if (serverError is not null)
            {
                throw new InvalidOperationException($"TLS 服务端测试失败: {serverError.Message}", serverError);
            }
            if (hostError is not null)
            {
                throw new InvalidOperationException($"TLS 主机测试失败: {hostError.Message}", hostError);
            }
            if (!clientPeers.IsTrusted(hostIdentity.Fingerprint) ||
                !hostPeers.IsTrusted(clientIdentity.Fingerprint))
            {
                throw new InvalidOperationException("配对完成后证书指纹未写入双方存储");
            }
        }
        finally
        {
            listener.Stop();
            DeleteTempRoot(root);
        }
    }

    private static string CreateTempRoot()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "MouseBridge-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTempRoot(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var tempPath = Path.GetFullPath(Path.GetTempPath());
        if (fullPath.StartsWith(tempPath, StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, recursive: true);
        }
    }
}
