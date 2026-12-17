using Microsoft.Extensions.Options;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Settings;
using TimeOps.Contracts.Servers;

namespace TimeOps.Infra.Services.Settings;

public sealed class SettingsService(
    IOptions<MonitoringOptions> monitoring,
    IOptions<HealthCheckOptions> healthCheck,
    IOptions<DockerHealthCheckOptions> dockerHealthCheck,
    IOptions<DomainsOptions> domains,
    IOptions<OutboxOptions> outbox,
    IOptions<TimeOps.Application.Features.Builds.BuildsOptions> builds,
    IOptions<TimeOps.Application.Features.ServerFiles.ServerFilesOptions> serverFiles,
    IOptions<LoginRateLimitOptions> loginRateLimit) : ISettingsService
{
    public TimeOps.Application.Features.Builds.BuildSettings GetBuilds() => new(builds.Value.ImagesToKeep);

    public TimeOps.Application.Features.ServerFiles.ServerFileSettings GetServerFiles()
    {
        var o = serverFiles.Value;
        return new(TimeSpan.FromSeconds(o.IdleTimeoutSeconds), TimeSpan.FromSeconds(o.IdleCheckSeconds), o.MaxSessions, o.MaxTransfers,
            (long)o.MaxUploadMegabytes * 1024 * 1024, o.MaxEntries);
    }

    /// <summary>The UI polls as often as the Api samples: faster would only re-read the same numbers.</summary>
    public UiSettingsResponse GetUiSettings() => new(monitoring.Value.SampleIntervalSeconds);

    // TODO: read the database first once settings can be edited (admin page, validated, audited settings.update).
    public HealthCheckSettings GetHealthCheck() => ToSettings(healthCheck.Value);

    // TODO: same as GetHealthCheck.
    public HealthCheckSettings GetDockerHealthCheck() => ToSettings(dockerHealthCheck.Value);

    // TODO: same as GetHealthCheck.
    public DomainSettings GetDomains() =>
        new(domains.Value.EffectiveResolvers, TimeSpan.FromSeconds(domains.Value.DnsTimeoutSeconds),
            TimeSpan.FromSeconds(domains.Value.RouteSyncIntervalSeconds));

    public CertificateSettings GetCertificates()
    {
        var o = domains.Value;
        return new(o.CertificateChecksEnabled, TimeSpan.FromSeconds(o.CertificateCheckIntervalSeconds),
            TimeSpan.FromMinutes(o.CertificateIssueTimeoutMinutes), TimeSpan.FromHours(o.CertificateRecheckHours),
            TimeSpan.FromMinutes(o.CertificateRetryMinutes), o.CertificateWarningDays, TimeSpan.FromSeconds(o.CertificateProbeTimeoutSeconds),
            TimeSpan.FromDays(o.CertificateRenewalGraceDays));
    }

    // TODO: same as GetHealthCheck.
    public OutboxSettings GetOutbox()
    {
        var o = outbox.Value;
        return new(TimeSpan.FromSeconds(o.PollIntervalSeconds), TimeSpan.FromSeconds(o.LeaseSeconds), TimeSpan.FromSeconds(o.RetryBaseSeconds),
            TimeSpan.FromSeconds(o.RetryMaxSeconds), TimeSpan.FromHours(o.RetentionHours), o.BatchSize);
    }

    // TODO: same as GetHealthCheck (Settings → Security, docs/security.md).
    public LoginRateLimitSettings GetLoginRateLimit() =>
        new(loginRateLimit.Value.PermitLimit, TimeSpan.FromSeconds(loginRateLimit.Value.WindowSeconds));

    private static HealthCheckSettings ToSettings(HealthCheckOptionsBase o) =>
        new(o.Enabled, TimeSpan.FromSeconds(o.IntervalSeconds), o.MaxParallelism, TimeSpan.FromSeconds(o.AppTimeoutSeconds));
}
