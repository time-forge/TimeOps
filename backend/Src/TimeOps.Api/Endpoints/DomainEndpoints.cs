using TimeOps.Application.Features.DomainNames;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.DomainNames;

namespace TimeOps.Api.Endpoints;

/// <summary>The workspace's domains (every runtime), read-only: changes go through the application's Domains tab.</summary>
public sealed class DomainEndpoints : IEndpoint
{
    public const string Group = "/domains";
    public const string Tag = "Domains";
    public const string Root = "/";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "ListDomains";
    }

    public void Map(RouteGroupBuilder group)
    {
        var domains = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        // Query bound one by one (not [AsParameters]) so the names stay camelCase in OpenAPI.
        domains.MapGet(Root, async (Guid workspaceId, int? page, int? pageSize, string? search, string? certStatus, int? expiringWithinDays,
                    string? sortBy, bool? sortDesc, bool? renewalOverdue, HttpContext http, IDomainListService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new DomainListRequest(page, pageSize, search, certStatus, expiringWithinDays, sortBy, sortDesc, renewalOverdue), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<PagedResponse<DomainListItemResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
