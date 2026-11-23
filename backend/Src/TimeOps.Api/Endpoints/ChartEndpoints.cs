using Microsoft.AspNetCore.Mvc;
using TimeOps.Application.Features.Charts;
using TimeOps.Contracts.Charts;

namespace TimeOps.Api.Endpoints;

/// <summary>
/// The Charts page (docs/api/charts.md): public Helm repositories read by URL. Nothing is saved; the workspace only
/// scopes the "used by applications" suggestions.
/// </summary>
public sealed class ChartEndpoints : IEndpoint
{
    public const string Group = "/charts";
    public const string Tag = "Charts";
    public const string Root = "/";
    public const string Repositories = "/repositories";
    public const string ByName = "/{name}";
    /// <summary>Query parameters (bound by name).</summary>
    public const string RepoQuery = "repo";
    public const string VersionQuery = "version";
    public const string RefreshQuery = "refresh";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string ListRepositories = "GetChartRepositories";
        public const string List = "GetCharts";
        public const string Get = "GetChart";
    }

    public void Map(RouteGroupBuilder group)
    {
        var charts = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        charts.MapGet(Repositories, async (Guid workspaceId, HttpContext http, IChartService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListRepositoriesAsync(workspaceId, ct)))
            .WithName(Operations.ListRepositories)
            .Produces<ApiResponse<ChartRepositoriesResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        charts.MapGet(Root, async (Guid workspaceId, [FromQuery(Name = RepoQuery)] string? repo, [FromQuery(Name = RefreshQuery)] bool? refresh,
                    HttpContext http, IChartService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListChartsAsync(workspaceId, repo ?? string.Empty, refresh ?? false, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<ChartListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        charts.MapGet(ByName, async (Guid workspaceId, string name, [FromQuery(Name = RepoQuery)] string? repo, [FromQuery(Name = VersionQuery)] string? version,
                    HttpContext http, IChartService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetChartAsync(workspaceId, repo ?? string.Empty, name, version, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<ChartDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }
}
