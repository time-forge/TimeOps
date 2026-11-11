using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Secrets;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>Executes queued application runs (<see cref="LeasedRunWorker"/>; same lease and concurrency settings as provisioning).</summary>
public sealed class AppRunWorker(
    IServiceScopeFactory scopes,
    IAppRunQueue queue,
    IRunCancellation cancellation,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<AppRunWorker> logger) : LeasedRunWorker(scopes, cancellation, options, time, logger)
{
    private const string RunKind = "application run";

    protected override string Kind => RunKind;

    protected override IAsyncEnumerable<Guid> ReadQueueAsync(CancellationToken ct) => queue.ReadAllAsync(ct);

    protected override void Enqueue(Guid runId) => queue.Enqueue(runId);

    private static IAppRepository Apps(IServiceProvider services) => services.GetRequiredService<IAppRepository>();

    protected override Task<int> InterruptExpiredAsync(IServiceProvider services, DateTime now, CancellationToken ct) =>
        Apps(services).InterruptExpiredRunsAsync(now, ct);

    protected override Task<IReadOnlyList<Guid>> ListQueuedAsync(IServiceProvider services, CancellationToken ct) => Apps(services).ListQueuedRunIdsAsync(ct);

    protected override Task<bool> TryClaimAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, DateTime now,
        CancellationToken ct) => Apps(services).TryClaimRunAsync(runId, ownerId, leaseUntil, now, ct);

    protected override Task<bool> RenewLeaseAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct) =>
        Apps(services).RenewRunLeaseAsync(runId, ownerId, leaseUntil, ct);

    protected override Task ExecuteRunAsync(IServiceProvider services, Guid runId, CancellationToken ct) =>
        services.GetRequiredService<IAppRunExecutionService>().ExecuteAsync(runId, ct);

    /// <summary>A cluster just became free: start the next "save and apply" item waiting for it.</summary>
    protected override Task AfterRunAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<ISecretApplySequencer>().AdvanceAsync(ct);

    /// <summary>Resumes sequences after a restart, and items that waited for a provisioning run to end.</summary>
    protected override Task SweepExtraAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<ISecretApplySequencer>().AdvanceAsync(ct);
}
