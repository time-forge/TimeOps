using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Health;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// Checks every deployed cluster application periodically (spec 2026-12-05-app-health-monitoring-design) by calling the
/// same service the application page calls (<see cref="IAppResourceService.GetTreeAsync"/>), which records the health
/// itself. Settings come from <see cref="ISettingsService.GetHealthCheck"/>, read every round. Observation only.
/// </summary>
public sealed class ClusterAppHealthWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger<ClusterAppHealthWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // One interval after the start too: the start stays fast, open pages check on their own meanwhile.
            var settings = Settings();
            await Task.Delay(settings.Interval, time, stoppingToken);
            if (!Settings().Enabled) continue;
            try
            {
                await RunRoundAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                // One bad round never stops the checks; the next one tries again.
                logger.LogError(error, "Cluster application health round failed");
            }
        }
    }

    /// <summary>One round: prune records of deleted applications, then check each deployed one.</summary>
    public async Task RunRoundAsync(CancellationToken ct)
    {
        var settings = Settings();
        List<(Guid WorkspaceId, Guid AppId)> targets;
        using (var scope = scopes.CreateScope())
        {
            var all = await scope.ServiceProvider.GetRequiredService<IAppRepository>().ListHealthTargetsAsync(ct);
            await scope.ServiceProvider.GetRequiredService<IAppHealthService>().PruneAsync(AppHealthKind.ClusterApplication,
                [.. all.Select(a => (a.WorkspaceId, a.AppId))], ct);
            targets = [.. all.Where(a => a.Deployed).Select(a => (a.WorkspaceId, a.AppId))];
        }

        await Parallel.ForEachAsync(targets, new ParallelOptions { MaxDegreeOfParallelism = settings.MaxParallelism, CancellationToken = ct },
            async (target, token) =>
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(settings.AppTimeout);
                try
                {
                    using var scope = scopes.CreateScope();
                    // The service records the outcome (success or a cluster error) in app_health itself.
                    await scope.ServiceProvider.GetRequiredService<IAppResourceService>().GetTreeAsync(target.WorkspaceId, target.AppId, timeout.Token);
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    logger.LogWarning("Health check of application {AppId} failed: {Error}", target.AppId, error.GetType().Name);
                }
            });
    }

    private HealthCheckSettings Settings()
    {
        using var scope = scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ISettingsService>().GetHealthCheck();
    }
}
