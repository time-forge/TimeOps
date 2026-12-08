using TimeOps.Application.Features.Overview;
using TimeOps.Contracts.Overview;

namespace TimeOps.Api.Endpoints;

/// <summary>The Overview page in one call (spec 2026-12-08-overview-by-runtime-design).</summary>
public sealed class OverviewEndpoints : IEndpoint
{
    public const string Group = "/overview";
    public const string Tag = "Overview";
    public const string Root = "/";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string Get = "GetOverview";
    }

    public void Map(RouteGroupBuilder group) =>
        group.MapGroup(WorkspaceGroup + Group).WithTags(Tag)
            .MapGet(Root, async (Guid workspaceId, HttpContext http, IOverviewService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<OverviewResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
}
