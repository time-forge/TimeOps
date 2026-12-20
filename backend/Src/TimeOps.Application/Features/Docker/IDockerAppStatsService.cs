using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// Live CPU and memory of a Docker application (spec 2026-12-20-docker-app-resource-view-design): its running containers
/// come from the stored snapshot, never from the caller; the read itself is the host-level
/// <see cref="IDockerContainerService.GetStatsAsync"/>.
/// </summary>
public interface IDockerAppStatsService
{
    Task<Result<DockerAppStatsResponse>> GetAsync(Guid workspaceId, Guid appId, CancellationToken ct);
}
