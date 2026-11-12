using FluentResults;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.ClusterResources;
using TimeOps.Kubernetes.Tree;

namespace TimeOps.Infra.Services.Apps;

public sealed class AppResourceService(IAppRepository apps, IClusterRepository clusters, IClusterConnector connector) : IAppResourceService
{
    public async Task<Result<AppResourceTreeResponse>> GetTreeAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return AppErrors.NotFound(appId);
        var inventory = AppRunRecords.ReadInventory(app.InventoryJson);
        if (inventory.Count == 0) return new AppResourceTreeResponse(AppHealth.Missing, [], false); // nothing deployed: no cluster call
        return await ClusterApiCalls.RunAsync<AppResourceTreeResponse>(clusters, connector, workspaceId, app.ClusterId, async (session, _) =>
            (await ResourceTreeBuilder.BuildAsync(session, inventory, app.Namespace, ct)).ToResponse(), ct);
    }
}
