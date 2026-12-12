using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Builds;
using TimeOps.Domains.Repositories;
using TimeOps.Sources;

namespace TimeOps.Api.Workers;

/// <summary>
/// Cleans the source cache at start and every hour: work directories whose owner is no longer active (an application run
/// that finished, or any unknown kind), entries unused for <see cref="SourcesOptions.CacheMaxAgeDays"/>, the size cap.
/// </summary>
public sealed class SourceCacheWorker(ISourceCache cache, IServiceScopeFactory scopes, TimeProvider time, ILogger<SourceCacheWorker> logger)
    : BackgroundService
{

    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var apps = scope.ServiceProvider.GetRequiredService<IAppRepository>();
                var builds = scope.ServiceProvider.GetRequiredService<IBuildRunRepository>();
                var result = await cache.PruneAsync(
                    (owner, ct) => owner.Kind == SourceOwners.AppRun ? apps.IsRunActiveAsync(owner.Id, ct)
                        : owner.Kind == BuildSourceOwners.Build ? builds.IsActiveAsync(owner.Id, ct) : Task.FromResult(false), stoppingToken);
                if (result.WorkDirsDeleted + result.ReposEvicted > 0)
                    logger.LogInformation("Source cache: {WorkDirs} work dir(s) deleted, {Repos} repository cache(s) evicted, {Bytes} bytes freed",
                        result.WorkDirsDeleted, result.ReposEvicted, result.BytesFreed);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "Source cache cleanup failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
