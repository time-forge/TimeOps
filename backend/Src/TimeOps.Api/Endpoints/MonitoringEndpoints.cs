using TimeOps.Application.Features.Monitoring;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Monitoring;

namespace TimeOps.Api.Endpoints;

/// <summary>The Monitoring page: servers, clusters and applications now, and what needs attention.</summary>
public sealed class MonitoringEndpoints : IEndpoint
{
    public const string Group = "/monitoring";
    public const string Tag = "Monitoring";
    public const string Overview = "/overview";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string Overview = "GetMonitoringOverview";
    }

    public void Map(RouteGroupBuilder group)
    {
        var monitoring = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        monitoring.MapGet(Overview, async (Guid workspaceId, HttpContext http, IMonitoringService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetOverviewAsync(workspaceId, ct)))
            .WithName(Operations.Overview)
            .Produces<ApiResponse<MonitoringOverviewResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);
    }
}
