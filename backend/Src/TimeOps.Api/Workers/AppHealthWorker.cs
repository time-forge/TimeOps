using TimeOps.Application.Features.Health;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Workers;

/// <summary>
/// The loop shared by the application health workers (spec 2026-12-05-app-health-monitoring-design): every interval (read
/// from <see cref="ISettingsService"/> each round; first round one interval after start) prune the records of deleted
/// applications and check each deployed one in its own scope by calling the kind's existing service, which records the
/// health itself. Observation only: a failing application or round is logged, never stops the worker.
/// </summary>
public abstract class AppHealthWorker(IServiceScopeFactory scopes, TimeProvider time, ILogger logger) : BackgroundService
{
    protected abstract AppHealthKind Kind { get; }

    protected abstract HealthCheckSettings ReadSettings(ISettingsService settings);

    /// <summary>Every application of the kind (all workspaces) and whether it is deployed.</summary>
    protected abstract Task<IReadOnlyList<(Guid WorkspaceId, Guid AppId, bool Deployed)>> ListTargetsAsync(IServiceProvider services,
        CancellationToken ct);

    /// <summary>Calls the kind's existing check (it records the health).</summary>
    protected abstract Task CheckAsync(IServiceProvider services, Guid workspaceId, Guid appId, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // One interval after the start too: the start stays fast, open pages check on their own meanwhile.
            await Task.Delay(Settings().Interval, time, stoppingToken);
            if (!Settings().Enabled) continue;
            try
            {
                await RunRoundAsync(stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "Health round of {Kind} failed", Kind);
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
            var all = await ListTargetsAsync(scope.ServiceProvider, ct);
            await scope.ServiceProvider.GetRequiredService<IAppHealthService>().PruneAsync(Kind, [.. all.Select(a => (a.WorkspaceId, a.AppId))], ct);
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
                    await CheckAsync(scope.ServiceProvider, target.WorkspaceId, target.AppId, timeout.Token);
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    logger.LogWarning("Health check of {Kind} {AppId} failed: {Error}", Kind, target.AppId, error.GetType().Name);
                }
            });
    }

    private HealthCheckSettings Settings()
    {
        using var scope = scopes.CreateScope();
        return ReadSettings(scope.ServiceProvider.GetRequiredService<ISettingsService>());
    }
}
