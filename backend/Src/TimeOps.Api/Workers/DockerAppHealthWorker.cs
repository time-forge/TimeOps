using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// Docker applications: calls Refresh (<see cref="IDockerAppService.RefreshAsync"/>: <c>compose ps</c> over SSH, stores the
/// containers and records the health), settings <see cref="ISettingsService.GetDockerHealthCheck"/>.
/// </summary>
public sealed class DockerAppHealthWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<DockerAppHealthWorker> logger)
    : AppHealthWorker(scopes, time, logger)
{
    protected override AppHealthKind Kind => AppHealthKind.DockerApplication;

    protected override HealthCheckSettings ReadSettings(ISettingsService settings) => settings.GetDockerHealthCheck();

    protected override Task<IReadOnlyList<(Guid WorkspaceId, Guid AppId, bool Deployed)>> ListTargetsAsync(IServiceProvider services,
        CancellationToken ct) =>
        services.GetRequiredService<IDockerAppRepository>().ListHealthTargetsAsync(ct);

    /// <summary>An application with a run in progress is skipped: its containers change under the run, which records the health at its end.</summary>
    protected override async Task CheckAsync(IServiceProvider services, Guid workspaceId, Guid appId, CancellationToken ct)
    {
        if (await services.GetRequiredService<IDockerAppRepository>().HasActiveRunAsync(workspaceId, appId, ct)) return;
        await services.GetRequiredService<IDockerAppService>().RefreshAsync(workspaceId, appId, ct);
    }
}
