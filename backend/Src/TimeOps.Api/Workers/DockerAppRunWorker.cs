using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Runs;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// Executes queued Docker application runs (<see cref="LeasedRunWorker"/>; same lease and concurrency settings as
/// provisioning). A run of a busy host stays queued (the claim refuses it): when a run ends, and on every sweep tick, the
/// queued runs are enqueued again, so the next one of the host starts (spec 2026-12-14-docker-run-queue-design).
/// </summary>
public sealed class DockerAppRunWorker(
    IServiceScopeFactory scopes,
    IDockerAppRunQueue queue,
    IRunCancellation cancellation,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<DockerAppRunWorker> logger) : LeasedRunWorker(scopes, cancellation, options, time, logger)
{
    private const string RunKind = "Docker application run";

    protected override string Kind => RunKind;

    protected override IAsyncEnumerable<Guid> ReadQueueAsync(CancellationToken ct) => queue.ReadAllAsync(ct);

    protected override void Enqueue(Guid runId) => queue.Enqueue(runId);

    private static IDockerAppRepository Apps(IServiceProvider services) => services.GetRequiredService<IDockerAppRepository>();

    protected override Task<int> InterruptExpiredAsync(IServiceProvider services, DateTime now, CancellationToken ct) =>
        Apps(services).InterruptExpiredRunsAsync(now, ct);

    protected override Task<IReadOnlyList<Guid>> ListQueuedAsync(IServiceProvider services, CancellationToken ct) => Apps(services).ListQueuedRunIdsAsync(ct);

    protected override Task<bool> TryClaimAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, DateTime now,
        CancellationToken ct) => Apps(services).TryClaimRunAsync(runId, ownerId, leaseUntil, now, ct);

    protected override Task<bool> RenewLeaseAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct) =>
        Apps(services).RenewRunLeaseAsync(runId, ownerId, leaseUntil, ct);

    protected override Task ExecuteRunAsync(IServiceProvider services, Guid runId, CancellationToken ct) =>
        services.GetRequiredService<IDockerAppRunExecutionService>().ExecuteAsync(runId, ct);

    protected override Task AfterRunAsync(IServiceProvider services, CancellationToken ct) => WakeQueuedAsync(services, ct);

    protected override Task SweepExtraAsync(IServiceProvider services, CancellationToken ct) => WakeQueuedAsync(services, ct);

    /// <summary>Only a wake-up: the claim decides which queued run may start (oldest first).</summary>
    private async Task WakeQueuedAsync(IServiceProvider services, CancellationToken ct)
    {
        foreach (var id in await Apps(services).ListQueuedRunIdsAsync(ct)) queue.Enqueue(id);
    }
}
