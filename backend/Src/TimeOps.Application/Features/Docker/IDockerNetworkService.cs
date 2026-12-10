using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// The networks of a Docker host (host level): read on demand, nothing stored. Unused networks can be deleted; Docker's
/// built-in ones and TimeOps' own never are, and nothing is deleted while an application run is active on the host
/// (compose creates a project's network before its containers).
/// </summary>
public interface IDockerNetworkService
{
    /// <summary>Every network with who owns it and the containers attached (running or not).</summary>
    Task<Result<DockerHostNetworkListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>Removes one network (no container attached, running or stopped; not protected); audited.</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerNetworkRequest request, CancellationToken ct);

    /// <summary>Removes every network unused at this moment, one by one; each audited. Nothing to remove is not an error.</summary>
    Task<Result<DockerNetworkPruneResponse>> PruneAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);
}
