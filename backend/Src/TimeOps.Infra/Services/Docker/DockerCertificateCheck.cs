using Microsoft.Extensions.Logging;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Features.Settings;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <inheritdoc cref="IDockerCertificateCheck"/>
public sealed class DockerCertificateCheck(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IDockerProxyLocator locator,
    DockerHostSessions sessions,
    ICertificateProbe probe,
    ISettingsService settings,
    TimeProvider time,
    ILogger<DockerCertificateCheck> logger) : IDockerCertificateCheck
{
    public const string IssueTimedOut = "The proxy did not get a certificate in time and logged no reason.";
    public const string RenewalNoReason = "The proxy has not renewed the certificate and logged no reason in its recent log.";

    /// <summary>How far back the proxy log is read for an overdue renewal (Docker keeps what its log driver keeps).</summary>
    private static readonly TimeSpan MaxRenewalLogWindow = TimeSpan.FromDays(31);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task CheckHostAsync(Guid workspaceId, Guid hostId, CancellationToken ct)
    {
        var routed = await apps.ListWithDomainsOnHostAsync(workspaceId, hostId, ct);
        var domains = routed.SelectMany(a => a.Domains).Where(IsProbed).ToList();
        if (domains.Count == 0) return;
        await RecordAsync(workspaceId, hostId, domains, ct);
        if (!await apps.TrySaveRouteResultsAsync(ct))
            logger.LogDebug("Certificate results of Docker host {HostId} dropped: a domain changed meanwhile", hostId);
    }

    public async Task RecordAsync(Guid workspaceId, Guid hostId, IReadOnlyList<DockerAppDomain> domains, CancellationToken ct)
    {
        var probed = domains.Where(IsProbed).ToList();
        if (probed.Count == 0) return;
        var observations = await probe.ProbeAsync(workspaceId, hostId, [.. probed.Select(d => d.Hostname)], ct);
        var now = Now;
        var certificates = settings.GetCertificates();
        foreach (var domain in probed)
            if (observations.TryGetValue(domain.Hostname, out var seen))
                domain.RecordCert(seen.Status, seen.Issuer, seen.NotAfter, seen.Error, now, CertificateRenewal.RenewBy(seen, certificates.RenewalGrace));

        var late = probed.Where(d => d.CertStatus == DomainCertStatus.Pending && d.CertPendingSince is { } since && now - since >= certificates.IssueTimeout)
            .ToList();
        // Still the old certificate after the proxy should have renewed it: say why, from the proxy's log.
        var overdue = probed.Where(d => d.IsRenewalOverdue(now)).ToList();
        if (late.Count == 0 && overdue.Count == 0) return;
        var windows = late.Select(d => (d.Hostname, Window: now - d.CertPendingSince!.Value + TimeSpan.FromMinutes(1)))
            .Concat(overdue.Select(d => (d.Hostname, Window: RenewalWindow(d, certificates.RenewalGrace, now))))
            .ToList();
        var reasons = await ReadAcmeErrorsAsync(workspaceId, hostId, windows, ct);
        foreach (var domain in late)
            domain.RecordCert(DomainCertStatus.Failed, null, null, reasons.GetValueOrDefault(domain.Hostname) ?? IssueTimedOut, now);
        foreach (var domain in overdue)
            domain.RecordRenewalError(reasons.GetValueOrDefault(domain.Hostname) ?? RenewalNoReason, now);
    }

    /// <summary>Since the proxy started renewing (renew-by minus the grace) plus a day, at most <see cref="MaxRenewalLogWindow"/>.</summary>
    private static TimeSpan RenewalWindow(DockerAppDomain domain, TimeSpan grace, DateTime now)
    {
        var window = now - (domain.CertRenewBy!.Value - grace) + TimeSpan.FromDays(1);
        return window < MaxRenewalLogWindow ? window : MaxRenewalLogWindow;
    }

    /// <summary>Only routed HTTPS domains: anything else has no certificate to look at.</summary>
    private static bool IsProbed(DockerAppDomain domain) => domain.Https && domain.RouteStatus == DomainRouteStatus.Active;

    /// <summary>The proxy's last log line about each hostname's certificate within its window; missing when the log could not be read.</summary>
    private async Task<Dictionary<string, string?>> ReadAcmeErrorsAsync(Guid workspaceId, Guid hostId,
        IReadOnlyList<(string Hostname, TimeSpan Window)> requests, CancellationToken ct)
    {
        var reasons = new Dictionary<string, string?>(StringComparer.Ordinal);
        var proxy = await locator.GetAsync(workspaceId, hostId, null, ct);
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (proxy.ContainerName is { } container && host is not null)
        {
            try
            {
                await using var session = await sessions.OpenAsync(host, ct);
                foreach (var (hostname, window) in requests)
                    reasons[hostname] = await session.Client.ProxyAcmeErrorAsync(container, hostname, window, ct);
            }
            catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
            {
                logger.LogInformation("Proxy log of Docker host {HostId} could not be read: {Error}", hostId, error.Message);
            }
        }
        return reasons;
    }
}
