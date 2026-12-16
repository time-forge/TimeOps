using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Contracts.DomainNames;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Base domains of the workspace (spec 2026-12-07-base-domains-design): the Domains page's second tab.</summary>
public sealed class BaseDomainEndpoints : IEndpoint
{
    public const string Group = "/base-domains";
    public const string Tag = "BaseDomains";
    public const string Root = "/";
    public const string ById = "/{baseDomainId:guid}";
    public const string Check = ById + "/check";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "ListBaseDomains";
        public const string Create = "CreateBaseDomain";
        public const string Update = "UpdateBaseDomain";
        public const string Delete = "DeleteBaseDomain";
        public const string Check = "CheckBaseDomain";
    }

    public void Map(RouteGroupBuilder group)
    {
        var baseDomains = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        baseDomains.MapGet(Root, async (Guid workspaceId, Guid? dockerHostId, HttpContext http, IBaseDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, dockerHostId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<BaseDomainListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        baseDomains.MapPost(Root, async (Guid workspaceId, CreateBaseDomainRequest request, ClaimsPrincipal user, HttpContext http,
                    IBaseDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<BaseDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        baseDomains.MapPut(ById, async (Guid workspaceId, Guid baseDomainId, UpdateBaseDomainRequest request, ClaimsPrincipal user,
                    HttpContext http, IBaseDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, baseDomainId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<BaseDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        baseDomains.MapDelete(ById, async (Guid workspaceId, Guid baseDomainId, ClaimsPrincipal user, HttpContext http,
                    IBaseDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, baseDomainId, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        baseDomains.MapPost(Check, async (Guid workspaceId, Guid baseDomainId, HttpContext http, IBaseDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CheckAsync(workspaceId, baseDomainId, ct)))
            .RequirePermission(Permissions.Domains.Edit)
            .WithName(Operations.Check)
            .Produces<ApiResponse<BaseDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
