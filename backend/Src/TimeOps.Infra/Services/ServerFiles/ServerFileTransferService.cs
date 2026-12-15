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
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.ServerFiles;

public sealed class ServerFileTransferService(
    IServerRepository servers,
    ServerSftp sftp,
    IServerFileSessions sessions,
    ISettingsService settings,
    IAuditService audit,
    IValidator<ServerFilePathQuery> pathValidator,
    IValidator<UploadServerFileRequest> uploadValidator) : IServerFileTransferService
{
    public async Task<Result<ServerFileDownload>> DownloadAsync(Guid workspaceId, Guid serverId, string path, CancellationToken ct)
    {
        var validation = await pathValidator.ValidateAsync(new ServerFilePathQuery(path), ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);

        path = ServerFilePaths.Normalize(path);
        var transfer = sessions.TryBeginTransfer(settings.GetServerFiles().MaxTransfers);
        if (transfer is null) return ServerFileErrors.TransferLimit;
        IAsyncDisposable? session = null;
        var handedOver = false;
        try
        {
            return await ServerSftp.RunAsync<ServerFileDownload>(server, path, async () =>
            {
                var connected = await sftp.ConnectAsync(server, ct);
                session = connected;
                var file = await connected.OpenReadAsync(path, ct);
                // Files of /proc and /sys say 0 bytes and still have content.
                long? length = file.Size > 0 ? file.Size : null;
                // Before any content leaves: the file may hold secrets.
                await audit.RecordAsync(ServerFileAudit.Downloaded(server, path, length), ct);
                handedOver = true;
                return new ServerFileDownload(file.Name, length, new DownloadStream(file.Content, length, connected, transfer));
            });
        }
        finally
        {
            if (!handedOver)
            {
                if (session is not null) await session.DisposeAsync();
                transfer.Dispose();
            }
        }
    }

    public async Task<Result<UploadServerFileResponse>> UploadAsync(Guid workspaceId, Guid serverId, UploadServerFileRequest request,
        Stream content, long? length, CancellationToken ct)
    {
        var validation = await uploadValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var limits = settings.GetServerFiles();
        if (length > limits.MaxUploadBytes) return ServerFileErrors.TooLarge(limits.MaxUploadBytes);
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);

        using var transfer = sessions.TryBeginTransfer(limits.MaxTransfers);
        if (transfer is null) return ServerFileErrors.TransferLimit;
        var directory = ServerFilePaths.Normalize(request.Directory);
        var path = ServerFilePaths.Join(directory, request.Name);
        var uploaded = await ServerSftp.RunAsync<UploadServerFileResponse>(server, path, async () =>
        {
            await using var session = await sftp.ConnectAsync(server, ct);
            return new UploadServerFileResponse(await session.UploadAsync(directory, request.Name, content, request.Overwrite, ct));
        });
        if (uploaded.IsSuccess)
            await audit.RecordAsync(ServerFileAudit.Uploaded(server, path, length, uploaded.Value.Replaced), CancellationToken.None);
        return uploaded;
    }
}
