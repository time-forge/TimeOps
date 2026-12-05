using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// The containers of a Docker host, independent of Docker applications (any container the daemon runs), like the
/// cluster pages for pods. Reads only; nothing is stored. Later: list, inspect, images (their own services).
/// </summary>
public interface IDockerContainerService
{
    /// <summary>The last lines of a container's log; shown only, never logged or stored by TimeOps.</summary>
    Task<Result<DockerContainerLogResponse>> GetLogsAsync(Guid workspaceId, Guid dockerHostId, DockerContainerLogRequest request,
        CancellationToken ct);
}
