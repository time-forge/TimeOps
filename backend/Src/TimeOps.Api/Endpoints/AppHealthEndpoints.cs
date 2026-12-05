using TimeOps.Application.Features.Health;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Health;

namespace TimeOps.Api.Endpoints;

/// <summary>The stored health of the workspace's applications, any kind (spec 2026-12-05-app-health-monitoring-design).</summary>
public sealed class AppHealthEndpoints : IEndpoint
{
    public const string Group = "/app-health";
    public const string Tag = "AppHealth";
    public const string Root = "/";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "GetAppHealth";
    }

    public void Map(RouteGroupBuilder group)
    {
        group.MapGroup(WorkspaceGroup + Group).WithTags(Tag)
            .MapGet(Root, async (Guid workspaceId, string? kind, Guid[]? appIds, HttpContext http, IAppHealthService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, new AppHealthListRequest(kind, appIds), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<AppHealthResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
