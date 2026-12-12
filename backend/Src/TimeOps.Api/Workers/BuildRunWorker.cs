using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Builds;
using TimeOps.Application.Features.Runs;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>Executes queued builds (<see cref="LeasedRunWorker"/>; same lease and concurrency settings as provisioning).</summary>
public sealed class BuildRunWorker(
    IServiceScopeFactory scopes,
    IBuildRunQueue queue,
    IRunCancellation cancellation,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<BuildRunWorker> logger) : LeasedRunWorker(scopes, cancellation, options, time, logger)
{
    private const string RunKind = "Build";

    protected override string Kind => RunKind;

    protected override IAsyncEnumerable<Guid> ReadQueueAsync(CancellationToken ct) => queue.ReadAllAsync(ct);

    protected override void Enqueue(Guid runId) => queue.Enqueue(runId);

    private static IBuildRunRepository Builds(IServiceProvider services) => services.GetRequiredService<IBuildRunRepository>();

    protected override Task<int> InterruptExpiredAsync(IServiceProvider services, DateTime now, CancellationToken ct) =>
        Builds(services).InterruptExpiredAsync(now, ct);

    protected override Task<IReadOnlyList<Guid>> ListQueuedAsync(IServiceProvider services, CancellationToken ct) => Builds(services).ListQueuedIdsAsync(ct);

    protected override Task<bool> TryClaimAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, DateTime now,
        CancellationToken ct) => Builds(services).TryClaimAsync(runId, ownerId, leaseUntil, now, ct);

    protected override Task<bool> RenewLeaseAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct) =>
        Builds(services).RenewLeaseAsync(runId, ownerId, leaseUntil, ct);

    protected override Task ExecuteRunAsync(IServiceProvider services, Guid runId, CancellationToken ct) =>
        services.GetRequiredService<IBuildRunExecutionService>().ExecuteAsync(runId, ct);
}
