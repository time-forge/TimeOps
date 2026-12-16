using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Settings;
using TimeOps.Contracts.Settings;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Settings sections of a workspace (spec 2026-12-08-settings-table-design): everyone reads, the workspace's admins change.</summary>
public sealed class WorkspaceSettingsEndpoints : IEndpoint
{
    public const string Group = "/settings";
    public const string Tag = "WorkspaceSettings";
    public const string Navigation = "/navigation";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string GetNavigation = "GetNavigationSettings";
        public const string UpdateNavigation = "UpdateNavigationSettings";
    }

    public void Map(RouteGroupBuilder group)
    {
        var settings = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        settings.MapGet(Navigation, async (Guid workspaceId, HttpContext http, IWorkspaceSettingsService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetNavigationAsync(workspaceId, ct)))
            .WithName(Operations.GetNavigation)
            .Produces<ApiResponse<NavigationSettingsResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        settings.MapPut(Navigation, async (Guid workspaceId, UpdateNavigationSettingsRequest request, ClaimsPrincipal user, HttpContext http,
                    IWorkspaceSettingsService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateNavigationAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Workspace.Edit)
            .WithName(Operations.UpdateNavigation)
            .Produces<ApiResponse<NavigationSettingsResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
