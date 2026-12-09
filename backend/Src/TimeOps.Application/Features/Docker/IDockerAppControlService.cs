using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// Start, stop and restart a Docker application: its containers in dependency order (<c>depends_on</c>) through
/// <see cref="IDockerContainerService"/>, then read again. Not runs (no log, no host lock); saved changes are not applied.
/// </summary>
public interface IDockerAppControlService
{
    Task<Result<DockerAppResponse>> StartAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    Task<Result<DockerAppResponse>> StopAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    Task<Result<DockerAppResponse>> RestartAsync(Guid workspaceId, Guid appId, CancellationToken ct);
}
