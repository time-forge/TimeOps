using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// The containers of a Docker host, independent of Docker applications (any container the daemon runs), like the
/// cluster pages for pods. Read on demand; nothing is stored. Images and volumes have their own services.
/// </summary>
public interface IDockerContainerService
{
    /// <summary>Every container of the host (running or not), with who owns it.</summary>
    Task<Result<DockerHostContainerListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>One container in detail, with who owns it; never its environment, command or health-check output.</summary>
    Task<Result<DockerContainerDetailResponse>> GetAsync(Guid workspaceId, Guid dockerHostId, GetDockerContainerRequest request, CancellationToken ct);

    /// <summary>
    /// Starts, stops or restarts the containers, one by one in the order given; audited per container. Refused for
    /// TimeOps' own container and for a container of an application with an active run (nothing is done then).
    /// </summary>
    Task<Result> ActAsync(Guid workspaceId, Guid dockerHostId, DockerContainerActionRequest request, CancellationToken ct);

    /// <summary>Removes a container (running or not; its named volumes stay); audited. Same refusals as <see cref="ActAsync"/>.</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerContainerRequest request, CancellationToken ct);

    /// <summary>The last lines of a container's log; shown only, never logged or stored by TimeOps.</summary>
    Task<Result<DockerContainerLogResponse>> GetLogsAsync(Guid workspaceId, Guid dockerHostId, DockerContainerLogRequest request,
        CancellationToken ct);
}
