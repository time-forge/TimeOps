using TimeOps.Api.Configs;
using TimeOps.Application.Features.Servers;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Servers of a workspace. Bind → service → envelope; SSH happens in the services.</summary>
public sealed class ServerEndpoints : IEndpoint
{
    public const string Group = "/servers";
    public const string Tag = "Servers";
    public const string Root = "/";
    public const string ById = "/{serverId:guid}";
    public const string TestConnection = "/test-connection";
    public const string SshKey = "/ssh-key";
    public const string DeleteMany = "/delete";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "GetServers";
        public const string Get = "GetServerById";
        public const string Create = "CreateServer";
        public const string Update = "UpdateServer";
        public const string Delete = "DeleteServer";
        public const string DeleteMany = "DeleteServers";
        public const string Test = "TestServerConnection";
        public const string GetSshKey = "GetWorkspaceSshKey";
    }

    public void Map(RouteGroupBuilder group)
    {
        var servers = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        // Query bound one by one (not [AsParameters]) so the names stay camelCase in OpenAPI.
        servers.MapGet(Root, async (Guid workspaceId, int? page, int? pageSize, string? status, string? search, string? sortBy,
                    bool? sortDesc, HttpContext http, IServerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new ServerListRequest(page, pageSize, status, search, sortBy, sortDesc), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<PagedResponse<ServerSummaryResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        servers.MapGet(SshKey, async (Guid workspaceId, HttpContext http, IWorkspaceKeyService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, ct)))
            .WithName(Operations.GetSshKey)
            .Produces<ApiResponse<WorkspaceSshKeyResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        servers.MapGet(ById, async (Guid workspaceId, Guid serverId, HttpContext http, IServerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, serverId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<ServerDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        servers.MapPost(TestConnection, async (Guid workspaceId, TestConnectionRequest request, HttpContext http, IServerConnectionService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.TestAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Test)
            .Produces<ApiResponse<TestConnectionResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        servers.MapPost(Root, async (Guid workspaceId, CreateServerRequest request, HttpContext http, IServerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<ServerDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        servers.MapPut(ById, async (Guid workspaceId, Guid serverId, UpdateServerRequest request, HttpContext http, IServerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, serverId, request, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<ServerDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        servers.MapDelete(ById, async (Guid workspaceId, Guid serverId, HttpContext http, IServerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, serverId, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        // POST, not DELETE with a body: some proxies and clients drop DELETE bodies.
        servers.MapPost(DeleteMany, async (Guid workspaceId, DeleteServersRequest request, HttpContext http, IServerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteManyAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.DeleteMany)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
