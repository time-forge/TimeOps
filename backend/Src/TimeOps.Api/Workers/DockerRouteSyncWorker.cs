using TimeOps.Application.Features.Outbox;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// The route sync's safety net (docs/docker-route-sync.md "Sweep"): every <see cref="DomainSettings.RouteSyncInterval"/>,
/// enqueues a <see cref="OutboxMessageTypes.DockerRouteSync"/> message for each Docker host that still has a pending
/// domain and no open message (an unreachable host is tried again; domains made pending by bulk updates are never
/// forgotten). The sync itself runs in the outbox worker.
/// </summary>
public sealed class DockerRouteSyncWorker(
    IServiceScopeFactory scopes,
    IOutboxSignal signal,
    ILogger<DockerRouteSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunRoundAsync(stoppingToken);
                TimeSpan interval;
                await using (var scope = scopes.CreateAsyncScope())
                    interval = scope.ServiceProvider.GetRequiredService<ISettingsService>().GetDomains().RouteSyncInterval;
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                logger.LogError(error, "Route sync sweep failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    /// <summary>One sweep (tests may call it directly). Returns the number of messages enqueued.</summary>
    public async Task<int> RunRoundAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var targets = await scope.ServiceProvider.GetRequiredService<IDockerAppRepository>().ListHostsWithPendingRoutesAsync(ct);
        var messages = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        var enqueued = 0;
        foreach (var (workspaceId, hostId) in targets)
        {
            if (await messages.HasOpenAsync(workspaceId, OutboxMessageTypes.DockerRouteSync, hostId, ct)) continue;
            await outbox.EnqueueAsync(workspaceId, OutboxMessageTypes.DockerRouteSync, hostId, ct);
            enqueued++;
        }
        if (enqueued == 0) return 0;
        await messages.SaveChangesAsync(ct);
        signal.Notify();
        return enqueued;
    }
}
