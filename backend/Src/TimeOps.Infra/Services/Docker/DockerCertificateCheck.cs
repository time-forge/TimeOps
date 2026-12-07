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
        foreach (var domain in probed)
            if (observations.TryGetValue(domain.Hostname, out var seen)) domain.RecordCert(seen.Status, seen.Issuer, seen.NotAfter, seen.Error, now);

        var timeout = settings.GetCertificates().IssueTimeout;
        var late = probed.Where(d => d.CertStatus == DomainCertStatus.Pending && d.CertPendingSince is { } since && now - since >= timeout).ToList();
        if (late.Count > 0) await FailLateAsync(workspaceId, hostId, late, now, ct);
    }

    /// <summary>Only routed HTTPS domains: anything else has no certificate to look at.</summary>
    private static bool IsProbed(DockerAppDomain domain) => domain.Https && domain.RouteStatus == DomainRouteStatus.Active;

    /// <summary>Pending past the issue timeout → failed, with the proxy's last log line about that hostname's certificate.</summary>
    private async Task FailLateAsync(Guid workspaceId, Guid hostId, IReadOnlyList<DockerAppDomain> late, DateTime now, CancellationToken ct)
    {
        var reasons = new Dictionary<string, string?>(StringComparer.Ordinal);
        var proxy = await locator.GetAsync(workspaceId, hostId, null, ct);
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (proxy.ContainerName is { } container && host is not null)
        {
            try
            {
                await using var session = await sessions.OpenAsync(host, ct);
                foreach (var domain in late)
                {
                    var window = now - domain.CertPendingSince!.Value + TimeSpan.FromMinutes(1);
                    reasons[domain.Hostname] = await session.Client.ProxyAcmeErrorAsync(container, domain.Hostname, window, ct);
                }
            }
            catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
            {
                logger.LogInformation("Proxy log of Docker host {HostId} could not be read: {Error}", hostId, error.Message);
            }
        }
        foreach (var domain in late)
            domain.RecordCert(DomainCertStatus.Failed, null, null, reasons.GetValueOrDefault(domain.Hostname) ?? IssueTimedOut, now);
    }
}
