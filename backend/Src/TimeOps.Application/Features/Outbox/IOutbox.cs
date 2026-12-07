namespace TimeOps.Application.Features.Outbox;

/// <summary>The message types (one handler each). Values are stored: never change one once released.</summary>
public static class OutboxMessageTypes
{
    /// <summary>Rewrite the proxy routes of one Docker host (aggregate = Docker host id; docs/docker-route-sync.md).</summary>
    public const string DockerRouteSync = "docker.route_sync";
}

/// <summary>
/// Enqueues "reconcile this aggregate" messages (docs/outbox.md). The message is part of the caller's unit of work: it is
/// saved by the same <c>SaveChangesAsync</c> as the change, or not at all. Wake the worker after the save
/// (<see cref="IOutboxSignal"/>); without a wake it still runs within one poll interval.
/// </summary>
public interface IOutbox
{
    /// <summary>Adds the message to the current unit of work (tracked; saved with the caller's next save).</summary>
    ValueTask EnqueueAsync(Guid workspaceId, string type, Guid aggregateId, CancellationToken ct);

    /// <summary>
    /// For a change already saved by bulk updates (no unit of work to join): saves the message on its own, then wakes
    /// the worker. A crash between the two saves loses the message; callers that use it have a sweep as safety net.
    /// </summary>
    Task PublishAsync(Guid workspaceId, string type, Guid aggregateId, CancellationToken ct);
}

/// <summary>
/// Wakes the outbox worker after a save. Only a wake-up: the worker always reads and claims messages in the database, so a
/// lost signal (restart) only delays work until the next poll.
/// </summary>
public interface IOutboxSignal
{
    void Notify();

    /// <summary>Returns when notified or after <paramref name="timeout"/>.</summary>
    Task WaitAsync(TimeSpan timeout, CancellationToken ct);
}

/// <summary>One claimed group: every pending message of (type, aggregate) at claim time.</summary>
/// <param name="ClaimToken">Unique per claim; handlers that take a lease of their own may use it as the owner.</param>
/// <param name="Attempt">1 for the first claim.</param>
public sealed record OutboxWork(Guid WorkspaceId, string Type, Guid AggregateId, string ClaimToken, int Attempt);

/// <summary>What a handler asks for. An exception is a failure (backoff, then failed after <see cref="IOutboxHandler.MaxAttempts"/>).</summary>
public sealed record OutboxOutcome(TimeSpan? RetryAfter, string? Reason)
{
    public static readonly OutboxOutcome Done = new(null, null);

    /// <summary>Not a failure (e.g. the aggregate is busy): the messages wait <paramref name="delay"/>, the attempt is not counted.</summary>
    public static OutboxOutcome Retry(TimeSpan delay, string reason) => new(delay, reason);
}

/// <summary>
/// Handles one message type. Must be <b>idempotent</b>: delivery is at least once (a worker that dies after the work but
/// before "processed" leaves the messages to run again). Read the current state from the database; never trust a
/// message to describe it. Scoped: resolved in the claim's own DI scope.
/// </summary>
public interface IOutboxHandler
{
    /// <summary>An <see cref="OutboxMessageTypes"/> value.</summary>
    string Type { get; }

    /// <summary>Claims before the messages are failed.</summary>
    int MaxAttempts { get; }

    /// <summary>One run is cancelled after this (a failure).</summary>
    TimeSpan Timeout { get; }

    Task<OutboxOutcome> HandleAsync(OutboxWork work, CancellationToken ct);
}

/// <summary>The worker's round (the Api's <c>OutboxWorker</c> loops it; tests call it directly).</summary>
public interface IOutboxProcessor
{
    /// <summary>Releases expired leases, deletes old processed messages, runs the due groups. Returns the number of groups run.</summary>
    Task<int> RunRoundAsync(CancellationToken ct);
}
