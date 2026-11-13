using TimeOps.Application.Features.Audit;
using TimeOps.Contracts.Audit;
using TimeOps.Contracts.Common;

namespace TimeOps.Api.Endpoints;

/// <summary>The workspace's audit trail (Audit log page), newest first with a keyset cursor.</summary>
public sealed class AuditEndpoints : IEndpoint
{
    public const string Group = "/audit-events";
    public const string Tag = "Audit";
    public const string Root = "/";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "GetAuditEvents";
    }

    public void Map(RouteGroupBuilder group)
    {
        var audit = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        // Query bound one by one (not [AsParameters]) so the names stay camelCase in OpenAPI.
        audit.MapGet(Root, async (Guid workspaceId, DateTime? from, DateTime? to, string? category, Guid? clusterId, string? search,
                    string? cursor, int? pageSize, HttpContext http, IAuditLogService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new AuditEventListRequest(from, to, category, clusterId, search, cursor, pageSize), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<AuditEventPageResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
