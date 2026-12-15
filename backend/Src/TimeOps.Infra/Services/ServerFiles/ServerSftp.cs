using FluentResults;
using Microsoft.Extensions.Options;
using TimeOps.Application.Features.ServerFiles;
using TimeOps.Application.Features.Servers;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Servers;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.ServerFiles;

/// <summary>
/// What the file services share: opening an SFTP session to a saved server (its credential, its pinned host key) and
/// turning engine failures into errors. Not a use case: registered explicitly in <c>InfraSetup</c>.
/// </summary>
public sealed class ServerSftp(ISftpConnector connector, ServerSsh ssh, ICredentialRepository credentials, IOptions<MonitoringOptions> options)
{
    public async Task<Credential> CredentialAsync(Server server, CancellationToken ct) =>
        (await credentials.FindAsync(server.WorkspaceId, server.CredentialId, ct))!;

    public async Task<ISftpSession> ConnectAsync(Server server, CancellationToken ct) =>
        await ConnectAsync(server, await CredentialAsync(server, ct), ct);

    public Task<ISftpSession> ConnectAsync(Server server, Credential credential, CancellationToken ct) =>
        connector.ConnectAsync(new SshTarget(server.Host, server.Port, server.Username, ssh.Decrypt(credential)),
            server.HostKeyFingerprint, options.Value.ConnectTimeout, options.Value.CommandTimeout, ct);

    /// <summary>Runs <paramref name="operation"/>; <paramref name="path"/> is what the errors name.</summary>
    public static async Task<Result<T>> RunAsync<T>(Server server, string path, Func<Task<Result<T>>> operation)
    {
        try
        {
            return await operation();
        }
        catch (SftpOperationException error)
        {
            return ServerFileErrors.From(error, path, server.Username);
        }
        catch (SshConnectException error)
        {
            return error.Failure == SshFailure.HostKeyMismatch
                ? ServerErrors.HostKeyMismatch(error.PresentedHostKey!.Fingerprint)
                : ServerErrors.ConnectionFailed(error.Message);
        }
    }
}
