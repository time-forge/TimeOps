using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Applications (the usual GitOps term): a chart or YAML installed into one namespace of one cluster.</summary>
public sealed class AppEndpoints : IEndpoint
{
    public const string Group = "/applications";
    public const string Tag = "Applications";
    public const string Root = "/";
    public const string ById = "/{appId:guid}";
    public const string Resources = ById + "/resources";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetApplications";
        public const string Get = "GetApplicationById";
        public const string Create = "CreateApplication";
        public const string Update = "UpdateApplication";
        public const string Delete = "DeleteApplication";
        public const string GetResources = "GetApplicationResources";
    }

    public void Map(RouteGroupBuilder group)
    {
        var apps = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        // Query bound one by one (not [AsParameters]) so the names stay camelCase in OpenAPI.
        apps.MapGet(Root, async (Guid workspaceId, int? page, int? pageSize, Guid? clusterId, string? search, string? sortBy, bool? sortDesc,
                    Guid? environmentId, HttpContext http, IAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new AppListRequest(page, pageSize, clusterId, search, sortBy, sortDesc, environmentId), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<PagedResponse<AppSummaryResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        apps.MapGet(ById, async (Guid workspaceId, Guid appId, HttpContext http, IAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, appId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<AppResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        apps.MapPost(Root, async (Guid workspaceId, CreateAppRequest request, ClaimsPrincipal user, HttpContext http, IAppService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Apps.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<AppResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        apps.MapPut(ById, async (Guid workspaceId, Guid appId, UpdateAppRequest request, ClaimsPrincipal user, HttpContext http,
                    IAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, appId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Apps.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<AppResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        apps.MapDelete(ById, async (Guid workspaceId, Guid appId, bool? forget, HttpContext http, IAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, appId, forget ?? false, ct)))
            .RequirePermission(Permissions.Apps.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        // The live tree (inventory + children, health per object); read on every call, polled by the page.
        apps.MapGet(Resources, async (Guid workspaceId, Guid appId, HttpContext http, IAppResourceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetTreeAsync(workspaceId, appId, ct)))
            .WithName(Operations.GetResources)
            .Produces<ApiResponse<AppResourceTreeResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }
}
