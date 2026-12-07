using System.Net;

namespace TimeOps.Application.Features.Settings;

/// <summary>Domains: DNS checks and the proxy route sync (read through <see cref="ISettingsService.GetDomains"/>).</summary>
/// <param name="Resolvers">Public DNS servers asked in order (never the machine's own cache).</param>
/// <param name="DnsBudget">Time for one hostname's check, all resolvers together.</param>
/// <param name="RouteSyncInterval">The route sync worker's sweep for pending domains (it also wakes on every save).</param>
public sealed record DomainSettings(IReadOnlyList<string> Resolvers, TimeSpan DnsBudget, TimeSpan RouteSyncInterval);

/// <summary>Certificate status of domains (read through <see cref="ISettingsService.GetCertificates"/>; spec 2026-12-06-certificates-design).</summary>
/// <param name="Enabled">The certificate worker runs (off in tests, which call it directly).</param>
/// <param name="CheckInterval">The certificate worker's sweep (pending certificates are probed every round).</param>
/// <param name="IssueTimeout">A certificate still pending this long after it started is failed, with the proxy's error.</param>
/// <param name="RecheckInterval">How often an issued certificate is probed again (expiry, renewals that fail).</param>
/// <param name="RetryInterval">How often a certificate that could never be checked (host or proxy unreachable) is tried again.</param>
/// <param name="WarningDays">Fewer days left than this = "expiring" (the proxy renews about 30 days before expiry).</param>
/// <param name="ProbeTimeout">One TLS handshake.</param>
/// <param name="RenewalGrace">After the proxy's renewal moment, this long of daily retries before the renewal counts as overdue.</param>
public sealed record CertificateSettings(bool Enabled, TimeSpan CheckInterval, TimeSpan IssueTimeout, TimeSpan RecheckInterval,
    TimeSpan RetryInterval, int WarningDays, TimeSpan ProbeTimeout, TimeSpan RenewalGrace);

/// <summary>The <c>Domains</c> section; the defaults apply when it is absent. Validated at start.</summary>
public sealed class DomainsOptions
{
    public const string SectionName = "Domains";
    public const int DefaultDnsTimeoutSeconds = 5;
    public const int DefaultRouteSyncIntervalSeconds = 30;
    public static readonly IReadOnlyList<string> DefaultResolvers = ["1.1.1.1", "8.8.8.8"];

    /// <summary>Null or empty = <see cref="DefaultResolvers"/>.</summary>
    public List<string>? Resolvers { get; set; }

    public int DnsTimeoutSeconds { get; set; } = DefaultDnsTimeoutSeconds;

    public int RouteSyncIntervalSeconds { get; set; } = DefaultRouteSyncIntervalSeconds;

    public const int DefaultCertificateCheckIntervalSeconds = 30;
    public const int DefaultCertificateIssueTimeoutMinutes = 10;
    public const int DefaultCertificateRecheckHours = 24;
    public const int DefaultCertificateRetryMinutes = 5;
    public const int DefaultCertificateWarningDays = 14;
    public const int DefaultCertificateProbeTimeoutSeconds = 5;
    public const int DefaultCertificateRenewalGraceDays = 3;

    public bool CertificateChecksEnabled { get; set; } = true;

    public int CertificateCheckIntervalSeconds { get; set; } = DefaultCertificateCheckIntervalSeconds;

    public int CertificateRetryMinutes { get; set; } = DefaultCertificateRetryMinutes;

    public int CertificateIssueTimeoutMinutes { get; set; } = DefaultCertificateIssueTimeoutMinutes;

    public int CertificateRecheckHours { get; set; } = DefaultCertificateRecheckHours;

    public int CertificateWarningDays { get; set; } = DefaultCertificateWarningDays;

    public int CertificateProbeTimeoutSeconds { get; set; } = DefaultCertificateProbeTimeoutSeconds;

    public int CertificateRenewalGraceDays { get; set; } = DefaultCertificateRenewalGraceDays;

    public IReadOnlyList<string> EffectiveResolvers => Resolvers is { Count: > 0 } list ? list : DefaultResolvers;

    public bool IsValid() =>
        EffectiveResolvers.All(r => IPAddress.TryParse(r, out _))
        && DnsTimeoutSeconds is >= 1 and <= 30
        && RouteSyncIntervalSeconds is >= 5 and <= 3600
        && CertificateCheckIntervalSeconds is >= 5 and <= 3600
        && CertificateIssueTimeoutMinutes is >= 1 and <= 1440
        && CertificateRecheckHours is >= 1 and <= 168
        && CertificateRetryMinutes is >= 1 and <= 1440
        && CertificateWarningDays is >= 1 and <= 60
        && CertificateProbeTimeoutSeconds is >= 1 and <= 60
        && CertificateRenewalGraceDays is >= 1 and <= 20;
}
