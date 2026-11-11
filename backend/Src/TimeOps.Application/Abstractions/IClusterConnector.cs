using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Connection;

namespace TimeOps.Application.Abstractions;

public enum ClusterFailure
{
    /// <summary>SSH to the cluster's server node failed (unreachable, timeout, authentication, host key changed).</summary>
    ServerUnreachable,

    /// <summary>The kubeconfig could not be read on the node (no passwordless sudo, k3s not installed).</summary>
    KubeconfigUnreadable,

    /// <summary>The API server did not answer.</summary>
    ApiUnreachable,
}

/// <summary>The message is user-facing and holds no secrets.</summary>
public sealed class ClusterConnectException(ClusterFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public ClusterFailure Failure { get; } = failure;
}

/// <summary>
/// Opens an API session to a cluster for one request, run or check: directly, with the cluster's stored kubeconfig.
/// Disposing the session closes it.
/// </summary>
public interface IClusterConnector
{
    /// <summary>
    /// A server cluster without a stored kubeconfig gets it over SSH first (saved through the cluster repository).
    /// </summary>
    /// <exception cref="ClusterConnectException"/>
    Task<IClusterSession> OpenAsync(Cluster cluster, CancellationToken ct);

    /// <summary>
    /// Server clusters: reads the k3s kubeconfig over SSH and stores it on the tracked <paramref name="cluster"/>
    /// (encrypted); the caller saves. Used on create, backfill and "Refresh credentials".
    /// </summary>
    /// <exception cref="ClusterConnectException"/>
    Task StoreServerKubeconfigAsync(Cluster cluster, string actor, CancellationToken ct);
}
