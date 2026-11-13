using TimeOps.Sources;

namespace TimeOps.Api.Workers;

/// <summary>
/// Cleans the source cache at start and every hour: abandoned work directories, entries unused for
/// <see cref="SourcesOptions.CacheMaxAgeDays"/>, the size cap. No snapshot owner exists yet (deploy from Git is the
/// next step), so every owner counts as active and work directories go only after <see cref="SourcesOptions.MaxWorkAgeHours"/>.
/// </summary>
public sealed class SourceCacheWorker(ISourceCache cache, TimeProvider time, ILogger<SourceCacheWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                var result = await cache.PruneAsync((_, _) => Task.FromResult(true), stoppingToken);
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
