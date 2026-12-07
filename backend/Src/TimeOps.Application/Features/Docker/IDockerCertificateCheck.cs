using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// Certificate status of a Docker host's domains (spec 2026-12-06-certificates-design "C1"): probes what the proxy serves,
/// records it, and fails a certificate still pending after the issue timeout with the proxy's own error. Read-only on the
/// host: never writes route files, never restarts the proxy, never takes a run lock. Driven by <c>DockerCertificateWorker</c>
/// and the domain rechecks.
/// </summary>
public interface IDockerCertificateCheck
{
    /// <summary>Probes every routed HTTPS domain of the host and saves (a user change made meanwhile wins).</summary>
    Task CheckHostAsync(Guid workspaceId, Guid hostId, CancellationToken ct);

    /// <summary>Probes the given tracked domains of one host and records the results; the caller saves.</summary>
    Task RecordAsync(Guid workspaceId, Guid hostId, IReadOnlyList<DockerAppDomain> domains, CancellationToken ct);
}
