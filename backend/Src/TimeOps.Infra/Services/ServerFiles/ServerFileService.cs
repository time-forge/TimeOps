using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ServerFiles;
using TimeOps.Application.Features.ServerFiles.Validators;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Settings;
using TimeOps.Application.Services;
using TimeOps.Contracts.ServerFiles;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.ServerFiles;

public sealed class ServerFileService(
    IServerRepository servers,
    ServerSftp sftp,
    IServerFileSessions sessions,
    ISettingsService settings,
    ICurrentActor actor,
    IAuditService audit,
    IValidator<ServerFilePathQuery> pathValidator,
    IValidator<CreateServerDirectoryRequest> createValidator,
    IValidator<RenameServerFileRequest> renameValidator,
    IValidator<DeleteServerFileRequest> deleteValidator) : IServerFileService
{
    public async Task<Result<ServerDirectoryResponse>> ListAsync(Guid workspaceId, Guid serverId, string? path, CancellationToken ct)
    {
        if (path is not null)
        {
            var validation = await pathValidator.ValidateAsync(new ServerFilePathQuery(path), ct);
            if (!validation.IsValid) return AppError.Validation(validation);
            path = ServerFilePaths.Normalize(path);
        }
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);

        var limits = settings.GetServerFiles();
        return await UseAsync<ServerDirectoryResponse>(server, path ?? ServerFilePaths.Root, async session =>
            (await session.ListAsync(path ?? session.HomeDirectory, limits.MaxEntries, ct)).ToResponse(session.HomeDirectory, limits.MaxUploadBytes), ct);
    }

    public async Task<Result> CreateDirectoryAsync(Guid workspaceId, Guid serverId, CreateServerDirectoryRequest request, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);

        var path = ServerFilePaths.Normalize(request.Path);
        var created = await UseAsync(server, path, session => Done(session.CreateDirectoryAsync(path, ct)), ct);
        if (created.IsFailed) return created.ToResult();
        await audit.RecordAsync(ServerFileAudit.DirectoryCreated(server, path), CancellationToken.None);
        return Result.Ok();
    }

    public async Task<Result> RenameAsync(Guid workspaceId, Guid serverId, RenameServerFileRequest request, CancellationToken ct)
    {
        var validation = await renameValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);

        var path = ServerFilePaths.Normalize(request.Path);
        if (path == ServerFilePaths.Root) return ServerFileErrors.Protected(path);
        var renamed = await UseAsync(server, path, async session =>
        {
            try
            {
                await session.RenameAsync(path, request.NewName, ct);
                return Result.Ok(true);
            }
            catch (SftpOperationException error) when (error.Failure == SftpFailure.AlreadyExists)
            {
                // The name in the way, not the entry that was to be renamed.
                return ServerFileErrors.Exists(ServerFilePaths.Join(ServerFilePaths.ParentOf(path), request.NewName));
            }
        }, ct);
        if (renamed.IsFailed) return renamed.ToResult();
        await audit.RecordAsync(ServerFileAudit.Renamed(server, path, request.NewName), CancellationToken.None);
        return Result.Ok();
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid serverId, DeleteServerFileRequest request, CancellationToken ct)
    {
        var validation = await deleteValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);

        var path = ServerFilePaths.Normalize(request.Path);
        if (path == ServerFilePaths.Root) return ServerFileErrors.Protected(path);
        var started = false;
        var finished = false;
        try
        {
            var deleted = await UseAsync(server, path, session =>
            {
                if (path == ServerFilePaths.Normalize(session.HomeDirectory))
                    return Task.FromResult<Result<bool>>(ServerFileErrors.Protected(path));
                started = true;
                return Done(session.DeleteAsync(path, request.Recursive, ct));
            }, ct);
            finished = deleted.IsSuccess;
            return deleted.ToResult();
        }
        finally
        {
            // A recursive delete that stopped on the way (denied, connection lost, browser gone) already deleted files.
            if (finished || (started && request.Recursive))
                await audit.RecordAsync(ServerFileAudit.Deleted(server, path, request.Recursive,
                    finished ? AuditOutcome.Succeeded : AuditOutcome.Failed), CancellationToken.None);
        }
    }

    public async Task<Result> CheckDownloadAsync(Guid workspaceId, Guid serverId, string path, CancellationToken ct)
    {
        var validation = await pathValidator.ValidateAsync(new ServerFilePathQuery(path), ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);

        path = ServerFilePaths.Normalize(path);
        var opened = await UseAsync(server, path, async session =>
        {
            var file = await session.OpenReadAsync(path, ct);
            await file.Content.DisposeAsync();
            return Result.Ok(true);
        }, ct);
        return opened.ToResult();
    }

    private static async Task<Result<bool>> Done(Task work)
    {
        await work;
        return true;
    }

    /// <summary>Runs an operation on this user's session to the server, opening one when there is none.</summary>
    private Task<Result<T>> UseAsync<T>(Server server, string path, Func<ISftpSession, Task<Result<T>>> operation, CancellationToken ct) =>
        ServerSftp.RunAsync(server, path, async () =>
        {
            var credential = await sftp.CredentialAsync(server, ct);
            var key = new ServerFileSessionKey(actor.UserId ?? Guid.Empty, server.Id, server.ConnectionVersion, credential.UpdatedAt);
            await using var lease = sessions.Find(key)
                                    ?? await sessions.AddAsync(key, await sftp.ConnectAsync(server, credential, ct), settings.GetServerFiles().MaxSessions);
            if (lease is null) return ServerFileErrors.SessionLimit;
            try
            {
                return await operation(lease.Session);
            }
            catch (SshConnectException)
            {
                lease.Discard(); // a half-dead connection still looks connected: the next request opens a new one
                throw;
            }
        });
}
