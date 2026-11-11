using FluentResults;
using TimeOps.Contracts.Clusters;

namespace TimeOps.Application.Features.Clusters;

public interface IClusterService
{
    Task<Result<IReadOnlyList<ClusterResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<ClusterResponse>> GetAsync(Guid workspaceId, Guid clusterId, CancellationToken ct);

    /// <summary>Creates a single-node cluster from a ready k3s server, then checks it once (the result is recorded, not required).</summary>
    Task<Result<ClusterResponse>> CreateFromServerAsync(Guid workspaceId, CreateClusterFromServerRequest request, string actor, CancellationToken ct);

    /// <summary>Imports a cluster from a pasted kubeconfig (stored encrypted), then checks it once (recorded, not required).</summary>
    Task<Result<ClusterResponse>> ImportAsync(Guid workspaceId, ImportClusterRequest request, string actor, CancellationToken ct);

    /// <summary>Replaces the kubeconfig of an imported cluster and checks it again.</summary>
    Task<Result<ClusterResponse>> ReplaceKubeconfigAsync(Guid workspaceId, Guid clusterId, ReplaceKubeconfigRequest request, string actor,
        CancellationToken ct);

    /// <summary>
    /// Server clusters: reads the k3s kubeconfig over SSH again (k3s reinstalled, certificates rotated), stores it and
    /// checks the cluster.
    /// </summary>
    Task<Result<ClusterResponse>> RefreshCredentialsAsync(Guid workspaceId, Guid clusterId, string actor, CancellationToken ct);

    /// <summary>Connects with the stored kubeconfig and reads the API version; records ready / unreachable.</summary>
    Task<Result<ClusterResponse>> TestAsync(Guid workspaceId, Guid clusterId, CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid clusterId, CancellationToken ct);
}
