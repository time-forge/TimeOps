using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;

namespace TimeOps.Api.Workers;

/// <summary>
/// Executes queued runs of one kind (.claude/rules/jobs.md): on start, runs whose lease expired become interrupted and
/// queued ones are re-enqueued; each run is claimed with a compare-and-swap, keeps its lease alive while it executes,
/// and runs in its own DI scope. At most <see cref="ProvisioningOptions.MaxConcurrentRuns"/> at a time. Subclasses supply
/// the queue, the repository calls and the execution service.
/// </summary>
public abstract class LeasedRunWorker(
    IServiceScopeFactory scopes,
    IRunCancellation cancellation,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger logger) : BackgroundService
{
    private const int MaxHostPart = 100;

    /// <summary>"host:pid:instance" (≤ 200 characters, the column size): identifies this process as a run's owner.</summary>
    private readonly string _ownerId =
        $"{Environment.MachineName[..Math.Min(MaxHostPart, Environment.MachineName.Length)]}:{Environment.ProcessId}:{Guid.NewGuid():N}";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>For log messages ("run", "application run").</summary>
    protected abstract string Kind { get; }

    protected abstract IAsyncEnumerable<Guid> ReadQueueAsync(CancellationToken ct);

    protected abstract void Enqueue(Guid runId);

    protected abstract Task<int> InterruptExpiredAsync(IServiceProvider services, DateTime now, CancellationToken ct);

    protected abstract Task<IReadOnlyList<Guid>> ListQueuedAsync(IServiceProvider services, CancellationToken ct);

    protected abstract Task<bool> TryClaimAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, DateTime now,
        CancellationToken ct);

    protected abstract Task<bool> RenewLeaseAsync(IServiceProvider services, Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct);

    protected abstract Task ExecuteRunAsync(IServiceProvider services, Guid runId, CancellationToken ct);

    /// <summary>After a run of this worker ended (any status), in a scope of its own.</summary>
    protected virtual Task AfterRunAsync(IServiceProvider services, CancellationToken ct) => Task.CompletedTask;

    /// <summary>On start (after recovery) and on every sweep tick, in a scope of its own.</summary>
    protected virtual Task SweepExtraAsync(IServiceProvider services, CancellationToken ct) => Task.CompletedTask;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverAsync(stoppingToken);
        var sweeping = SweepAsync(stoppingToken);

        using var slots = new SemaphoreSlim(options.Value.MaxConcurrentRuns);
        var executing = new List<Task>();
        try
        {
            await foreach (var runId in ReadQueueAsync(stoppingToken))
            {
                await slots.WaitAsync(stoppingToken);
                executing.RemoveAll(t => t.IsCompleted);
                executing.Add(Task.Run(async () =>
                {
                    try
                    {
                        await RunOneAsync(runId, stoppingToken);
                    }
                    finally
                    {
                        slots.Release();
                    }
                }, CancellationToken.None));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        // Let executing runs record "interrupted" before the host stops.
        await Task.WhenAll(executing);
        await sweeping;
    }

    /// <summary>
    /// Keeps looking for runs whose owner died (lease expired), not only at startup: a restart within the lease time, or
    /// an owner that stopped renewing, would otherwise leave a run "running" and its target busy forever.
    /// </summary>
    private async Task SweepAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(options.Value.LeaseRenewInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var interrupted = await InterruptExpiredAsync(scope.ServiceProvider, Now, ct);
                    if (interrupted > 0) logger.LogWarning("{Count} {Kind}(s) had an expired lease and were marked interrupted", interrupted, Kind);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogError(error, "Sweeping expired {Kind} leases failed", Kind);
                }
                await HookAsync(SweepExtraAsync, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RecoverAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var interrupted = await InterruptExpiredAsync(scope.ServiceProvider, Now, ct);
        if (interrupted > 0) logger.LogWarning("{Count} {Kind}(s) had an expired lease and were marked interrupted", interrupted, Kind);
        foreach (var id in await ListQueuedAsync(scope.ServiceProvider, ct)) Enqueue(id);
        await HookAsync(SweepExtraAsync, ct);
    }

    /// <summary>Runs a hook in its own scope; a failure is logged, never fatal to the worker.</summary>
    private async Task HookAsync(Func<IServiceProvider, CancellationToken, Task> hook, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await hook(scope.ServiceProvider, ct);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            logger.LogError(error, "A {Kind} worker hook failed", Kind);
        }
    }

    private async Task RunOneAsync(Guid runId, CancellationToken stopping)
    {
        try
        {
            await using (var claimScope = scopes.CreateAsyncScope())
            {
                var claimed = await TryClaimAsync(claimScope.ServiceProvider, runId, _ownerId, Now + options.Value.Lease, Now, stopping);
                if (!claimed) return; // cancelled while queued, or taken by another process
            }

            using var run = cancellation.Register(runId, stopping);
            using var renewal = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            var lease = KeepLeaseAsync(runId, run, renewal.Token);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await ExecuteRunAsync(scope.ServiceProvider, runId, run.Token);
            }
            finally
            {
                await renewal.CancelAsync();
                await lease;
                cancellation.Unregister(runId);
            }
            await HookAsync(AfterRunAsync, stopping);
        }
        catch (Exception error) when (!stopping.IsCancellationRequested)
        {
            logger.LogError(error, "{Kind} {RunId} could not be executed", Kind, runId);
        }
    }

    /// <summary>Renews the lease; if this process lost the run (another owner, or interrupted), execution stops.</summary>
    private async Task KeepLeaseAsync(Guid runId, CancellationTokenSource execution, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(options.Value.LeaseRenewInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var held = await RenewLeaseAsync(scope.ServiceProvider, runId, _ownerId, Now + options.Value.Lease, ct);
                    if (!held)
                    {
                        logger.LogWarning("{Kind} {RunId} lost its lease; stopping it", Kind, runId);
                        await execution.CancelAsync();
                        return;
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // One failed renewal is not fatal: the lease is several intervals long.
                    logger.LogError(error, "Renewing the lease of {Kind} {RunId} failed", Kind, runId);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
