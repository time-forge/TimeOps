using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>One (type, aggregate) with pending messages that are due.</summary>
public sealed record OutboxGroup(Guid WorkspaceId, string Type, Guid AggregateId);

/// <summary>
/// The outbox (docs/outbox.md). Enqueue is <see cref="IRepository{TEntity}.AddAsync"/> in the caller's unit of work. The
/// worker methods take no workspace id (they run for every workspace, like run claims); every state change is a
/// compare-and-swap on status and the claim token, so two workers or a restart never corrupt a message.
/// </summary>
public interface IOutboxMessageRepository : IRepository<OutboxMessage>
{
    /// <summary>A message of <paramref name="type"/> for the aggregate is pending or processing (sweeps avoid piling up rows).</summary>
    Task<bool> HasOpenAsync(Guid workspaceId, string type, Guid aggregateId, CancellationToken ct);

    /// <summary>Groups with a due pending message, oldest first, skipping groups another worker is processing.</summary>
    Task<IReadOnlyList<OutboxGroup>> ListDueAsync(DateTime now, int take, CancellationToken ct);

    /// <summary>
    /// Compare-and-swap: claims every due pending message of the group (pending → processing, token, lease, attempts + 1)
    /// unless the group has a live claim. Returns the number claimed (0 = another worker has it).
    /// </summary>
    Task<int> TryClaimAsync(OutboxGroup group, string token, DateTime now, DateTime lockedUntil, CancellationToken ct);

    /// <summary>The highest attempt count among the token's messages (0 when it holds none).</summary>
    Task<int> GetAttemptAsync(string token, CancellationToken ct);

    /// <summary>Extends the lease of the token's messages; false = the token lost them (lease expired and reclaimed).</summary>
    Task<bool> RenewAsync(string token, DateTime lockedUntil, CancellationToken ct);

    /// <summary>The token's messages → processed.</summary>
    Task CompleteAsync(string token, DateTime now, CancellationToken ct);

    /// <summary>
    /// The token's messages back to pending from <paramref name="nextAttemptAt"/> with <paramref name="error"/>; those with
    /// <paramref name="maxAttempts"/> claims → failed. <paramref name="countAttempt"/> false = "retry later", not a failure.
    /// </summary>
    Task ReleaseAsync(string token, DateTime nextAttemptAt, string? error, int maxAttempts, bool countAttempt, CancellationToken ct);

    /// <summary>Processing messages whose lease expired (dead worker) → pending now, with <paramref name="error"/>.</summary>
    Task<int> ReleaseExpiredAsync(DateTime now, string error, CancellationToken ct);

    /// <summary>Marks the due pending messages of the group failed without running them (too many attempts, unknown type).</summary>
    Task FailGroupAsync(OutboxGroup group, string error, DateTime now, CancellationToken ct);

    /// <summary>Pending messages of the group that already reached <paramref name="maxAttempts"/> → failed.</summary>
    Task<int> FailExhaustedAsync(OutboxGroup group, int maxAttempts, string error, DateTime now, CancellationToken ct);

    /// <summary>Deletes processed messages older than <paramref name="before"/> (failed ones are kept for inspection).</summary>
    Task<int> DeleteProcessedAsync(DateTime before, CancellationToken ct);
}
