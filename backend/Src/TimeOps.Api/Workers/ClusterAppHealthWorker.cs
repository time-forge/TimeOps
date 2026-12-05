using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// Cluster applications: calls the service the application page calls (<see cref="IAppResourceService.GetTreeAsync"/>),
/// settings <see cref="ISettingsService.GetHealthCheck"/>.
/// </summary>
public sealed class ClusterAppHealthWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<ClusterAppHealthWorker> logger)
    : AppHealthWorker(scopes, time, logger)
{
    protected override AppHealthKind Kind => AppHealthKind.ClusterApplication;

    protected override HealthCheckSettings ReadSettings(ISettingsService settings) => settings.GetHealthCheck();

    protected override Task<IReadOnlyList<(Guid WorkspaceId, Guid AppId, bool Deployed)>> ListTargetsAsync(IServiceProvider services,
        CancellationToken ct) =>
        services.GetRequiredService<IAppRepository>().ListHealthTargetsAsync(ct);

    protected override Task CheckAsync(IServiceProvider services, Guid workspaceId, Guid appId, CancellationToken ct) =>
        services.GetRequiredService<IAppResourceService>().GetTreeAsync(workspaceId, appId, ct);
}
