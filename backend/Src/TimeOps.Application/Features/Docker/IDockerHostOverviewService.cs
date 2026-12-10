using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>A Docker host's overview (daemon facts, disk use by kind, the server disk holding Docker's data) and build cache removal.</summary>
public interface IDockerHostOverviewService
{
    /// <param name="volumes">Measure volume sizes too (slow on large volumes).</param>
    Task<Result<DockerHostOverviewResponse>> GetAsync(Guid workspaceId, Guid dockerHostId, bool volumes, CancellationToken ct);

    /// <summary>Removes every unused build cache entry; refused while an application run is active on the host.</summary>
    Task<Result<DockerBuildCachePruneResponse>> PruneBuildCacheAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);
}
