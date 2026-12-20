using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.VariableGroups;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Variable groups: named sets of workspace secrets that applications attach in order.</summary>
public sealed class VariableGroupEndpoints : IEndpoint
{
    public const string Group = "/variable-groups";
    public const string Tag = "Variable groups";
    public const string Root = "/";
    public const string ById = "/{groupId:guid}";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetVariableGroups";
        public const string Create = "CreateVariableGroup";
        public const string Update = "UpdateVariableGroup";
        public const string Delete = "DeleteVariableGroup";
    }

    public void Map(RouteGroupBuilder group)
    {
        var groups = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        groups.MapGet(Root, async (Guid workspaceId, HttpContext http, IVariableGroupService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<VariableGroupResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        groups.MapPost(Root, async (Guid workspaceId, CreateVariableGroupRequest request, ClaimsPrincipal user, HttpContext http,
                    IVariableGroupService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Secrets.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<VariableGroupResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        groups.MapPut(ById, async (Guid workspaceId, Guid groupId, UpdateVariableGroupRequest request, ClaimsPrincipal user, HttpContext http,
                    IVariableGroupService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, groupId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Secrets.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<VariableGroupResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        groups.MapDelete(ById, async (Guid workspaceId, Guid groupId, HttpContext http, IVariableGroupService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, groupId, ct)))
            .RequirePermission(Permissions.Secrets.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
