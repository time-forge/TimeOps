using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using TimeOps.Application.Features.DomainNames;

namespace TimeOps.Infra.DomainNames;

/// <summary>
/// <see cref="ITlsInspector"/> with <see cref="SslStream"/>: one client handshake with SNI, the presented certificate is
/// recorded by the validation callback (which accepts everything: this observes, it never sends data over the session).
/// </summary>
public sealed class TlsInspector : ITlsInspector
{
    private const string TimeoutError = "The TLS handshake timed out.";

    public async Task<(TlsPeer? Peer, string? Error)> InspectAsync(TlsDial dial, string hostname, TimeSpan timeout, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        X509Certificate2? served = null;
        var chainTrusted = false;
        try
        {
            await using var stream = await dial(limit.Token);
            await using var tls = new SslStream(stream, leaveInnerStreamOpen: false, (_, certificate, _, errors) =>
            {
                if (certificate is not null) served = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
                chainTrusted = errors == SslPolicyErrors.None
                               || errors == SslPolicyErrors.RemoteCertificateNameMismatch; // name is checked by the classifier
                return true;
            });
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = hostname,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            }, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (served is null) return (null, TimeoutError);
        }
        catch (Exception error) when (error is IOException or AuthenticationException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            if (served is null) return (null, error.Message);
        }

        if (served is null) return (null, CertificateClassifier.NoCertificateError);
        using (served)
        {
            return (new TlsPeer(served.Subject, served.Issuer, DnsNames(served), served.NotBefore.ToUniversalTime(),
                served.NotAfter.ToUniversalTime(), chainTrusted), null);
        }
    }

    private static List<string> DnsNames(X509Certificate2 certificate)
    {
        var names = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(e => e.EnumerateDnsNames()).ToList();
        if (names.Count == 0)
        {
            var common = certificate.GetNameInfo(X509NameType.DnsName, forIssuer: false);
            if (!string.IsNullOrEmpty(common)) names.Add(common);
        }
        return names;
    }
}
