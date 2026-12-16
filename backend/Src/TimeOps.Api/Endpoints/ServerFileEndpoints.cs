using Microsoft.AspNetCore.Http.Features;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.ServerFiles;
using TimeOps.Application.Features.Settings;
using TimeOps.Contracts.ServerFiles;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Files of a server over SFTP. File contents are streamed, never held in memory.</summary>
public sealed class ServerFileEndpoints : IEndpoint
{
    public const string Group = "/files";
    public const string Tag = "Server files";
    public const string Root = "/";
    public const string Directories = "/directories";
    public const string Rename = "/rename";
    public const string Delete = "/delete";
    public const string Content = "/content";
    public const string CheckDownload = "/content/check";
    private const string ServerGroup =
        WorkspaceEndpoints.Group + WorkspaceEndpoints.ById + ServerEndpoints.Group + ServerEndpoints.ById;

    private const string BinaryContent = "application/octet-stream";

    public static class Operations
    {
        public const string List = "GetServerFiles";
        public const string CreateDirectory = "CreateServerDirectory";
        public const string Rename = "RenameServerFile";
        public const string Delete = "DeleteServerFile";
        public const string CheckDownload = "CheckServerFileDownload";
        public const string Download = "DownloadServerFile";
        public const string Upload = "UploadServerFile";
    }

    public void Map(RouteGroupBuilder group)
    {
        var files = group.MapGroup(ServerGroup + Group).WithTags(Tag).RequirePermission(Permissions.Files.Use);

        files.MapGet(Root, async (Guid workspaceId, Guid serverId, string? path, HttpContext http, IServerFileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, serverId, path, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<ServerDirectoryResponse>>()
            .ProducesFileErrors();

        files.MapPost(Directories, async (Guid workspaceId, Guid serverId, CreateServerDirectoryRequest request, HttpContext http, IServerFileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateDirectoryAsync(workspaceId, serverId, request, ct)))
            .WithName(Operations.CreateDirectory)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesFileErrors();

        files.MapPost(Rename, async (Guid workspaceId, Guid serverId, RenameServerFileRequest request, HttpContext http, IServerFileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.RenameAsync(workspaceId, serverId, request, ct)))
            .WithName(Operations.Rename)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesFileErrors();

        // POST, not DELETE with a body: some proxies and clients drop DELETE bodies.
        files.MapPost(Delete, async (Guid workspaceId, Guid serverId, DeleteServerFileRequest request, HttpContext http, IServerFileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, serverId, request, ct)))
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesFileErrors();

        files.MapGet(CheckDownload, async (Guid workspaceId, Guid serverId, string path, HttpContext http, IServerFileService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CheckDownloadAsync(workspaceId, serverId, path, ct)))
            .WithName(Operations.CheckDownload)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesFileErrors();

        files.MapGet(Content, async (Guid workspaceId, Guid serverId, string path, HttpContext http, IServerFileTransferService service, CancellationToken ct) =>
            {
                var result = await service.DownloadAsync(workspaceId, serverId, path, ct);
                if (result.IsFailed) return ApiResults.FromResult(http, result);
                // Always an attachment of unknown type: a server's HTML or SVG must never render on TimeOps' origin.
                http.Response.ContentLength = result.Value.Length;
                return Results.Stream(result.Value.Content, BinaryContent, result.Value.Name);
            })
            .WithName(Operations.Download)
            .Produces(StatusCodes.Status200OK, contentType: BinaryContent)
            .ProducesFileErrors();

        files.MapPut(Content, async (Guid workspaceId, Guid serverId, string directory, string name, bool? overwrite, HttpContext http,
                IServerFileTransferService service, ISettingsService settings, CancellationToken ct) =>
            {
                // Kestrel's default (30 MB) is for JSON bodies; this one counts the bytes of an upload without a length too.
                if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                    limit.MaxRequestBodySize = settings.GetServerFiles().MaxUploadBytes;
                return ApiResults.FromResult(http, await service.UploadAsync(workspaceId, serverId,
                    new UploadServerFileRequest(directory, name, overwrite ?? false), http.Request.Body, http.Request.ContentLength, ct));
            })
            .WithName(Operations.Upload)
            .Accepts<Stream>(BinaryContent)
            .Produces<ApiResponse<UploadServerFileResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status413PayloadTooLarge)
            .ProducesFileErrors();
    }
}

file static class ServerFileEndpointErrors
{
    /// <summary>Every file endpoint can fail the same ways: the path, the rights, the state on disk, the connection.</summary>
    public static RouteHandlerBuilder ProducesFileErrors(this RouteHandlerBuilder endpoint) => endpoint
        .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
        .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
        .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
        .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
        .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
}
