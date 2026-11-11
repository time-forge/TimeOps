using k8s;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Servers;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Servers;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Discovery;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Kubernetes;

/// <summary>
/// SSH access to a server cluster's first server node (pinned host key). <see cref="ReadKubeconfigAsync"/> reads
/// <c>/etc/rancher/k3s/k3s.yaml</c> with <c>sudo -n</c> for <see cref="ClusterConnector"/>, which stores it and calls
/// the API directly. <see cref="OpenAsync"/> (a tunnel: a random local port forwarded to the node's 127.0.0.1:6443,
/// which the k3s certificate covers) is kept for later reuse and not called by default.
/// </summary>
public sealed class SshTunnelClusterConnector(
    IServerRepository servers,
    ICredentialRepository credentials,
    ServerSsh ssh,
    IClusterSessionFactory sessions,
    IOptions<MonitoringOptions> options)
{
    public const string ApiHost = LocalForward.LocalHost;
    public const int ApiPort = 6443;
    private const string NoNodeMessage = "The cluster has no server node.";
    private const string NodeMissingMessage = "The cluster's server node no longer exists.";
    private const string RootUser = "root";
    private const string KubeconfigInvalidPrefix = "The k3s kubeconfig on the node could not be used: ";
    private const string TunnelFailedPrefix = "Could not open the tunnel to the Kubernetes API: ";

    /// <summary>
    /// Reads the node's k3s kubeconfig over SSH (pinned host key) and closes the connection. Returns the kubeconfig (a
    /// secret: the caller encrypts it and never logs it) and the API address of the node (<c>https://&lt;host&gt;:6443</c>).
    /// </summary>
    /// <exception cref="ClusterConnectException"/>
    public async Task<(string Kubeconfig, string ApiServer)> ReadKubeconfigAsync(Cluster cluster, CancellationToken ct)
    {
        var (server, shell) = await ConnectAsync(cluster, ct);
        await using (shell)
        {
            try
            {
                var kubeconfig = await K3sKubeconfig.ReadAsync(shell, options.Value.CommandTimeout, ct, useSudo: server.Username != RootUser);
                return (kubeconfig, ServerApiAddress(server.Host));
            }
            catch (KubeconfigUnreadableException error)
            {
                throw new ClusterConnectException(ClusterFailure.KubeconfigUnreadable, error.Message, error);
            }
            catch (SshConnectException error)
            {
                throw new ClusterConnectException(ClusterFailure.ServerUnreachable, $"{server.Name}: {error.Message}", error);
            }
            catch (Exception error) when (error is not OperationCanceledException and not ClusterConnectException)
            {
                // Command timeout, socket errors: never a 500.
                throw new ClusterConnectException(ClusterFailure.ServerUnreachable, $"{server.Name}: {error.Message}", error);
            }
        }
    }

    /// <summary>The k3s API of a node, reached directly: <c>https://&lt;host&gt;:6443</c> (IPv6 literals in brackets).</summary>
    public static string ServerApiAddress(string host) => new UriBuilder(Uri.UriSchemeHttps, host.Trim(), ApiPort).Uri.GetLeftPart(UriPartial.Authority);

    /// <summary>
    /// Tunnel session (not used by default since the API is called directly; kept for clusters whose API port is not
    /// reachable, later): reads the kubeconfig and forwards a local port to the node's 127.0.0.1:6443.
    /// </summary>
    public async Task<IClusterSession> OpenAsync(Cluster cluster, CancellationToken ct)
    {
        var (server, shell) = await ConnectAsync(cluster, ct);
        return await OpenTunnelAsync(server, shell, ct);
    }

    private async Task<(Server Server, IRemoteShell Shell)> ConnectAsync(Cluster cluster, CancellationToken ct)
    {
        var serverId = cluster.PrimaryServerId ?? throw new ClusterConnectException(ClusterFailure.ServerUnreachable, NoNodeMessage);
        var server = await servers.FindAsync(cluster.WorkspaceId, serverId, ct)
            ?? throw new ClusterConnectException(ClusterFailure.ServerUnreachable, NodeMissingMessage);
        var credential = await credentials.FindAsync(cluster.WorkspaceId, server.CredentialId, ct)
            ?? throw new ClusterConnectException(ClusterFailure.ServerUnreachable, NodeMissingMessage);
        try
        {
            return (server, await ssh.ConnectPinnedAsync(server, credential, ct));
        }
        catch (SshConnectException error)
        {
            throw new ClusterConnectException(ClusterFailure.ServerUnreachable, $"{server.Name}: {error.Message}", error);
        }
    }

    private async Task<IClusterSession> OpenTunnelAsync(Server server, IRemoteShell shell, CancellationToken ct)
    {
        try
        {
            // Root reads the file directly (provisioning does not use sudo for root either).
            var kubeconfig = await K3sKubeconfig.ReadAsync(shell, options.Value.CommandTimeout, ct, useSudo: server.Username != RootUser);
            var forward = await shell.ForwardLocalAsync(ApiHost, ApiPort, ct);
            try
            {
                var session = sessions.Create(kubeconfig, new Uri($"https://{LocalForward.LocalHost}:{forward.LocalPort}"), context: null);
                return new TunneledSession(session, forward, shell);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                await forward.DisposeAsync();
                // The message of a kubeconfig parse error never contains the file's content.
                throw new ClusterConnectException(ClusterFailure.KubeconfigUnreadable, KubeconfigInvalidPrefix + error.GetType().Name, error);
            }
        }
        catch (KubeconfigUnreadableException error)
        {
            await shell.DisposeAsync();
            throw new ClusterConnectException(ClusterFailure.KubeconfigUnreadable, error.Message, error);
        }
        catch (SshConnectException error)
        {
            await shell.DisposeAsync();
            throw new ClusterConnectException(ClusterFailure.ServerUnreachable, $"{server.Name}: {error.Message}", error);
        }
        catch (ClusterConnectException)
        {
            await shell.DisposeAsync();
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await shell.DisposeAsync();
            throw;
        }
        catch (Exception error)
        {
            // Port forward, command timeout, socket errors: never a 500.
            await shell.DisposeAsync();
            throw new ClusterConnectException(ClusterFailure.ServerUnreachable, TunnelFailedPrefix + error.Message, error);
        }
    }

    /// <summary>The API session plus what keeps it reachable; disposing closes the session, the forward, then SSH.</summary>
    private sealed class TunneledSession(IClusterSession inner, ILocalForward forward, IRemoteShell shell) : IClusterSession
    {
        public IKubernetes Client => inner.Client;

        public ResourceDiscovery Discovery => inner.Discovery;

        public KubeRest Rest => inner.Rest;

        public Task<string> ServerVersionAsync(CancellationToken ct) => inner.ServerVersionAsync(ct);

        public async ValueTask DisposeAsync()
        {
            // Each part closes even when the one before fails (a dead SSH session can throw on Stop).
            try
            {
                await inner.DisposeAsync();
            }
            finally
            {
                try
                {
                    await forward.DisposeAsync();
                }
                finally
                {
                    await shell.DisposeAsync();
                }
            }
        }
    }
}
