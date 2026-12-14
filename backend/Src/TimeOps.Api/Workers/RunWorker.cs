using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>Executes queued provisioning runs (<see cref="LeasedRunWorker"/>).</summary>
public sealed class RunWorker(
    IServiceScopeFactory scopes,
    IRunQueue queue,
    IDockerAppRunQueue dockerQueue,
    IRunCancellation cancellation,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<RunWorker> logger) : LeasedRunWorker(scopes, cancellation, options, time, logger)
{
    private const string RunKind = "run";

    protected override string Kind => RunKind;

    protected override IAsyncEnumerable<Guid> ReadQueueAsync(CancellationToken ct) => queue.ReadAllAsync(ct);

    protected override void Enqueue(Guid runId) => queue.Enqueue(runId);

    private static IRunRepository Runs(IServiceProvider services) => services.GetRequiredService<IRunRepository>();

    protected override Task<int> InterruptExpiredAsync(IServiceProvider services, DateTime now, CancellationToken ct) =>
        Runs(services).InterruptExpiredAsync(now, ct);

    protected override Task<IReadOnlyList<Guid>> ListQueuedAsync(IServiceProvider services, CancellationToken ct) => Runs(services).ListQueuedIdsAsync(ct);

    protected override Task<bool> TryClaimAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, DateTime now,
        CancellationToken ct) => Runs(services).TryClaimAsync(runId, ownerId, leaseUntil, now, ct);

    protected override Task<bool> RenewLeaseAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct) =>
        Runs(services).RenewLeaseAsync(runId, ownerId, leaseUntil, ct);

    protected override Task ExecuteRunAsync(IServiceProvider services, Guid runId, CancellationToken ct) =>
        services.GetRequiredService<IRunExecutionService>().ExecuteAsync(runId, ct);

    /// <summary>Docker runs queued on this server's host waited for this run: wake them (their claim decides).</summary>
    protected override async Task AfterRunAsync(IServiceProvider services, CancellationToken ct)
    {
        foreach (var id in await services.GetRequiredService<IDockerAppRepository>().ListQueuedRunIdsAsync(ct)) dockerQueue.Enqueue(id);
    }
}
