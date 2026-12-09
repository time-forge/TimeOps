using System.Globalization;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Features.Settings;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;
using DockerProxyStatus = TimeOps.Contracts.Docker.DockerProxyStatus;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// One Docker host's route sync (spec "Route sync"): proxy running? → per application with domains: join the target
/// containers' networks, rewrite <c>dynamic/app-&lt;project&gt;.yaml</c> from all its domains (or remove it), then the
/// shared file and stale files → record each domain's route status. Rebuilt from the database every time (idempotent).
/// Never takes the host's run lock; an app run never waits for it.
/// </summary>
public sealed class DockerRouteSync(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IDockerProxyLocator locator,
    DockerHostSessions sessions,
    IProxyRouteRenderer renderer,
    ICertificateIssuer issuer,
    ICertificateProbe probe,
    IDomainDnsChecker dns,
    ISettingsService settings,
    TimeProvider time,
    ILogger<DockerRouteSync> logger) : IDockerRouteSync
{
    public const string NoContainerFormat = "Service '{0}' has no running container: start the application (apply), then Sync now.";
    public const string HostNetworkFormat = "Service '{0}' uses network_mode {1}: the proxy cannot reach it.";
    public const string NoNetworkFormat = "Service '{0}' is on no user network the proxy can join (only Docker's default bridge).";
    public const string UnreachablePrefix = "The Docker host could not be reached: ";
    public const string ProxyFailedPrefix = "The proxy could not be updated: ";
    private const string HostMode = "host";
    private const string NoneMode = "none";
    private const string ContainerModePrefix = "container:";
    private const string HttpScheme = "http://";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static string Format(string format, params object[] values) => string.Format(CultureInfo.InvariantCulture, format, values);

    public async Task SyncHostAsync(Guid workspaceId, Guid hostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, hostId, ct);
        if (host is null) return;
        var routed = await apps.ListWithDomainsOnHostAsync(workspaceId, hostId, ct);
        var proxyApp = await apps.FindProxyAsync(workspaceId, hostId, ct);
        var stored = await locator.GetAsync(workspaceId, hostId, null, ct);
        if (stored.Status == DockerProxyStatus.NotInstalled || proxyApp is null)
        {
            // Nothing to connect to: no SSH needed.
            RecordWithoutProxy(routed);
            await SaveAsync(ct);
            return;
        }

        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            var client = session.Client;
            var proxy = await locator.GetAsync(workspaceId, hostId, client, ct);
            if (proxy.Status is not (DockerProxyStatus.Running or DockerProxyStatus.Unhealthy) || proxy.ContainerName is null)
            {
                RecordWithoutProxy(routed);
                await SaveAsync(ct);
                return;
            }

            var project = new ComposeProject(proxyApp.ComposeProject);
            await client.WriteProxyFileAsync(project, DockerProxy.SharedFile, renderer.RenderShared(), ct);
            var expected = new PublicAddresses(host.PublicIpv4, host.PublicIpv6);
            var wanted = new HashSet<string>(StringComparer.Ordinal) { DockerProxy.SharedFile };
            await using (var api = await client.OpenApiSessionAsync(ct))
            {
                foreach (var app in routed)
                {
                    var file = DockerProxy.AppFile(app.Name);
                    if (!app.Deployed)
                    {
                        Record([app], _ => (DomainRouteStatus.Inactive, null));
                        continue;
                    }
                    var written = await SyncAppAsync(app, client, api, project, proxy.ContainerName, file, expected, ct);
                    if (written) wanted.Add(file);
                }
            }

            // Files of applications that lost their last domain, were uninstalled or deleted.
            foreach (var stale in (await client.ListProxyFilesAsync(project, ct)).Where(f => !wanted.Contains(f)))
                await client.RemoveProxyFileAsync(project, stale, ct);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            // Transient: the domains stay pending (the worker retries), with the reason shown.
            logger.LogInformation("Route sync of Docker host {HostId} failed: {Error}", hostId, error.Message);
            var message = (error is DockerHostConnectException ? UnreachablePrefix : ProxyFailedPrefix) + error.Message;
            Record(routed, d => d.RouteStatus == DomainRouteStatus.Pending ? (DomainRouteStatus.Pending, message) : null);
        }
        await SaveAsync(ct);
    }

    /// <summary>Joins networks, writes or removes the application's file, records its domains. True when the file was written.</summary>
    private async Task<bool> SyncAppAsync(DockerApp app, DockerClient client, DockerApiSession api, ComposeProject proxyProject, string proxyContainer,
        string file, PublicAddresses expected, CancellationToken ct)
    {
        var containers = await client.PsAsync(new ComposeProject(app.ComposeProject), ct);
        var upstreams = new Dictionary<string, (List<string> Hosts, string? Error)>(StringComparer.Ordinal);
        foreach (var service in app.Domains.Where(d => d.RedirectToId is null).Select(d => d.Service).Distinct(StringComparer.Ordinal))
        {
            var running = containers.Where(c => c.Service == service && c.State == ContainerStates.Running).ToList();
            if (running.Count == 0)
            {
                upstreams[service] = ([], Format(NoContainerFormat, service));
                continue;
            }
            var targets = new List<string>();
            string? error = null;
            foreach (var container in running)
            {
                var networks = await api.InspectNetworksAsync(container.Name, ct);
                if (networks is null) continue;
                if (networks.NetworkMode == HostMode)
                {
                    targets.Add(DockerProxy.HostGateway);
                    continue;
                }
                if (networks.NetworkMode.StartsWith(ContainerModePrefix, StringComparison.Ordinal) || networks.NetworkMode == NoneMode)
                {
                    error = Format(HostNetworkFormat, service, networks.NetworkMode);
                    continue;
                }
                if (networks.Networks.Count == 0)
                {
                    error = Format(NoNetworkFormat, service);
                    continue;
                }
                foreach (var network in networks.Networks) await api.ConnectNetworkAsync(network, proxyContainer, ct);
                targets.Add(networks.Name);
            }
            upstreams[service] = (targets.Distinct(StringComparer.Ordinal).ToList(), targets.Count == 0 ? error ?? Format(NoContainerFormat, service) : null);
        }

        var ordered = app.Domains.OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToList();
        var routes = new List<ProxyRoute>();
        var errors = new Dictionary<Guid, string>();
        foreach (var domain in ordered)
        {
            var host = Hostname.Parse(domain.Hostname);
            if (domain.RedirectToId is { } targetId)
            {
                var target = ordered.FirstOrDefault(d => d.Id == targetId);
                if (target is null) continue;
                routes.Add(new ProxyRoute(host, domain.Path, false, [], issuer.ResolverFor(domain.Https, domain.Generated), Hostname.Parse(target.Hostname),
                    domain.Hsts));
                continue;
            }
            var (hosts, error) = upstreams[domain.Service];
            if (error is not null)
            {
                errors[domain.Id] = error;
                continue;
            }
            routes.Add(new ProxyRoute(host, domain.Path, domain.StripPath,
                hosts.Select(h => HttpScheme + h + ":" + domain.Port.ToString(CultureInfo.InvariantCulture)).ToList(),
                issuer.ResolverFor(domain.Https, domain.Generated), null, domain.Hsts));
        }

        if (routes.Count > 0) await client.WriteProxyFileAsync(proxyProject, file, renderer.RenderApp(app.Name, routes), ct);
        else await client.RemoveProxyFileAsync(proxyProject, file, ct);

        var certificates = await probe.ProbeAsync(app.WorkspaceId, app.DockerHostId,
            [.. ordered.Where(d => d.Https && !errors.ContainsKey(d.Id)).Select(d => d.Hostname)], ct);
        foreach (var domain in ordered)
        {
            if (domain.RouteStatus == DomainRouteStatus.Pending && !domain.Generated)
            {
                var result = await dns.CheckAsync(Hostname.Parse(domain.Hostname), expected, ct); // never fatal
                domain.RecordDns(result.Status, DockerDomainMappings.WriteAddresses(result.Addresses), Now);
            }
            if (errors.TryGetValue(domain.Id, out var failure))
            {
                domain.RecordRoute(DomainRouteStatus.Failed, failure, Now);
                continue;
            }
            domain.RecordRoute(DomainRouteStatus.Active, null, Now);
            if (certificates.TryGetValue(domain.Hostname, out var cert))
                domain.RecordCert(cert.Status, cert.Issuer, cert.NotAfter, cert.Error, Now,
                    CertificateRenewal.RenewBy(cert, settings.GetCertificates().RenewalGrace));
        }
        return routes.Count > 0;
    }

    public async Task CleanupAppAsync(DockerApp app, DockerClient client, Action<string> log, CancellationToken ct)
    {
        try
        {
            var proxy = await locator.GetAsync(app.WorkspaceId, app.DockerHostId, client, ct);
            if (proxy.AppName is null) return;
            await client.RemoveProxyFileAsync(new ComposeProject(proxy.AppName), DockerProxy.AppFile(app.Name), ct);
            log(Format(RemovedRoutesFormat, DockerProxy.AppFile(app.Name)));
            if (proxy.ContainerName is null) return;
            var containers = await client.PsAsync(new ComposeProject(app.ComposeProject), ct);
            await using var api = await client.OpenApiSessionAsync(ct);
            var networks = new HashSet<string>(StringComparer.Ordinal);
            foreach (var container in containers)
                if (await api.InspectNetworksAsync(container.Name, ct) is { } info) networks.UnionWith(info.Networks);
            foreach (var network in networks)
            {
                await api.DisconnectNetworkAsync(network, proxy.ContainerName, ct);
                log(Format(DisconnectedFormat, network));
            }
        }
        catch (Exception error) when (error is DockerCommandException or TimeoutException or IOException or ArgumentException)
        {
            log(Format(CleanupFailedFormat, error.Message));
        }
    }

    private const string RemovedRoutesFormat = "Proxy routes removed ({0}).";
    private const string DisconnectedFormat = "Proxy disconnected from network {0}.";
    private const string CleanupFailedFormat = "Proxy cleanup skipped: {0}";

    /// <summary>Applies <paramref name="change"/> to every domain; null = leave it.</summary>
    private void Record(IEnumerable<DockerApp> routed, Func<DockerAppDomain, (DomainRouteStatus Status, string? Error)?> change)
    {
        foreach (var domain in routed.SelectMany(a => a.Domains))
            if (change(domain) is { } next) domain.RecordRoute(next.Status, next.Error, Now);
    }

    /// <summary>
    /// A domain saved or deleted meanwhile (its <see cref="DockerAppDomain.ChangeToken"/> moved) refuses this round's
    /// statuses: it is pending again, so the next round rebuilds from what is stored then.
    /// </summary>
    /// <summary>No proxy to route to: deployed applications wait for it, the others are inactive.</summary>
    private void RecordWithoutProxy(IReadOnlyList<DockerApp> routed)
    {
        foreach (var app in routed)
            Record([app], _ => app.Deployed ? (DomainRouteStatus.WaitingProxy, null) : (DomainRouteStatus.Inactive, null));
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        if (!await apps.TrySaveRouteResultsAsync(ct))
            logger.LogDebug("Route sync: a domain changed while syncing; the next round picks it up");
    }
}
