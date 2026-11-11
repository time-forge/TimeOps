using System.Security.Authentication;
using TimeOps.Application.Abstractions;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Connection;

namespace TimeOps.Infra.Kubernetes;

/// <summary>
/// Opens an API session for any cluster, directly, with its stored kubeconfig (decrypted in memory only) at its API
/// address. A server cluster without a stored kubeconfig (created before kubeconfigs were stored) gets it over SSH
/// first (<see cref="StoreServerKubeconfigAsync"/>, saved right away).
/// </summary>
public sealed class ClusterConnector(
    SshTunnelClusterConnector ssh,
    IClusterSessionFactory sessions,
    ISecretProtector secrets,
    IClusterRepository clusters,
    IServerRepository servers,
    TimeProvider time) : IClusterConnector
{
    /// <summary>Audit actor of a kubeconfig stored on first use (not a user action).</summary>
    public const string BackfillActor = "timeops";
    private const string NoKubeconfig = "The cluster has no kubeconfig. Replace it.";
    private const string KubeconfigUnusablePrefix = "The stored kubeconfig could not be used: ";
    private const string ServerKubeconfigInvalidPrefix = "The k3s kubeconfig on the node could not be used: ";

    public async Task<IClusterSession> OpenAsync(Cluster cluster, CancellationToken ct)
    {
        if (cluster.Source == ClusterSource.Server)
        {
            if (cluster.KubeconfigCiphertext is null)
            {
                await StoreServerKubeconfigAsync(cluster, BackfillActor, ct);
                await clusters.SaveChangesAsync(ct);
            }
            else if (await CurrentApiAddressAsync(cluster, ct) is { } address && address != cluster.ApiServer)
            {
                // The node's host was edited: follow it (the tunnel used to read the host per session).
                cluster.MoveServerApi(address);
                await clusters.SaveChangesAsync(ct);
            }
        }
        return Open(cluster);
    }

    /// <summary>The API address of the cluster's server node as it is now; null when the node is gone.</summary>
    private async Task<string?> CurrentApiAddressAsync(Cluster cluster, CancellationToken ct) =>
        cluster.PrimaryServerId is { } serverId && await servers.FindAsync(cluster.WorkspaceId, serverId, ct) is { } server
            ? SshTunnelClusterConnector.ServerApiAddress(server.Host)
            : null;

    public async Task StoreServerKubeconfigAsync(Cluster cluster, string actor, CancellationToken ct)
    {
        var (kubeconfig, apiServer) = await ssh.ReadKubeconfigAsync(cluster, ct);
        KubeconfigInfo info;
        try
        {
            info = KubeconfigInspector.Inspect(kubeconfig, context: null);
        }
        catch (KubeconfigInvalidException error)
        {
            // The inspector's message never quotes the file.
            throw new ClusterConnectException(ClusterFailure.KubeconfigUnreadable, ServerKubeconfigInvalidPrefix + error.Message, error);
        }
        var ciphertext = secrets.Encrypt(kubeconfig, new SecretScope(cluster.WorkspaceId, SecretPurposes.Kubeconfig));
        cluster.StoreServerKubeconfig(ciphertext, apiServer, info.Context, info.InsecureTls, actor, time.GetUtcNow().UtcDateTime);
    }

    private IClusterSession Open(Cluster cluster)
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

    /// <summary>Server clusters: the API is called directly at the node's port 6443.</summary>
    public const string ServerClusterHint =
        " TimeOps calls the node's Kubernetes API directly: check that port 6443 is reachable from TimeOps. If k3s was"
        + " reinstalled or its certificates rotated, use Refresh credentials.";

    public static string Describe(Exception error)
    {
        var tls = false;
        for (var e = error; e is not null; e = e.InnerException) tls |= e is AuthenticationException;
        return tls ? error.Message + TlsHint : error.InnerException is { } inner ? $"{error.Message} ({inner.Message})" : error.Message;
    }
}
