using FluentResults;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Docker;

/// <summary>The application's running containers from its snapshot, read through the host-level container service.</summary>
public sealed class DockerAppStatsService(IDockerAppRepository apps, IDockerContainerService containers) : IDockerAppStatsService
{
    public async Task<Result<DockerAppStatsResponse>> GetAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        var running = DockerMappings.ReadContainers(app.ContainersJson)
            .Where(c => c.State == ContainerStates.Running)
            .Select(c => new DockerContainerKey(c.Name, c.Id))
            .ToList();
        if (running.Count == 0) return new DockerAppStatsResponse([]);
        var stats = await containers.GetStatsAsync(workspaceId, app.DockerHostId, running, ct);
        return stats.IsFailed ? Result.Fail(stats.Errors) : new DockerAppStatsResponse(stats.Value);
    }
}
