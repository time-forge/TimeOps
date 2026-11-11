using k8s;
using TimeOps.Kubernetes.Discovery;

namespace TimeOps.Kubernetes.Connection;

/// <summary>An authenticated connection to one cluster's API server, with a per-session discovery cache.</summary>
public interface IClusterSession : IAsyncDisposable
{
    IKubernetes Client { get; }

    ResourceDiscovery Discovery { get; }

    /// <summary>Generic object calls (GET, server-side apply, DELETE) for any kind.</summary>
    KubeRest Rest { get; }

    /// <summary>The API server's <c>gitVersion</c> (e.g. <c>v1.33.1+k3s1</c>).</summary>
    Task<string> ServerVersionAsync(CancellationToken ct);
}
