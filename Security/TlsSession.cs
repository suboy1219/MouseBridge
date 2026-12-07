using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace MouseBridge.Security;

public static class TlsSession
{
    private const SslProtocols Protocols = SslProtocols.Tls12 | SslProtocols.Tls13;

    public static async Task<SslStream> ConnectAsync(
        TcpClient client,
        LocalIdentity identity,
        PeerStore peers,
        bool pairingMode,
        CancellationToken cancellationToken)
    {
        var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
        try
        {
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = "mousebridge.local",
                ClientCertificates = new X509CertificateCollection { identity.Certificate },
                EnabledSslProtocols = Protocols,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback =
                    (_, certificate, _, _) => ValidatePeer(certificate, peers, pairingMode, "客户端")
            };
            await ssl.AuthenticateAsClientAsync(options, cancellationToken).ConfigureAwait(false);
            Log.Debug($"TLS: 已建立 {ssl.SslProtocol} / {ssl.NegotiatedCipherSuite}");
            return ssl;
        }
        catch
        {
            await ssl.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public static async Task<SslStream> AcceptAsync(
        TcpClient client,
        LocalIdentity identity,
        PeerStore peers,
        bool pairingMode,
        CancellationToken cancellationToken)
    {
        var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
        try
        {
            var options = new SslServerAuthenticationOptions
            {
                ServerCertificateContext = SslStreamCertificateContext.Create(
                    identity.Certificate,
                    additionalCertificates: null,
                    offline: true),
                ClientCertificateRequired = true,
                EnabledSslProtocols = Protocols,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                RemoteCertificateValidationCallback =
                    (_, certificate, _, _) => ValidatePeer(certificate, peers, pairingMode, "主机")
            };
            await ssl.AuthenticateAsServerAsync(options, cancellationToken).ConfigureAwait(false);
            if (ssl.RemoteCertificate is null)
            {
                throw new AuthenticationException("客户端未提供证书");
            }
            Log.Debug($"TLS: 已建立 {ssl.SslProtocol} / {ssl.NegotiatedCipherSuite}");
            return ssl;
        }
        catch
        {
            await ssl.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public static string GetRemoteFingerprint(SslStream stream)
    {
        var certificate = stream.RemoteCertificate
            ?? throw new AuthenticationException("对端未提供证书");
        return Fingerprint.OfRaw(certificate.GetRawCertData());
    }

    private static bool ValidatePeer(
        X509Certificate? certificate,
        PeerStore peers,
        bool pairingMode,
        string side)
    {
        if (certificate is null)
        {
            return false;
        }

        var fingerprint = Fingerprint.OfRaw(certificate.GetRawCertData());
        if (peers.IsTrusted(fingerprint))
        {
            Log.Debug($"TLS: 已信任{side}证书 {Fingerprint.Format(fingerprint)}");
            return true;
        }

        if (pairingMode)
        {
            Log.Info($"TLS: 配对模式接受未信任{side}证书 {Fingerprint.Format(fingerprint)}");
            return true;
        }

        Log.Warn($"TLS: 拒绝未配对{side}证书 {Fingerprint.Format(fingerprint)}");
        Log.Warn("首次连接请让主机和客户端都加 --pair；已配对设备请检查 identity.pfx / peers.json。");
        return false;
    }
}
