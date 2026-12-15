using FluentResults;
using TimeOps.Contracts.ServerFiles;

namespace TimeOps.Application.Features.ServerFiles;

/// <summary>
/// The files of a server over SFTP, with the rights of the server's login user (no sudo). Browsing reuses one session per
/// user and server; a user never gets another one's session.
/// </summary>
public interface IServerFileService
{
    /// <param name="path">Absolute; null = the login user's home.</param>
    Task<Result<ServerDirectoryResponse>> ListAsync(Guid workspaceId, Guid serverId, string? path, CancellationToken ct);

    Task<Result> CreateDirectoryAsync(Guid workspaceId, Guid serverId, CreateServerDirectoryRequest request, CancellationToken ct);

    Task<Result> RenameAsync(Guid workspaceId, Guid serverId, RenameServerFileRequest request, CancellationToken ct);

    Task<Result> DeleteAsync(Guid workspaceId, Guid serverId, DeleteServerFileRequest request, CancellationToken ct);

    /// <summary>Whether the file can be downloaded (it is opened, not read): a browser download cannot show an error itself.</summary>
    Task<Result> CheckDownloadAsync(Guid workspaceId, Guid serverId, string path, CancellationToken ct);
}
