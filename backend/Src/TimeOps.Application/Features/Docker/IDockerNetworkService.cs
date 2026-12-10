using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>The networks of a Docker host (host level): read on demand, nothing stored, nothing changed.</summary>
public interface IDockerNetworkService
{
    /// <summary>Every network with who owns it and the containers attached (running or not).</summary>
    Task<Result<DockerHostNetworkListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);
}
