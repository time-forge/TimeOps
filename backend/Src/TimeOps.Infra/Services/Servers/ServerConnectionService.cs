using System.Globalization;
using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Credentials;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Services;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Servers;

/// <summary>"Test connection": accepts any host key and reports it for the user to trust. Saves nothing.</summary>
public sealed class ServerConnectionService(
    IServerRepository servers,
    ICredentialRepository credentials,
    IWorkspaceKeyService workspaceKeys,
    ServerSsh ssh,
    IAuditService audit,
    TimeProvider time,
    IValidator<TestConnectionRequest> validator) : IServerConnectionService
{
    private const string HostKeyChangedMessage =
        "The server presented a different host key than the trusted one. Only trust it if you know why it changed.";
    private const string StoredCredentialKeyChangedMessage =
        "The server presented a different host key than the trusted one, so the saved credential was not sent. Enter the credential again to review and trust the new key.";
    private const string HostPortFormat = "{0}:{1}";
    private const string UnsupportedOsMessage = "TimeOps manages Linux servers; this machine reports '{0}'.";

    public async Task<Result<TestConnectionResponse>> TestAsync(Guid workspaceId, TestConnectionRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var host = request.Host.Trim();
        var existing = request.ServerId is { } serverId ? await servers.FindAsync(workspaceId, serverId, ct) : null;
        if (request.ServerId is { } id && existing is null) return ServerErrors.NotFound(id);
        var sameMachine = existing is not null && existing.Host == host && existing.Port == request.Port;

        SshAuth auth;
        string? expectedFingerprint = null;
        if (request.Auth is null)
        {
            // A stored secret only goes to the machine it was saved for, and only after it proved the pinned key.
            if (!sameMachine) return ServerErrors.CredentialNeeded;
            auth = ssh.Decrypt((await credentials.FindAsync(workspaceId, existing!.CredentialId, ct))!);
            expectedFingerprint = existing.HostKeyFingerprint;
        }
        else if (request.Auth is SavedCredentialServerAuth pick)
        {
            var credential = await credentials.FindAsync(workspaceId, pick.CredentialId, ct);
            if (credential is null || (credential.IsPrivate && !credential.IsWorkspaceKey)) return CredentialErrors.NotFound(pick.CredentialId);
            if (!CredentialConsumers.Allows(CredentialConsumers.ServerKinds, credential))
                return CredentialConsumers.NotSupported(credential, CredentialConsumers.Server, CredentialConsumers.ServerKinds);
            auth = ssh.Decrypt(credential);
            // The host is the caller's: the trace says where this library credential was offered.
            await audit.RecordAsync(CredentialAudit.Used(credential, CredentialAudit.Purposes.ServerTest,
                string.Format(CultureInfo.InvariantCulture, HostPortFormat, host, request.Port)), ct);
        }
        else if (request.Auth is WorkspaceKeyServerAuth)
        {
            auth = ssh.Decrypt(await workspaceKeys.GetOrAddCredentialAsync(workspaceId, ct));
            await credentials.SaveChangesAsync(ct); // keep a key created by this first test
        }
        else
        {
            if (request.Auth is SshKeyServerAuth key)
            {
                try
                {
                    SshKeyInspector.Inspect(key.PrivateKey, string.IsNullOrEmpty(key.Passphrase) ? null : key.Passphrase);
                }
                catch (SshConnectException error)
                {
                    return ServerErrors.InvalidKey(error.Message);
                }
            }
            auth = ServerSsh.ToSshAuth(request.Auth);
        }

        try
        {
            var probe = await ssh.ProbeAsync(new SshTarget(host, request.Port, request.Username.Trim(), auth), expectedFingerprint,
                facts: true, metrics: false, ct);
            var hostKey = new HostKeyResponse(probe.HostKey.Algorithm, probe.HostKey.Fingerprint);
            if (!probe.Facts!.IsLinux)
                return Failure(ConnectionFailure.UnsupportedOs,
                    string.Format(CultureInfo.InvariantCulture, UnsupportedOsMessage, probe.Facts.Os), hostKey);

            var keyChanged = sameMachine && existing!.HostKeyFingerprint != probe.HostKey.Fingerprint;
            var facts = ServerSsh.ToDomain(probe.Facts).ToResponse(time.GetUtcNow().UtcDateTime);
            return new TestConnectionResponse(true, null, keyChanged ? HostKeyChangedMessage : null, hostKey, facts, probe.LatencyMs, keyChanged);
        }
        catch (SshConnectException error)
        {
            var hostKey = error.PresentedHostKey is { } k ? new HostKeyResponse(k.Algorithm, k.Fingerprint) : null;
            return Failure(error.Failure switch
            {
                SshFailure.HostKeyMismatch => ConnectionFailure.HostKeyChanged,
                SshFailure.Timeout => ConnectionFailure.Timeout,
                SshFailure.AuthFailed => ConnectionFailure.AuthFailed,
                _ => ConnectionFailure.Unreachable,
            }, error.Failure == SshFailure.HostKeyMismatch ? StoredCredentialKeyChangedMessage : error.Message, hostKey);
        }
        catch (FormatException error)
        {
            return Failure(ConnectionFailure.Unreachable, ServerStatusReasons.MetricsUnreadable(error.Message), null);
        }
    }

    private static TestConnectionResponse Failure(ConnectionFailure failure, string message, HostKeyResponse? hostKey) =>
        new(false, failure, message, hostKey, null, null, false);
}
