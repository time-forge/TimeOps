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
/// Reaches a k3s API through SSH: connects to the cluster's first server node (pinned host key), reads
/// <c>/etc/rancher/k3s/k3s.yaml</c> with <c>sudo -n</c> (kept in memory only), forwards a random local port to the
/// node's 127.0.0.1:6443 and points the kubeconfig at it (the k3s certificate covers 127.0.0.1).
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

    public async Task<IClusterSession> OpenAsync(Cluster cluster, CancellationToken ct)
    {
        var serverId = cluster.PrimaryServerId ?? throw new ClusterConnectException(ClusterFailure.ServerUnreachable, NoNodeMessage);
        var server = await servers.FindAsync(cluster.WorkspaceId, serverId, ct)
            ?? throw new ClusterConnectException(ClusterFailure.ServerUnreachable, NodeMissingMessage);
        var credential = await credentials.FindAsync(cluster.WorkspaceId, server.CredentialId, ct)
            ?? throw new ClusterConnectException(ClusterFailure.ServerUnreachable, NodeMissingMessage);

        IRemoteShell shell;
        try
        {
            shell = await ssh.ConnectPinnedAsync(server, credential, ct);
        }
        catch (SshConnectException error)
        {
            throw new ClusterConnectException(ClusterFailure.ServerUnreachable, $"{server.Name}: {error.Message}", error);
        }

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
