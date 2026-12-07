using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TimeOps.Application.Features.Outbox;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Outbox;

/// <summary>
/// One round of the outbox worker (docs/outbox.md "Worker"): expired leases back to pending, old processed messages
/// deleted, then each due group claimed (compare-and-swap) and handed to its <see cref="IOutboxHandler"/> while a
/// heartbeat renews the lease. Singleton; every group runs in its own DI scope. Nothing here decides who runs what: the
/// claim in the database does.
/// </summary>
public sealed class OutboxProcessor(
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<OutboxProcessor> logger) : IOutboxProcessor
{
    public const string LeaseExpiredError = "The worker stopped before finishing (lease expired); running again.";
    public const string ExhaustedError = "Gave up after the maximum number of attempts.";
    public const string NoHandlerFormat = "No handler for message type '{0}'.";
    public const string TimeoutFormat = "Timed out after {0}.";
    public const string ShutdownReason = "The worker was stopped; running again.";
    public const string ClaimLostError = "The claim was lost (lease expired and taken by another worker).";
    /// <summary>Keeps the claim token within <c>docker_hosts.route_sync_owner</c> (200): 60 + pid + two 32-char ids.</summary>
    private const int MaxHostPart = 60;

    /// <summary>The process part of every claim token (a claim adds its own id). Identifies, never decides.</summary>
    private readonly string _worker =
        $"{Environment.MachineName[..Math.Min(MaxHostPart, Environment.MachineName.Length)]}:{Environment.ProcessId}:{Guid.NewGuid():N}";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<int> RunRoundAsync(CancellationToken ct)
    {
        OutboxSettings settings;
        IReadOnlyList<OutboxGroup> groups;
        await using (var scope = scopes.CreateAsyncScope())
        {
            settings = scope.ServiceProvider.GetRequiredService<ISettingsService>().GetOutbox();
            var messages = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
            var released = await messages.ReleaseExpiredAsync(Now, LeaseExpiredError, ct);
            if (released > 0) logger.LogWarning("Outbox: {Count} message(s) with an expired lease are pending again", released);
            await messages.DeleteProcessedAsync(Now - settings.Retention, ct);
            groups = await messages.ListDueAsync(Now, settings.BatchSize, ct);
        }

        var run = 0;
        foreach (var group in groups)
            if (await RunGroupAsync(group, settings, ct)) run++;
        return run;
    }

    private async Task<bool> RunGroupAsync(OutboxGroup group, OutboxSettings settings, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var messages = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
        var handler = scope.ServiceProvider.GetServices<IOutboxHandler>().FirstOrDefault(h => h.Type == group.Type);
        if (handler is null)
        {
            logger.LogError("Outbox: no handler for message type {Type}", group.Type);
            await messages.FailGroupAsync(group, string.Format(System.Globalization.CultureInfo.InvariantCulture, NoHandlerFormat, group.Type), Now, ct);
            return false;
        }
        await messages.FailExhaustedAsync(group, handler.MaxAttempts, ExhaustedError, Now, ct);

        var token = $"{_worker}:{Guid.NewGuid():N}";
        if (await messages.TryClaimAsync(group, token, Now, Now + settings.Lease, ct) == 0) return false; // another worker has it
        var attempt = await messages.GetAttemptAsync(token, ct);
        var work = new OutboxWork(group.WorkspaceId, group.Type, group.AggregateId, token, attempt);

        using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        run.CancelAfter(handler.Timeout);
        using var stopHeartbeat = new CancellationTokenSource();
        var lost = new ClaimLost();
        var heartbeat = HeartbeatAsync(token, settings.Lease, run, lost, stopHeartbeat.Token);
        OutboxOutcome? outcome = null;
        string? error = null;
        try
        {
            outcome = await handler.HandleAsync(work, run.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            outcome = OutboxOutcome.Retry(TimeSpan.Zero, ShutdownReason); // stopping: not the handler's fault
        }
        catch (OperationCanceledException) when (lost.Value)
        {
            error = ClaimLostError; // the release below finds nothing: another worker owns the messages now
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            error = string.Format(System.Globalization.CultureInfo.InvariantCulture, TimeoutFormat, handler.Timeout);
        }
        catch (Exception failure)
        {
            error = failure.Message;
            logger.LogWarning(failure, "Outbox: {Type} for {AggregateId} failed (attempt {Attempt})", group.Type, group.AggregateId, attempt);
        }
        finally
        {
            await stopHeartbeat.CancelAsync();
            await heartbeat;
        }

        // The run's own token may be cancelled: record the result regardless.
        if (outcome is { RetryAfter: null })
            await messages.CompleteAsync(token, Now, CancellationToken.None);
        else if (outcome is { RetryAfter: { } delay })
            await messages.ReleaseAsync(token, Now + delay, outcome.Reason, handler.MaxAttempts, countAttempt: false, CancellationToken.None);
        else
            await messages.ReleaseAsync(token, Now + Backoff(attempt, settings), error, handler.MaxAttempts, countAttempt: true, CancellationToken.None);
        return true;
    }

    /// <summary>Renews the lease every third of it; a lost claim (reclaimed after expiry) cancels the handler.</summary>
    /// <summary>Set by the heartbeat of one claim (local to that claim, not shared state).</summary>
    private sealed class ClaimLost
    {
        public volatile bool Value;
    }

    private async Task HeartbeatAsync(string token, TimeSpan lease, CancellationTokenSource run, ClaimLost lost, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Task.Delay(lease / 3, time, stop);
                await using var scope = scopes.CreateAsyncScope(); // never the handler's DbContext (not thread-safe)
                var messages = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
                if (await messages.RenewAsync(token, Now + lease, stop)) continue;
                logger.LogWarning("Outbox: claim {Token} was lost; cancelling its handler", token);
                lost.Value = true;
                await run.CancelAsync();
                return;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Outbox: renewing claim {Token} failed", token);
        }
    }

    /// <summary>RetryBase × 2^(attempt − 1), at most RetryMax.</summary>
    public static TimeSpan Backoff(int attempt, OutboxSettings settings)
    {
        var factor = Math.Pow(2, Math.Clamp(attempt - 1, 0, 30));
        var seconds = Math.Min(settings.RetryBase.TotalSeconds * factor, settings.RetryMax.TotalSeconds);
        return TimeSpan.FromSeconds(seconds);
    }
}
