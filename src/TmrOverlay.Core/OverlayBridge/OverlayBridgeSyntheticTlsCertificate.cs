using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace TmrOverlay.Core.OverlayBridge;

/// <summary>Creates certificates from exportable keys used by synthetic loopback tests.</summary>
internal static class OverlayBridgeSyntheticTlsCertificate
{
    public static X509Certificate2 Create(CertificateRequest request, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        var certificate = request.CreateSelfSigned(notBefore, notAfter);
        if (!OperatingSystem.IsWindows())
        {
            return certificate;
        }

        // Schannel requires a key container. A non-persisted user-key import gives it one and
        // associates cleanup with the certificate lifetime, without installing a trust anchor.
        using (certificate)
        {
            var pfx = certificate.Export(X509ContentType.Pfx, string.Empty);
            try
            {
                return new X509Certificate2(pfx, string.Empty, X509KeyStorageFlags.UserKeySet);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pfx);
            }
        }
    }
}
