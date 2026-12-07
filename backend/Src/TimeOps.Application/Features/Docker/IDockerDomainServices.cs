using FluentResults;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using DockerProxyStatus = TimeOps.Contracts.Docker.DockerProxyStatus;

namespace TimeOps.Application.Features.Docker;

/// <summary>A Docker host's proxy as <see cref="IDockerProxyLocator"/> sees it.</summary>
/// <param name="ContainerName">The proxy container (live reads, or the stored containers); null when none.</param>
public sealed record DockerProxyState(DockerProxyStatus Status, Guid? AppId, string? AppName, string? Version, DateTime? CheckedAt,
    string? ContainerName)
{
    public static readonly DockerProxyState None = new(DockerProxyStatus.NotInstalled, null, null, null, null, null);
}

/// <summary>
/// The one answer to "does this Docker host have a proxy, and does it run" (spec "Proxy state"). Nothing else reads the
/// <c>role = proxy</c> application or its container; adopting another proxy changes only the implementation.
/// </summary>
public interface IDockerProxyLocator
{
    /// <param name="live">An open client of the host: reads the proxy's containers now; null = the stored state (no SSH).</param>
    Task<DockerProxyState> GetAsync(Guid workspaceId, Guid hostId, DockerClient? live, CancellationToken ct);
}

/// <summary>Use cases of a Docker host's proxy: state, install (system app + apply run), public addresses.</summary>
public interface IDockerProxyService
{
    Task<Result<DockerProxyResponse>> GetAsync(Guid workspaceId, Guid hostId, CancellationToken ct);

    /// <summary>
    /// Creates the <c>timeops-proxy</c> system application (or reuses an uninstalled one) and starts its apply run. Refuses
    /// when a proxy runs already, when ports 80 / 443 are taken on the host, or when a foreign <c>timeops-proxy</c> project exists.
    /// </summary>
    Task<Result<DockerProxyInstallResponse>> InstallAsync(Guid workspaceId, Guid hostId, InstallDockerProxyRequest request, string actor,
        CancellationToken ct);

    /// <summary>
    /// Switches the proxy between Let's Encrypt's staging and production CA (spec 2026-12-06-certificates-design "C1b"):
    /// moves <c>acme.json</c> aside on the host (kept as a backup), re-renders the proxy app and starts its apply run, so
    /// every domain requests a certificate from the other CA. Same CA as today: nothing happens (<c>RunId</c> null).
    /// </summary>
    Task<Result<DockerProxyCaResponse>> SetCaAsync(Guid workspaceId, Guid hostId, SetDockerProxyCaRequest request, string actor, CancellationToken ct);

    /// <summary>Asks the host (over SSH) for its public IPv4 / IPv6 and stores them.</summary>
    Task<Result<DockerProxyResponse>> DetectAddressesAsync(Guid workspaceId, Guid hostId, CancellationToken ct);

    Task<Result<DockerProxyResponse>> SetAddressesAsync(Guid workspaceId, Guid hostId, SetDockerHostAddressesRequest request, CancellationToken ct);
}

/// <summary>Use cases of a Docker application's domains. Saving never waits for the proxy: it marks the domains pending and wakes the route sync.</summary>
public interface IDockerAppDomainService
{
    Task<Result<DockerDomainListResponse>> ListAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    Task<Result<DockerDomainResponse>> CreateAsync(Guid workspaceId, Guid appId, SaveDockerDomainRequest request, string actor, CancellationToken ct);

    Task<Result<DockerDomainResponse>> UpdateAsync(Guid workspaceId, Guid appId, Guid domainId, SaveDockerDomainRequest request, string actor,
        CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid appId, Guid domainId, CancellationToken ct);

    /// <summary>Adds a generated <c>sslip.io</c> domain (HTTP only) for the application's main service.</summary>
    Task<Result<DockerDomainResponse>> GenerateAsync(Guid workspaceId, Guid appId, string actor, CancellationToken ct);

    /// <summary>"Sync now": every domain of the application back to pending, the route sync woken.</summary>
    Task<Result<DockerDomainListResponse>> SyncAsync(Guid workspaceId, Guid appId, CancellationToken ct);
}

/// <summary>
/// Applies the domains of one Docker host to its proxy: joins networks, rewrites route files, records statuses (spec
/// "Route sync"). Idempotent; driven by <c>DockerRouteSyncWorker</c> under the host's route sync lease.
/// </summary>
public interface IDockerRouteSync
{
    Task SyncHostAsync(Guid workspaceId, Guid hostId, CancellationToken ct);

    /// <summary>
    /// Before an uninstall's <c>compose down</c>, best effort: removes the application's route file and disconnects the
    /// proxy from its networks. Never throws (failures go to <paramref name="log"/>).
    /// </summary>
    Task CleanupAppAsync(DockerApp app, DockerClient client, Action<string> log, CancellationToken ct);
}

/// <summary>Wakes the route sync worker after a save (in-process; the worker also sweeps on a timer).</summary>
public interface IDockerRouteSyncSignal
{
    void Notify();

    /// <summary>Returns when notified or after <paramref name="timeout"/>.</summary>
    Task WaitAsync(TimeSpan timeout, CancellationToken ct);
}

/// <summary>One router of a route file.</summary>
/// <param name="Upstreams">Server URLs (<c>http://container:port</c>); empty only with <paramref name="RedirectTo"/>.</param>
/// <param name="CertResolver">The proxy's ACME resolver; null = HTTP only.</param>
/// <param name="Hsts">Adds <c>Strict-Transport-Security</c> on the HTTPS router (only with a <see cref="CertResolver"/>).</param>
public sealed record ProxyRoute(Hostname Host, string Path, bool StripPath, IReadOnlyList<string> Upstreams, string? CertResolver, Hostname? RedirectTo,
    bool Hsts = false);

/// <summary>Route files of the host's proxy (Traefik dynamic configuration now).</summary>
public interface IProxyRouteRenderer
{
    /// <summary>The application's file: routers named <c>&lt;project&gt;-&lt;index&gt;</c>, never from a hostname.</summary>
    string RenderApp(string project, IReadOnlyList<ProxyRoute> routes);

    /// <summary>The TimeOps-owned file: the HTTPS redirect middleware and the catch-all (404, no certificate resolver).</summary>
    string RenderShared();
}
