using DomainCertStatus = TimeOps.Domains.Entities.DomainCertStatus;
using DomainDnsStatus = TimeOps.Domains.Entities.DomainDnsStatus;

namespace TimeOps.Application.Features.DomainNames;

/// <summary>Opens a byte stream to the TLS endpoint that serves the domains (Docker: an SSH local forward to the host's 443).</summary>
public delegate Task<Stream> TlsDial(CancellationToken ct);

/// <summary>The certificate a TLS server presented for one SNI name (public data only; no key is ever seen).</summary>
public sealed record TlsPeer(string Subject, string Issuer, IReadOnlyList<string> DnsNames, DateTime NotBefore, DateTime NotAfter, bool ChainTrusted);

/// <summary>What the proxy serves for a hostname, classified (spec 2026-12-06-certificates-design "C1").</summary>
/// <param name="NotBefore">Start of the served certificate's validity (with <see cref="NotAfter"/>: its lifetime, for the renewal check).</param>
public sealed record CertificateObservation(DomainCertStatus Status, string? Issuer, DateTime? NotAfter, string? Error, DateTime? NotBefore = null);

/// <summary>
/// A TLS client handshake with SNI over a dialled stream, reading the served certificate (runtime-neutral: Docker dials
/// through SSH, clusters later dial the ingress). Accepts any certificate: it observes, it does not trust.
/// </summary>
public interface ITlsInspector
{
    /// <summary>Never throws for network or TLS failures: they come back as <c>Error</c> with a null peer.</summary>
    Task<(TlsPeer? Peer, string? Error)> InspectAsync(TlsDial dial, string hostname, TimeSpan timeout, CancellationToken ct);
}

/// <summary>Turns a handshake result into a <see cref="DomainCertStatus"/> (pure, the one mapping).</summary>
public static class CertificateClassifier
{
    /// <summary>Subject of the certificate Traefik serves when it has none for the name.</summary>
    public const string ProxyDefaultSubject = "TRAEFIK DEFAULT CERT";

    /// <summary>Let's Encrypt's staging issuers carry this in their name.</summary>
    public const string StagingMarker = "(STAGING)";

    public const string ExpiredError = "The served certificate has expired.";
    public const string NoCertificateError = "The proxy presented no certificate.";

    private const string WildcardPrefix = "*.";

    public static CertificateObservation Classify(string hostname, TlsPeer? peer, string? error, DateTime now)
    {
        // No certificate seen at all: the proxy always presents one (its default), so this is a connection problem, not a verdict.
        if (peer is null) return new CertificateObservation(DomainCertStatus.NotChecked, null, null, error ?? NoCertificateError);
        if (peer.Subject.Contains(ProxyDefaultSubject, StringComparison.OrdinalIgnoreCase) || !Covers(peer.DnsNames, hostname))
            return new CertificateObservation(DomainCertStatus.Pending, null, null, null);
        if (peer.NotAfter <= now) return new CertificateObservation(DomainCertStatus.Failed, peer.Issuer, peer.NotAfter, ExpiredError, peer.NotBefore);
        var status = peer.Issuer.Contains(StagingMarker, StringComparison.OrdinalIgnoreCase) ? DomainCertStatus.Staging : DomainCertStatus.Issued;
        return new CertificateObservation(status, peer.Issuer, peer.NotAfter, null, peer.NotBefore);
    }

