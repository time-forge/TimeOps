using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// Drives the proxy route sync (spec 2026-12-05-docker-domains-design "Route sync"): wakes on a save
/// (<see cref="IDockerRouteSyncSignal"/>) or every <see cref="DomainSettings.RouteSyncInterval"/>, then syncs each Docker
/// host with a pending domain under that host's route sync lease (one sync per host at a time, across processes). Never
/// takes a run lock. A failing host is logged and retried next round.
/// </summary>
public sealed class DockerRouteSyncWorker(
    IServiceScopeFactory scopes,
    IDockerRouteSyncSignal signal,
    TimeProvider time,
    ILogger<DockerRouteSyncWorker> logger) : BackgroundService
{
    private const int MaxHostPart = 100;
    /// <summary>One host's sync is bounded by this; the lease outlives it so a slow sync is never run twice.</summary>
    private static readonly TimeSpan SyncTimeout = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    private readonly string _ownerId =
        $"{Environment.MachineName[..Math.Min(MaxHostPart, Environment.MachineName.Length)]}:{Environment.ProcessId}:{Guid.NewGuid():N}";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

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
                await signal.WaitAsync(interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                logger.LogError(error, "Route sync round failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    /// <summary>One pass over the hosts with pending domains (tests call it directly).</summary>
    public async Task RunRoundAsync(CancellationToken ct)
    {
        IReadOnlyList<(Guid WorkspaceId, Guid HostId)> targets;
        await using (var scope = scopes.CreateAsyncScope())
            targets = await scope.ServiceProvider.GetRequiredService<IDockerAppRepository>().ListHostsWithPendingRoutesAsync(ct);

        foreach (var (workspaceId, hostId) in targets)
        {
            await using var scope = scopes.CreateAsyncScope();
            var hosts = scope.ServiceProvider.GetRequiredService<IDockerHostRepository>();
            if (!await hosts.TryClaimRouteSyncAsync(hostId, _ownerId, Now + Lease, Now, ct)) continue;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(SyncTimeout);
                await scope.ServiceProvider.GetRequiredService<IDockerRouteSync>().SyncHostAsync(workspaceId, hostId, timeout.Token);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(error, "Route sync of Docker host {HostId} failed", hostId);
            }
            finally
            {
                await hosts.ReleaseRouteSyncAsync(hostId, _ownerId, CancellationToken.None);
            }
        }
    }
}
