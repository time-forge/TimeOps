using Microsoft.Extensions.Options;
using TimeOps.Application.Features.Servers;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// Samples every server every <see cref="MonitoringOptions.SampleIntervalSeconds"/>, in parallel
/// (<see cref="MonitoringOptions.MaxParallelism"/>), each in its own DI scope, then prunes old samples.
/// Monitoring is observation only: nothing here changes a server.
/// </summary>
public sealed class ServerMonitorWorker(
    IServiceScopeFactory scopes,
    IOptions<MonitoringOptions> options,
    ILogger<ServerMonitorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled) return;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(settings.SampleIntervalSeconds));
        do
        {
            try
            {
                await SampleAllAsync(settings, stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                // One bad round never stops monitoring; the next tick tries again.
                logger.LogError(error, "Server monitoring round failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task SampleAllAsync(MonitoringOptions settings, CancellationToken ct)
    {
        IReadOnlyList<ServerRef> targets;
        await using (var scope = scopes.CreateAsyncScope())
            targets = await scope.ServiceProvider.GetRequiredService<IServerRepository>().ListMonitoringTargetsAsync(ct);

        await Parallel.ForEachAsync(targets, new ParallelOptions { MaxDegreeOfParallelism = settings.MaxParallelism, CancellationToken = ct },
            async (target, token) =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<IServerMonitoringService>()
                        .SampleAsync(target.WorkspaceId, target.ServerId, token);
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    logger.LogError(error, "Sampling server {ServerId} failed", target.ServerId);
                }
            });

        await using (var scope = scopes.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IServerMonitoringService>().PruneAsync(ct);
    }
}
