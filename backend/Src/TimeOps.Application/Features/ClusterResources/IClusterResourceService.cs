using FluentResults;
using TimeOps.Contracts.ClusterResources;

namespace TimeOps.Application.Features.ClusterResources;

/// <summary>
/// Kubernetes objects of a cluster, Lens-style (fixed kind catalog <c>ResourceKinds</c>). Every call opens a direct API
/// session through <c>IClusterConnector</c>; nothing is stored. <c>kind</c> is the catalog slug (<c>pods</c>,
/// <c>configmaps</c>, ...).
/// </summary>
public interface IClusterResourceService
{
    /// <summary>
    /// The whole list of the kind whose summary is <typeparamref name="TSummary"/> (<see cref="ResourceSummaries"/>),
    /// one namespace or all, capped.
    /// </summary>
    Task<Result<ResourceListResponse<TSummary>>> ListAsync<TSummary>(Guid workspaceId, Guid clusterId, string? ns, CancellationToken ct);

    /// <summary>The object as YAML for the editor (sanitized: no Secret values, no managed fields).</summary>
    Task<Result<ResourceYamlResponse>> GetYamlAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, CancellationToken ct);

    /// <summary>Replaces the object with edited YAML, conditionally on its resource version (field manager <c>timeops-ui</c>).</summary>
    Task<Result<ResourceYamlResponse>> ReplaceAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name,
        ReplaceResourceRequest request, CancellationToken ct);

    /// <summary>Deletes the object (background propagation).</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, CancellationToken ct);
}

/// <summary>Workload actions (Deployments, StatefulSets, DaemonSets), as <c>kubectl rollout restart</c> / <c>kubectl scale</c>.</summary>
public interface IWorkloadService
{
    Task<Result> RestartAsync(Guid workspaceId, Guid clusterId, string kind, string ns, string name, CancellationToken ct);

    Task<Result> ScaleAsync(Guid workspaceId, Guid clusterId, string kind, string ns, string name, ScaleWorkloadRequest request, CancellationToken ct);
}

/// <summary>Pod logs, passed through: never stored or logged.</summary>
public interface IPodLogService
{
    Task<Result<PodLogResponse>> ReadAsync(Guid workspaceId, Guid clusterId, string ns, string pod, PodLogRequest request, CancellationToken ct);
}
