using FluentResults;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Health;
using TimeOps.Contracts.Apps;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.ClusterResources;
using TimeOps.Kubernetes.Tree;

namespace TimeOps.Infra.Services.Apps;

public sealed class AppResourceService(IAppRepository apps, IClusterRepository clusters, IClusterConnector connector, IAppHealthService health)
    : IAppResourceService
{
    /// <summary>Recording must not fail a check whose tree is already built (a page that left, the worker's timeout).</summary>
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(10);

    public async Task<Result<AppResourceTreeResponse>> GetTreeAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null)
        {
            await health.RemoveAsync(workspaceId, AppHealthKind.ClusterApplication, appId, ct); // deleted: nothing left to watch
            return AppErrors.NotFound(appId);
        }
        var inventory = AppRunRecords.ReadInventory(app.InventoryJson);
        var result = inventory.Count == 0
            ? Result.Ok(new AppResourceTreeResponse(AppHealth.Missing, [], false)) // nothing deployed: no cluster call
            : await ClusterApiCalls.RunAsync<AppResourceTreeResponse>(clusters, connector, workspaceId, app.ClusterId, async (session, _) =>
                (await ResourceTreeBuilder.BuildAsync(session, inventory, app.Namespace, ct)).ToResponse(), ct);
        await ReportAsync(workspaceId, app, result);
        return result;
    }

    /// <summary>
    /// Every check (page, Refresh, background worker, MCP) records the application's health the same way
    /// (spec 2026-12-05-app-health-monitoring-design). The response is not changed.
    /// </summary>
    private async Task ReportAsync(Guid workspaceId, App app, Result<AppResourceTreeResponse> result)
    {
        var report = result.IsSuccess
            ? ClusterAppHealth.FromTree(workspaceId, app.Id, app.ClusterId, app.Namespace, result.Value)
            : result.Errors.FirstOrDefault() is AppError error
                ? ClusterAppHealth.FromError(workspaceId, app.Id, app.ClusterId, app.Namespace, error)
                : null;
        if (report is null) return;
        using var timeout = new CancellationTokenSource(ReportTimeout);
        try
        {
            await health.ReportAsync(report, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // Too slow to record: the next check records it.
        }
    }
}
