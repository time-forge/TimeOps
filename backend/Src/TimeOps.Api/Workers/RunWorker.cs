using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// Executes queued runs (.claude/rules/jobs.md): on start, runs whose lease expired become interrupted and queued ones are
/// re-enqueued; each run is claimed with a compare-and-swap, keeps its lease alive while it executes, and runs in its
/// own DI scope. At most <see cref="ProvisioningOptions.MaxConcurrentRuns"/> at a time.
/// </summary>
public sealed class RunWorker(
    IServiceScopeFactory scopes,
    IRunQueue queue,
    IRunCancellation cancellation,
    IOptions<ProvisioningOptions> options,
    TimeProvider time,
    ILogger<RunWorker> logger) : BackgroundService
{
    private const int MaxHostPart = 100;

    /// <summary>"host:pid:instance" (≤ 200 characters, the column size): identifies this process as a run's owner.</summary>
    private readonly string _ownerId =
        $"{Environment.MachineName[..Math.Min(MaxHostPart, Environment.MachineName.Length)]}:{Environment.ProcessId}:{Guid.NewGuid():N}";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverAsync(stoppingToken);
        var sweeping = SweepAsync(stoppingToken);

        using var slots = new SemaphoreSlim(options.Value.MaxConcurrentRuns);
        var executing = new List<Task>();
        try
        {
            await foreach (var runId in queue.ReadAllAsync(stoppingToken))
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
    /// an owner that stopped renewing, would otherwise leave a run "running" and its server busy forever.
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
                    var interrupted = await scope.ServiceProvider.GetRequiredService<IRunRepository>().InterruptExpiredAsync(Now, ct);
                    if (interrupted > 0) logger.LogWarning("{Count} run(s) had an expired lease and were marked interrupted", interrupted);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogError(error, "Sweeping expired run leases failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RecoverAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var runs = scope.ServiceProvider.GetRequiredService<IRunRepository>();
        var interrupted = await runs.InterruptExpiredAsync(Now, ct);
        if (interrupted > 0) logger.LogWarning("{Count} run(s) had an expired lease and were marked interrupted", interrupted);
        foreach (var id in await runs.ListQueuedIdsAsync(ct)) queue.Enqueue(id);
    }

    private async Task RunOneAsync(Guid runId, CancellationToken stopping)
    {
        try
        {
            await using (var claimScope = scopes.CreateAsyncScope())
            {
                var claimed = await claimScope.ServiceProvider.GetRequiredService<IRunRepository>()
                    .TryClaimAsync(runId, _ownerId, Now + options.Value.Lease, Now, stopping);
                if (!claimed) return; // cancelled while queued, or taken by another process
            }

            using var run = cancellation.Register(runId, stopping);
            using var renewal = CancellationTokenSource.CreateLinkedTokenSource(stopping);
            var lease = KeepLeaseAsync(runId, run, renewal.Token);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IRunExecutionService>().ExecuteAsync(runId, run.Token);
            }
            finally
            {
                await renewal.CancelAsync();
                await lease;
                cancellation.Unregister(runId);
            }
        }
        catch (Exception error) when (!stopping.IsCancellationRequested)
        {
            logger.LogError(error, "Run {RunId} could not be executed", runId);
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
                    var held = await scope.ServiceProvider.GetRequiredService<IRunRepository>()
                        .RenewLeaseAsync(runId, _ownerId, Now + options.Value.Lease, ct);
                    if (!held)
                    {
                        logger.LogWarning("Run {RunId} lost its lease; stopping it", runId);
                        await execution.CancelAsync();
                        return;
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // One failed renewal is not fatal: the lease is several intervals long.
                    logger.LogError(error, "Renewing the lease of run {RunId} failed", runId);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
