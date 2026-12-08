using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// The volumes of a Docker host (host level, like <see cref="IDockerContainerService"/>): read from the daemon on demand,
/// nothing stored. Application pages ask for their compose project's volumes.
/// </summary>
public interface IDockerVolumeService
{
    /// <summary>A compose project's named volumes with their mounts (and sizes when asked), and its bind mounts.</summary>
    Task<Result<DockerVolumeListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, DockerVolumeListRequest request, CancellationToken ct);

    /// <summary>
    /// Removes a volume of a non-system Docker application of this workspace that no container uses; audited. Anything
    /// else (TimeOps' own, the proxy's, a volume of no application) is refused.
    /// </summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerVolumeRequest request, CancellationToken ct);
}
