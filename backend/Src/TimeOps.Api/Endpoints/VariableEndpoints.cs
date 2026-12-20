using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Variables;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Secrets;
using TimeOps.Contracts.Variables;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Workspace variables applications reference as <c>${{ vars.NAME }}</c>. Not secret: values are returned.</summary>
public sealed class VariableEndpoints : IEndpoint
{
    public const string Group = "/variables";
    public const string Tag = "Variables";
    public const string Root = "/";
    public const string ById = "/{variableId:guid}";
    public const string ApplySuffix = "/apply";
    public const string Apply = ById + ApplySuffix;
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetVariables";
        public const string Create = "CreateVariable";
        public const string Update = "UpdateVariable";
        public const string Delete = "DeleteVariable";
        public const string Apply = "ApplyVariable";
    }

    public void Map(RouteGroupBuilder group)
    {
        var variables = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        variables.MapGet(Root, async (Guid workspaceId, HttpContext http, IVariableService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<WorkspaceVariableResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        variables.MapPost(Root, async (Guid workspaceId, CreateVariableRequest request, ClaimsPrincipal user, HttpContext http, IVariableService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Variables.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<WorkspaceVariableResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        variables.MapPut(ById, async (Guid workspaceId, Guid variableId, UpdateVariableRequest request, ClaimsPrincipal user, HttpContext http,
                    IVariableService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, variableId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Variables.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<WorkspaceVariableResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        variables.MapDelete(ById, async (Guid workspaceId, Guid variableId, HttpContext http, IVariableService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, variableId, ct)))
            .RequirePermission(Permissions.Variables.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        variables.MapPost(Apply, async (Guid workspaceId, Guid variableId, ApplyVariableRequest request, ClaimsPrincipal user, HttpContext http,
                    IVariableService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ApplyAsync(workspaceId, variableId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Variables.Edit)
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.Apply)
            .Produces<ApiResponse<IReadOnlyList<SecretApplyResultResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
