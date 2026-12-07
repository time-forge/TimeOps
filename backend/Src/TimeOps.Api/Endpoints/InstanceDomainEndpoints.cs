using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;

namespace TimeOps.Api.Endpoints;

/// <summary>Settings → Instance domain: a domain for TimeOps itself (spec 2026-12-07-instance-domain-design). System admins only.</summary>
public sealed class InstanceDomainEndpoints : IEndpoint
{
    public const string Group = "/instance-domain";
    public const string Tag = "InstanceDomain";
    public const string Root = "/";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string Get = "GetInstanceDomain";
        public const string Set = "SetInstanceDomain";
        public const string Delete = "DeleteInstanceDomain";
    }

    public void Map(RouteGroupBuilder group)
    {
        var instance = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag).RequireAuthorization(Policies.SystemAdmin);

        instance.MapGet(Root, async (Guid workspaceId, HttpContext http, IInstanceDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<InstanceDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        instance.MapPut(Root, async (Guid workspaceId, SetInstanceDomainRequest request, ClaimsPrincipal user, HttpContext http,
                    IInstanceDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.SetAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .WithName(Operations.Set)
            .Produces<ApiResponse<InstanceDomainResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        instance.MapDelete(Root, async (Guid workspaceId, HttpContext http, IInstanceDomainService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, ct)))
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
