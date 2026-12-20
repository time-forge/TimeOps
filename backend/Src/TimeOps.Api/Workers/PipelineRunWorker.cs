using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Application.Features.Runs;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>Executes queued pipeline runs (<see cref="LeasedRunWorker"/>; same lease and concurrency settings as provisioning).</summary>
public sealed class PipelineRunWorker(
    IServiceScopeFactory scopes,
    IPipelineRunQueue queue,
    IRunCancellation cancellation,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<PipelineRunWorker> logger) : LeasedRunWorker(scopes, cancellation, options, time, logger)
{
    private const string RunKind = "Pipeline run";

    protected override string Kind => RunKind;

    protected override IAsyncEnumerable<Guid> ReadQueueAsync(CancellationToken ct) => queue.ReadAllAsync(ct);

    protected override void Enqueue(Guid runId) => queue.Enqueue(runId);

    private static IPipelineRunRepository Runs(IServiceProvider services) => services.GetRequiredService<IPipelineRunRepository>();

    protected override Task<int> InterruptExpiredAsync(IServiceProvider services, DateTime now, CancellationToken ct) =>
        Runs(services).InterruptExpiredAsync(now, ct);

    protected override Task<IReadOnlyList<Guid>> ListQueuedAsync(IServiceProvider services, CancellationToken ct) => Runs(services).ListQueuedIdsAsync(ct);

    protected override Task<bool> TryClaimAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, DateTime now,
        CancellationToken ct) => Runs(services).TryClaimAsync(runId, ownerId, leaseUntil, now, ct);

    protected override Task<bool> RenewLeaseAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct) =>
        Runs(services).RenewLeaseAsync(runId, ownerId, leaseUntil, ct);

    protected override Task ExecuteRunAsync(IServiceProvider services, Guid runId, CancellationToken ct) =>
        services.GetRequiredService<IPipelineRunExecutionService>().ExecuteAsync(runId, ct);
}
