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

    /// <summary>
    /// The detail sheet: properties, the object's events and, for Secrets, key names, sizes and the keys an application
    /// fills from workspace secrets (no values).
    /// </summary>
    Task<Result<ResourceDetailResponse>> GetDetailAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, CancellationToken ct);

    /// <summary>
    /// The object as YAML for the editor (no managed fields, status or last-applied). A Secret's <c>data</c> is included
    /// in base64 and the read is audited as a reveal.
    /// </summary>
    Task<Result<ResourceYamlResponse>> GetYamlAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, CancellationToken ct);

    /// <summary>Replaces the object with edited YAML, conditionally on its resource version (field manager <c>timeops-ui</c>).</summary>
    Task<Result<ResourceYamlResponse>> ReplaceAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name,
        ReplaceResourceRequest request, CancellationToken ct);

    /// <summary>
    /// Deletes the object (background propagation). With <paramref name="uid"/> only that exact object: one recreated
    /// under the same name since it was listed is not deleted (409 <c>CLUSTER_RESOURCE_RECREATED</c>).
    /// </summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, string? uid, CancellationToken ct);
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

/// <summary>A Secret's values: read all at once (audited reveal) and changed per key (audited update).</summary>
public interface IClusterSecretService
{
    Task<Result<SecretDataResponse>> RevealAsync(Guid workspaceId, Guid clusterId, string ns, string name, CancellationToken ct);

    Task<Result<SecretDataResponse>> UpdateAsync(Guid workspaceId, Guid clusterId, string ns, string name, UpdateSecretDataRequest request,
        CancellationToken ct);
}

/// <summary>A ConfigMap's values changed per key from the detail sheet (audited update naming keys only).</summary>
public interface IClusterConfigMapService
{
    Task<Result<ConfigMapDataResponse>> UpdateAsync(Guid workspaceId, Guid clusterId, string ns, string name,
        UpdateConfigMapDataRequest request, CancellationToken ct);
}
