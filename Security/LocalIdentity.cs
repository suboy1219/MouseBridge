using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MouseBridge.Security;

public sealed class LocalIdentity : IDisposable
{
    public X509Certificate2 Certificate { get; }

    public string Fingerprint { get; }

    public string DisplayFingerprint => Security.Fingerprint.Format(Fingerprint);

    private LocalIdentity(X509Certificate2 certificate)
    {
        Certificate = certificate;
        Fingerprint = Security.Fingerprint.Of(certificate);
    }

    public static LocalIdentity LoadOrCreate(string? path = null)
    {
        path ??= AppPaths.IdentityPath;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            AppPaths.EnsureDirectory(directory);
        }

        if (File.Exists(path))
        {
            try
            {
                var certificate = X509CertificateLoader.LoadPkcs12FromFile(
                    path,
                    password: null,
                    X509KeyStorageFlags.Exportable);
                if (certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
                {
                    certificate.Dispose();
                    throw new InvalidOperationException(
                        $"本机身份证书已过期: {path}。删除该文件后重新配对。");
                }
                return new LocalIdentity(certificate);
            }
            catch (Exception ex) when (
                ex is CryptographicException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"无法读取本机身份证书 {path}: {ex.Message}", ex);
            }
        }

        using var created = CreateCertificate();
        var pfx = created.Export(X509ContentType.Pfx);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporaryPath, pfx);
        AppPaths.RestrictFile(temporaryPath);
        File.Move(temporaryPath, path, overwrite: true);
        AppPaths.RestrictFile(path);

        var loaded = X509CertificateLoader.LoadPkcs12(
            pfx,
            password: null,
            X509KeyStorageFlags.Exportable);
        return new LocalIdentity(loaded);
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(
            $"CN=MouseBridge {Environment.MachineName} {Guid.NewGuid():N}",
            key,
            HashAlgorithmName.SHA256);

        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(
                certificateAuthority: false,
                hasPathLengthConstraint: false,
                pathLengthConstraint: 0,
                critical: false));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: false));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                new OidCollection
                {
                    new("1.3.6.1.5.5.7.3.1"),
                    new("1.3.6.1.5.5.7.3.2")
                },
                critical: false));
        request.CertificateExtensions.Add(
            new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));

        return request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(10));
    }

    public void Dispose() => Certificate.Dispose();
}
