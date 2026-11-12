using FluentResults;
using TimeOps.Contracts.Apps;

namespace TimeOps.Application.Features.Apps;

/// <summary>An application's live objects in its cluster (read now, nothing stored).</summary>
public interface IAppResourceService
{
    /// <summary>
    /// The application's inventory read live, with the children of those objects (ReplicaSets, Pods, Jobs, EndpointSlices)
    /// and the health of each. Cluster errors are those of the cluster pages.
    /// </summary>
    Task<Result<AppResourceTreeResponse>> GetTreeAsync(Guid workspaceId, Guid appId, CancellationToken ct);
}
