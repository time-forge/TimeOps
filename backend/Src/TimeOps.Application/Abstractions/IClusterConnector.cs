using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Connection;

namespace TimeOps.Application.Abstractions;

public enum ClusterFailure
{
    /// <summary>SSH to the cluster's server node failed (unreachable, timeout, authentication, host key changed).</summary>
    ServerUnreachable,

    /// <summary>The kubeconfig could not be read on the node (no passwordless sudo, k3s not installed).</summary>
    KubeconfigUnreadable,

    /// <summary>The API server did not answer through the tunnel.</summary>
    ApiUnreachable,
}

/// <summary>The message is user-facing and holds no secrets.</summary>
public sealed class ClusterConnectException(ClusterFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public ClusterFailure Failure { get; } = failure;
}

/// <summary>
/// Opens an API session to a cluster for one run or check. The platform connects through an SSH tunnel to the first
/// server node; the kubeconfig is read per session and never stored. Disposing the session closes everything.
/// </summary>
public interface IClusterConnector
{
    /// <exception cref="ClusterConnectException"/>
    Task<IClusterSession> OpenAsync(Cluster cluster, CancellationToken ct);
}
