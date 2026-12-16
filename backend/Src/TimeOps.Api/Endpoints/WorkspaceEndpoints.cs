using TimeOps.Api.Configs;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Workspaces;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Minimal API: bind → call the service → map the result. No logic here.</summary>
public sealed class WorkspaceEndpoints : IEndpoint
{
    public const string Group = "/workspaces";
    public const string Tag = "Workspaces";
    public const string Root = "/";
    public const string ById = "/{workspaceId:guid}";

    /// <summary>OpenAPI operationIds: part of the contract (the frontend's generated types use them).</summary>
    public static class Operations
    {
        public const string List = "GetWorkspaces";
        public const string Get = "GetWorkspaceById";
        public const string Create = "CreateWorkspace";
        public const string Update = "UpdateWorkspace";
        public const string Delete = "DeleteWorkspace";
    }

    public void Map(RouteGroupBuilder group)
    {
        var workspaces = group.MapGroup(Group).WithTags(Tag);

        workspaces.MapGet(Root, async (HttpContext http, IWorkspaceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<WorkspaceResponse>>>();

        workspaces.MapGet(ById, async (Guid workspaceId, HttpContext http, IWorkspaceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<WorkspaceResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        workspaces.MapPost(Root, async (CreateWorkspaceRequest request, HttpContext http, IWorkspaceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(request, ct)))
            .RequireAuthorization(Policies.SystemAdmin)
            .WithName(Operations.Create)
            .Produces<ApiResponse<WorkspaceResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        workspaces.MapPut(ById, async (Guid workspaceId, UpdateWorkspaceRequest request, HttpContext http, IWorkspaceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Workspace.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<WorkspaceResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        workspaces.MapDelete(ById, async (Guid workspaceId, HttpContext http, IWorkspaceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, ct)))
            .RequireAuthorization(Policies.SystemAdmin)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