    /// <summary>RFC 6125: exact match, or a wildcard standing for exactly one leftmost label.</summary>
    public static bool Covers(IReadOnlyList<string> dnsNames, string hostname)
    {
        foreach (var name in dnsNames)
        {
            if (string.Equals(name, hostname, StringComparison.OrdinalIgnoreCase)) return true;
            if (!name.StartsWith(WildcardPrefix, StringComparison.Ordinal)) continue;
            var dot = hostname.IndexOf('.', StringComparison.Ordinal);
            if (dot > 0 && string.Equals(name[1..], hostname[dot..], StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}

/// <summary>
/// When the proxy should have renewed a certificate (spec 2026-12-06-certificates-design "Renewal overdue"). Traefik renews
/// 30 days before expiry (its default for 90-day certificates) and retries daily; a shorter certificate is expected to be
/// renewed with a third of its lifetime left. The grace leaves room for a few retries before TimeOps warns.
/// </summary>
public static class CertificateRenewal
{
    public static readonly TimeSpan ProxyRenewLead = TimeSpan.FromDays(30);
    private const int LifetimeFraction = 3;

    /// <summary>The moment after which a still-served certificate is overdue; null without a valid lifetime.</summary>
    public static DateTime? RenewBy(DateTime? notBefore, DateTime? notAfter, TimeSpan grace)
    {
        if (notBefore is not { } from || notAfter is not { } to || to <= from) return null;
        var third = (to - from) / LifetimeFraction;
        return to - (third < ProxyRenewLead ? third : ProxyRenewLead) + grace;
    }

    /// <summary>The renewal check of an observation (only issued or staging certificates are renewed).</summary>
    public static DateTime? RenewBy(CertificateObservation seen, TimeSpan grace) =>
        seen.Status is DomainCertStatus.Issued or DomainCertStatus.Staging ? RenewBy(seen.NotBefore, seen.NotAfter, grace) : null;
}

/// <summary>The one catalog of hints shown next to a certificate that is not issued (spec "C1", "Hints").</summary>
public static class CertificateHints
{
    public const string Dns = "DNS does not point at this host yet. Fix the records (DNS entries), then recheck.";
    public const string Caa = "A CAA record on the domain does not allow Let's Encrypt. Add `0 issue \"letsencrypt.org\"` or remove the record.";
    public const string Challenge = "Let's Encrypt could not reach the domain on port 80. Open port 80 on the host and its firewall, and turn off a CDN proxy (orange cloud) until the certificate is issued.";
    public const string RateLimited = "Let's Encrypt rate limit reached for this domain. Wait (limits reset within a week) or use the staging CA for tests.";
    public const string Staging = "The proxy uses Let's Encrypt staging: browsers do not trust these certificates. Switch the proxy to production.";
    public const string Pending = "The proxy is requesting the certificate; this usually takes less than a minute.";
    public const string Unknown = "See the proxy's error above. Check DNS, port 80 and CAA records, then recheck.";
    public const string RenewalOverdue = "The proxy should have renewed this certificate by now. It keeps serving the current one until it expires and retries every day: fix the cause (DNS, port 80, CAA, CDN proxy) and the next retry picks it up.";

    private static readonly string[] ChallengeMarkers = ["unauthorized", "connection", "timeout", "404", "acme-challenge"];
    private static readonly string[] RateMarkers = ["ratelimited", "rate limit", "too many"];
    private static readonly string[] CaaMarkers = ["caa"];
    private static readonly string[] DnsMarkers = ["nxdomain", "no valid a records", "dns problem", "servfail"];

    /// <summary>
    /// Null when the certificate is fine (issued, or HTTPS off) or was not checked. CAA problems are recognised in the CA's
    /// error. <paramref name="renewalOverdue"/>: an issued or staging certificate the proxy has not renewed in time.
    /// </summary>
    public static string? For(DomainCertStatus status, DomainDnsStatus dns, string? error, bool renewalOverdue = false)
    {
        if (renewalOverdue && status is DomainCertStatus.Issued or DomainCertStatus.Staging) return Cause(dns, error) ?? RenewalOverdue;
        switch (status)
        {
            case DomainCertStatus.Staging: return Staging;
            case DomainCertStatus.Pending: return dns is DomainDnsStatus.Missing or DomainDnsStatus.Mismatch ? Dns : Pending;
            case DomainCertStatus.Failed: break;
            default: return null;
        }
        return Cause(dns, error) ?? Unknown;
    }

    /// <summary>The cause named by the CA's error or the DNS check; null when neither says.</summary>
    private static string? Cause(DomainDnsStatus dns, string? error)
    {
        var text = error ?? string.Empty;
        if (Has(text, CaaMarkers)) return Caa;
        if (Has(text, RateMarkers)) return RateLimited;
        if (Has(text, DnsMarkers) || dns is DomainDnsStatus.Missing or DomainDnsStatus.Mismatch) return Dns;
        if (Has(text, ChallengeMarkers) || dns == DomainDnsStatus.Proxied) return Challenge;
        return null;
    }

    private static bool Has(string text, string[] markers) => markers.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase));
}
