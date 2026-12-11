using Microsoft.Extensions.Options;
using TimeOps.Application.Features.Servers;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Servers;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Docker;

/// <summary>A Docker host could not be reached (server gone, SSH failed). The message names the server, never a secret.</summary>
public sealed class DockerHostConnectException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>An open SSH session to a Docker host's server and the engine client on top of it.</summary>
public sealed class DockerSession(Server server, IRemoteShell shell, DockerClient client) : IAsyncDisposable
{
    public Server Server { get; } = server;

    public DockerClient Client { get; } = client;

    /// <summary>A local port forwarded to the host's own loopback (<c>127.0.0.1:<paramref name="port"/></c>); the caller disposes it.</summary>
    public Task<ILocalForward> ForwardLocalAsync(int port, CancellationToken ct) => shell.ForwardLocalAsync(LocalForward.LocalHost, port, ct);

    public ValueTask DisposeAsync() => shell.DisposeAsync();
}

/// <summary>
/// Opens <see cref="DockerSession"/>s: the host's server with its pinned host key and credential (<see cref="ServerSsh"/>).
/// Not a use case: registered by hand in <c>InfraSetup</c>.
/// </summary>
public sealed class DockerHostSessions(IServerRepository servers, ICredentialRepository credentials, ServerSsh ssh, IOptions<MonitoringOptions> options)
{
    private const string ServerGone = "The Docker host's server no longer exists.";
    private const string CredentialGone = "The server's credential was deleted. Choose another one on the server.";

    /// <exception cref="DockerHostConnectException"/>
    public async Task<DockerSession> OpenAsync(DockerHost host, CancellationToken ct)
    {
        var server = await servers.FindAsync(host.WorkspaceId, host.ServerId, ct) ?? throw new DockerHostConnectException(ServerGone);
        var credential = await credentials.FindAsync(host.WorkspaceId, server.CredentialId, ct)
                         ?? throw new DockerHostConnectException(CredentialGone);
        try
        {
            var shell = await ssh.ConnectPinnedAsync(server, credential, ct);
            return new DockerSession(server, shell, new DockerClient(new SshDockerShell(shell), options.Value.CommandTimeout));
        }
        catch (SshConnectException error)
        {
            throw new DockerHostConnectException($"{server.Name}: {error.Message}", error);
        }
    }
}

/// <summary>
/// The engine's shell port over an SSH.NET session. A command's SSH failure leaves as the exceptions every caller of the
/// engine already handles: a command not finished in time as <see cref="TimeoutException"/>, any other as
/// <see cref="IOException"/> (the engine does not know <see cref="SshConnectException"/>).
/// </summary>
internal sealed class SshDockerShell(IRemoteShell shell) : IDockerShell
{
    public async Task<int> RunAsync(string command, string stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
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

    public async Task<IDockerStream> OpenStreamAsync(string command, CancellationToken ct) =>
        new SshDockerStream(await shell.OpenStreamAsync(command, ct));
}

/// <summary>An SSH byte stream as the engine's <see cref="IDockerStream"/>.</summary>
internal sealed class SshDockerStream(IRemoteStream stream) : IDockerStream
{
    public int? ExitStatus => stream.ExitStatus;

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct) => stream.WriteAsync(data, ct);

    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) => stream.ReadAsync(buffer, ct);

    public ValueTask DisposeAsync() => stream.DisposeAsync();
}
