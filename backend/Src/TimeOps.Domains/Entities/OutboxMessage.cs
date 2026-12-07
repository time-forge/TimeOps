using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

public enum OutboxStatus
{
    /// <summary>Waiting for a worker (from <see cref="OutboxMessage.NextAttemptAt"/>).</summary>
    Pending,
    /// <summary>Claimed by <see cref="OutboxMessage.LockedBy"/> until <see cref="OutboxMessage.LockedUntil"/> (renewed while it runs).</summary>
    Processing,
    Processed,
    /// <summary>Gave up after the handler's maximum attempts; <see cref="OutboxMessage.Error"/> says why.</summary>
    Failed,
}

/// <summary>
/// "Something changed, reconcile <see cref="AggregateId"/>" (docs/outbox.md). Enqueued in the same unit of work as the
/// change, so a change is never saved without its message. Every change inserts a row; a worker claims all pending rows
/// of one (type, aggregate) at once, so many changes run the handler once. State changes after the insert are
/// compare-and-swap updates in <c>IOutboxMessageRepository</c>, never tracked updates.
/// </summary>
public sealed class OutboxMessage : AggregateRoot
{
    public const int TypeMaxLength = 100;
    public const int LockedByMaxLength = 300;
    public const int ErrorMaxLength = 2000;

    public OutboxMessage(Guid workspaceId, string type, Guid aggregateId, DateTime now) : base(createdBy: null, createdAt: now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        if (type.Length > TypeMaxLength) throw new ArgumentException($"Type is longer than {TypeMaxLength} characters.", nameof(type));
        if (aggregateId == Guid.Empty) throw new ArgumentException("Aggregate id is required.", nameof(aggregateId));
        WorkspaceId = workspaceId;
        Type = type;
        AggregateId = aggregateId;
        Status = OutboxStatus.Pending;
        OccurredAt = now;
        NextAttemptAt = now;
    }

    private OutboxMessage()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>Which handler runs it (<c>OutboxMessageTypes</c>), e.g. <c>docker.route_sync</c>.</summary>
    public string Type { get; private set; } = null!;

    /// <summary>What to reconcile (the Docker host for a route sync). The handler reads the current state itself.</summary>
    public Guid AggregateId { get; private set; }

    public OutboxStatus Status { get; private set; }

    public DateTime OccurredAt { get; private set; }

    /// <summary>Not claimed before this (backoff after a failure, or a handler's "retry later").</summary>
    public DateTime NextAttemptAt { get; private set; }

    /// <summary>Claims so far (a claim whose handler asked to retry later does not count).</summary>
    public int Attempts { get; private set; }

    /// <summary>The claim's token (worker + claim id); only its holder may renew, complete or fail it.</summary>
    public string? LockedBy { get; private set; }

    /// <summary>The lease: past this, the worker counts as dead and the sweep puts the message back to pending.</summary>
    public DateTime? LockedUntil { get; private set; }

    public DateTime? ProcessedAt { get; private set; }

    /// <summary>The last failure or "retry later" reason (never a secret: handlers throw messages, not values).</summary>
    public string? Error { get; private set; }

    public static string Trim(string error) => error.Length > ErrorMaxLength ? error[..ErrorMaxLength] : error;
}
