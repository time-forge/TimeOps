using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Outbox;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// <see cref="OutboxMessageTypes.DockerRouteSync"/> (docs/docker-route-sync.md): rebuilds one Docker host's proxy routes
/// from the database under the host's route sync lease (<c>docker_hosts.route_sync_*</c>), so a sync started another way
/// never runs beside it. Idempotent: running it twice writes the same files.
/// </summary>
public sealed class DockerRouteSyncHandler(IDockerHostRepository hosts, IDockerRouteSync sync, TimeProvider time) : IOutboxHandler
{
    public const string HostBusyReason = "Another route sync of this Docker host is running.";
    /// <summary>The host lease outlives <see cref="Timeout"/>, so a slow sync is never run twice.</summary>
    private static readonly TimeSpan HostLease = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan BusyRetry = TimeSpan.FromSeconds(5);

    public string Type => OutboxMessageTypes.DockerRouteSync;

    public int MaxAttempts => 10;

    public TimeSpan Timeout => TimeSpan.FromMinutes(4);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<OutboxOutcome> HandleAsync(OutboxWork work, CancellationToken ct)
    {
        if (await hosts.FindAsync(work.WorkspaceId, work.AggregateId, ct) is null) return OutboxOutcome.Done; // host deleted meanwhile
        if (!await hosts.TryClaimRouteSyncAsync(work.AggregateId, work.ClaimToken, Now + HostLease, Now, ct))
            return OutboxOutcome.Retry(BusyRetry, HostBusyReason);
        try
        {
            // Unreachable host or proxy: recorded on the domains (still pending), not thrown; the sweep enqueues again.
            await sync.SyncHostAsync(work.WorkspaceId, work.AggregateId, ct);
            return OutboxOutcome.Done;
        }
        finally
        {
            await hosts.ReleaseRouteSyncAsync(work.AggregateId, work.ClaimToken, CancellationToken.None);
        }
    }
}
