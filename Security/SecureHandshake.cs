using System.Net.Security;

namespace MouseBridge.Security;

public sealed record SecureHandshakeResult(
    HelloMessage RemoteHello,
    string RemoteFingerprint,
    bool Paired);

public static class SecureHandshake
{
    public static SecureHandshakeResult Host(
        SslStream stream,
        LocalIdentity identity,
        PeerStore peers,
        string name,
        int screenWidth,
        int screenHeight,
        string? pairingCode,
        bool pairingMode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var remoteFingerprint = TlsSession.GetRemoteFingerprint(stream);
        var localNeedsPairing = !peers.IsTrusted(remoteFingerprint);
        var localNonce = Pairing.CreateNonce();

        stream.ReadTimeout = 5000;
        stream.WriteTimeout = 5000;
        Wire.Write(
            stream,
            new HelloMessage(
                Role.Host,
                name,
                screenWidth,
                screenHeight,
                localNeedsPairing,
                Pairing.ToNonce(localNonce)));
        var remoteHello = ReadHello(stream, Role.Client);
        var needsPairing = localNeedsPairing || remoteHello.PairingRequired;
        if (!needsPairing)
        {
            Log.Debug($"对端已配对: {remoteHello.Name}");
            return new SecureHandshakeResult(remoteHello, remoteFingerprint, Paired: false);
        }

        if (!pairingMode || !Pairing.TryNormalizeCode(pairingCode, out var code))
        {
            Reject(stream, "主机未启用 --pair 或配对码无效");
            throw new InvalidOperationException(
                "客户端要求配对，但主机没有有效配对码；请在主机加 --pair 后重试。");
        }

        var clientNonce = ReadNonce(remoteHello.Nonce);
        var transcript = Pairing.BuildTranscript(
            remoteFingerprint,
            identity.Fingerprint,
            clientNonce,
            localNonce,
            remoteHello.Name,
            name);
        var key = Pairing.DeriveKey(code, transcript);
        Wire.Write(
            stream,
            new PairProofMessage(
                Convert.ToBase64String(Pairing.ComputeProof(key, "host", transcript))));

        var response = Wire.Read(stream);
        switch (response)
        {
            case PairResultMessage { Ok: false } rejected:
                throw new InvalidOperationException($"客户端拒绝配对: {rejected.Reason}");
            case PairProofMessage proof:
                if (!VerifyProof(key, "client", transcript, proof.Proof))
                {
                    Reject(stream, "配对码错误或身份不匹配");
                    throw new InvalidOperationException(
                        "配对失败：客户端证明无效（配对码错误或存在中间人）。");
                }
                break;
            default:
                throw new InvalidDataException($"配对期间收到意外消息: {response.GetType().Name}");
        }

        Wire.Write(stream, new PairResultMessage(true, "配对成功"));
        peers.Trust(remoteFingerprint, remoteHello.Name, "client");
        peers.Save();
        Log.Info($"配对成功: {remoteHello.Name} ({Fingerprint.Format(remoteFingerprint)})");
        return new SecureHandshakeResult(remoteHello, remoteFingerprint, Paired: true);
    }

    public static SecureHandshakeResult Client(
        SslStream stream,
        LocalIdentity identity,
        PeerStore peers,
        string name,
        int screenWidth,
        int screenHeight,
        string? pairingCode,
        bool pairingMode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        stream.ReadTimeout = 5000;
        stream.WriteTimeout = 5000;

        var remoteHello = ReadHello(stream, Role.Host);
        var remoteFingerprint = TlsSession.GetRemoteFingerprint(stream);
        var localNeedsPairing = !peers.IsTrusted(remoteFingerprint);
        var localNonce = Pairing.CreateNonce();
        Wire.Write(
            stream,
            new HelloMessage(
                Role.Client,
                name,
                screenWidth,
                screenHeight,
                localNeedsPairing,
                Pairing.ToNonce(localNonce)));

        var needsPairing = localNeedsPairing || remoteHello.PairingRequired;
        if (!needsPairing)
        {
            Log.Debug($"主机已配对: {remoteHello.Name}");
            return new SecureHandshakeResult(remoteHello, remoteFingerprint, Paired: false);
        }

        if (!pairingMode || !Pairing.TryNormalizeCode(pairingCode, out var code))
        {
            Reject(stream, "客户端未启用 --pair 或配对码已失效");
            throw new InvalidOperationException(
                "主机要求配对，但客户端没有有效配对码；请在客户端加 --pair 后重试。");
        }

        var hostNonce = ReadNonce(remoteHello.Nonce);
        var transcript = Pairing.BuildTranscript(
            identity.Fingerprint,
            remoteFingerprint,
            localNonce,
            hostNonce,
            name,
            remoteHello.Name);
        var key = Pairing.DeriveKey(code, transcript);

        var response = Wire.Read(stream);
        switch (response)
        {
            case PairResultMessage { Ok: false } rejected:
                throw new InvalidOperationException($"主机拒绝配对: {rejected.Reason}");
            case PairProofMessage hostProof:
                if (!VerifyProof(key, "host", transcript, hostProof.Proof))
                {
                    Reject(stream, "配对码错误或身份不匹配");
                    throw new InvalidOperationException(
                        "配对失败：主机证明无效（配对码错误或存在中间人）。");
                }
                break;
            default:
                throw new InvalidDataException($"配对期间收到意外消息: {response.GetType().Name}");
        }

        Wire.Write(
            stream,
            new PairProofMessage(
                Convert.ToBase64String(Pairing.ComputeProof(key, "client", transcript))));
        var result = Wire.Read(stream) as PairResultMessage
            ?? throw new InvalidDataException("主机未返回配对结果");
        if (!result.Ok)
        {
            throw new InvalidOperationException($"主机拒绝配对: {result.Reason}");
        }

        peers.Trust(remoteFingerprint, remoteHello.Name, "host");
        peers.Save();
        Log.Info($"配对成功: {remoteHello.Name} ({Fingerprint.Format(remoteFingerprint)})");
        return new SecureHandshakeResult(remoteHello, remoteFingerprint, Paired: true);
    }

    private static HelloMessage ReadHello(SslStream stream, Role expectedRole)
    {
        var hello = Wire.Read(stream) as HelloMessage
            ?? throw new InvalidDataException("对端握手消息错误");
        if (hello.Role != expectedRole)
        {
            throw new InvalidDataException($"对端角色错误: {hello.Role}");
        }
        if (hello.ScreenWidth <= 0 || hello.ScreenHeight <= 0)
        {
            throw new InvalidDataException(
                $"对端屏幕尺寸非法: {hello.ScreenWidth}x{hello.ScreenHeight}");
        }
        return hello;
    }

    private static byte[] ReadNonce(string value)
    {
        try
        {
            return Pairing.FromNonce(value);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            throw new InvalidDataException("对端 nonce 无效", ex);
        }
    }

    private static bool VerifyProof(byte[] key, string role, byte[] transcript, string proof)
    {
        try
        {
            return Pairing.VerifyProof(key, role, transcript, Convert.FromBase64String(proof));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void Reject(SslStream stream, string reason)
    {
        try
        {
            Wire.Write(stream, new PairResultMessage(false, reason));
        }
        catch
        {
            // 对端可能已经断开。
        }
    }
}
