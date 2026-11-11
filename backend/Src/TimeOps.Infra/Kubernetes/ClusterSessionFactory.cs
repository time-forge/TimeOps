using TimeOps.Kubernetes.Connection;

namespace TimeOps.Infra.Kubernetes;

/// <summary>Builds the API session from kubeconfig text and the URL to use (tests add a stub API handler here).</summary>
public interface IClusterSessionFactory
{
    /// <param name="server">Replaces the kubeconfig's server; null keeps it.</param>
    /// <param name="context">Context to use; null = <c>current-context</c>.</param>
    IClusterSession Create(string kubeconfigYaml, Uri? server, string? context);
}

public sealed class KubeconfigSessionFactory : IClusterSessionFactory
{
    public IClusterSession Create(string kubeconfigYaml, Uri? server, string? context) => ClusterSession.FromKubeconfig(kubeconfigYaml, server, context);
}
