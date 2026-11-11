using System.Security.Authentication;
using TimeOps.Application.Abstractions;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Connection;

namespace TimeOps.Infra.Kubernetes;

/// <summary>
/// Opens an API session for any cluster: server clusters through the SSH tunnel, imported clusters directly with their
/// stored kubeconfig (decrypted in memory only) at their API address.
/// </summary>
public sealed class ClusterConnector(SshTunnelClusterConnector tunnel, IClusterSessionFactory sessions, ISecretProtector secrets) : IClusterConnector
{
    private const string NoKubeconfig = "The cluster has no kubeconfig. Replace it.";
    private const string KubeconfigUnusablePrefix = "The stored kubeconfig could not be used: ";

    public Task<IClusterSession> OpenAsync(Cluster cluster, CancellationToken ct) =>
        cluster.Source == ClusterSource.Kubeconfig ? Task.FromResult(OpenImported(cluster)) : tunnel.OpenAsync(cluster, ct);

    private IClusterSession OpenImported(Cluster cluster)
    {
        if (cluster.KubeconfigCiphertext is null) throw new ClusterConnectException(ClusterFailure.KubeconfigUnreadable, NoKubeconfig);
        try
        {
            var kubeconfig = secrets.Decrypt(cluster.KubeconfigCiphertext, new SecretScope(cluster.WorkspaceId, SecretPurposes.Kubeconfig));
            return sessions.Create(kubeconfig, cluster.ApiServer is null ? null : new Uri(cluster.ApiServer), cluster.ContextName);
        }
        catch (Exception error) when (error is not ClusterConnectException)
        {
            // Never the file or the exception message (parsers can quote the input): the type is enough.
            throw new ClusterConnectException(ClusterFailure.KubeconfigUnreadable, KubeconfigUnusablePrefix + error.GetType().Name, error);
        }
    }
}

/// <summary>User-facing text for API connection failures (TLS failures get the likely fixes).</summary>
public static class KubeConnectionErrors
{
    // With a CA in the kubeconfig, KubernetesClient checks the chain against that CA only (not the host name), so the
    // usual cause is a kubeconfig of another cluster; without one, the system trust store also checks the name.
    private const string TlsHint =
        " The API certificate could not be verified: it is not signed by the kubeconfig's certificate authority (a kubeconfig"
        + " of another cluster, or an outdated one), or it does not cover this address (k3s: add it with --tls-san <address> and restart k3s).";

    public static string Describe(Exception error)
    {
        var tls = false;
        for (var e = error; e is not null; e = e.InnerException) tls |= e is AuthenticationException;
        return tls ? error.Message + TlsHint : error.InnerException is { } inner ? $"{error.Message} ({inner.Message})" : error.Message;
    }
}
