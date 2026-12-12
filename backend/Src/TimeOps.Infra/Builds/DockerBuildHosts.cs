using TimeOps.Application.Features.Builds;
using TimeOps.Builds;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Servers;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Builds;

/// <summary>
/// <see cref="IBuildHosts"/> over the workspace's Docker hosts: the host's server with its pinned host key and credential
/// (<see cref="ServerSsh"/>). The Builds feature sees only names and a shell.
/// </summary>
public sealed class DockerBuildHosts(IDockerHostRepository hosts, IServerRepository servers, ICredentialRepository credentials, ServerSsh ssh)
    : IBuildHosts
{
    private const string HostGone = "The Docker host no longer exists.";
    private const string ServerGone = "The Docker host's server no longer exists.";
    private const string CredentialGone = "The server's credential was deleted. Choose another one on the server.";
    private const string DescriptionFormat = "{0} ({1}) as {2}";
    private const string ConnectFailedFormat = "{0}: {1}";

    public async Task<BuildHostInfo?> FindAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        await hosts.FindAsync(workspaceId, dockerHostId, ct) is { } host ? new BuildHostInfo(host.Name) : null;

    public async Task<IBuildHostSession> OpenAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct) ?? throw new BuildHostException(HostGone);
        var server = await servers.FindAsync(workspaceId, host.ServerId, ct) ?? throw new BuildHostException(ServerGone);
        var credential = await credentials.FindAsync(workspaceId, server.CredentialId, ct) ?? throw new BuildHostException(CredentialGone);
        try
        {
            var shell = await ssh.ConnectPinnedAsync(server, credential, ct);
            return new Session(string.Format(System.Globalization.CultureInfo.InvariantCulture, DescriptionFormat, server.Name, server.Host,
                server.Username), shell);
        }
        catch (SshConnectException error)
        {
            throw new BuildHostException(string.Format(System.Globalization.CultureInfo.InvariantCulture, ConnectFailedFormat, server.Name, error.Message), error);
        }
    }

    private sealed class Session(string description, IRemoteShell shell) : IBuildHostSession
    {
        public string Description { get; } = description;

        public IBuildShell Shell { get; } = new SshBuildShell(shell);

        public ValueTask DisposeAsync() => shell.DisposeAsync();
    }
}

/// <summary>
/// The build engine's shell over an SSH.NET session (the stdin-stream overload: TERM first on cancel or timeout). SSH
/// failures leave as <see cref="TimeoutException"/> / <see cref="IOException"/>, as for the Docker engine.
/// </summary>
internal sealed class SshBuildShell(IRemoteShell shell) : IBuildShell
{
    public async Task<int> RunAsync(string command, Stream stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
    {
        try
        {
            return await shell.RunStreamingAsync(command, stdin, timeout, onLine, ct);
        }
        catch (SshConnectException error) when (error.Failure == SshFailure.Timeout)
        {
            throw new TimeoutException(error.Message, error);
        }
        catch (SshConnectException error)
        {
            throw new IOException(error.Message, error);
        }
    }
}
