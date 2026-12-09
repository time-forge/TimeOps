using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>The images of a Docker host (host level): read on demand, nothing stored.</summary>
public interface IDockerImageService
{
    /// <summary>Every image with the containers using it.</summary>
    Task<Result<DockerImageListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>Removes an image no container uses (every tag of it); audited.</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerImageRequest request, CancellationToken ct);

    /// <summary>Removes every image no container uses; audited.</summary>
    Task<Result<DockerImagePruneResponse>> PruneAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);
}
