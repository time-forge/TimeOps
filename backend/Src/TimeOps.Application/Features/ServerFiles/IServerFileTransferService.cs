using FluentResults;
using TimeOps.Contracts.ServerFiles;

namespace TimeOps.Application.Features.ServerFiles;

/// <summary>Uploads and downloads. Each has an SSH connection of its own, so a large file never slows browsing down.</summary>
public interface IServerFileTransferService
{
    /// <summary>Opens a file. The caller copies the content and disposes it, which ends the connection.</summary>
    Task<Result<ServerFileDownload>> DownloadAsync(Guid workspaceId, Guid serverId, string path, CancellationToken ct);

    /// <param name="length">The content's length when known; refused up front when too large.</param>
    Task<Result<UploadServerFileResponse>> UploadAsync(Guid workspaceId, Guid serverId, UploadServerFileRequest request, Stream content,
        long? length, CancellationToken ct);
}

/// <param name="Length">Exactly how many bytes <paramref name="Content"/> gives; null when the server does not know (<c>/proc</c>).</param>
public sealed record ServerFileDownload(string Name, long? Length, Stream Content);
