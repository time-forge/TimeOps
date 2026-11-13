namespace TimeOps.Contracts.Audit;

/// <summary>
/// Audit events query, newest first. <see cref="From"/> / <see cref="To"/> bound the time range (UTC; defaults: the
/// last 7 days; at most 90 days). <see cref="Category"/> is the snake-case category (<c>credential</c>,
/// <c>cluster_resource</c>…). <see cref="Search"/> matches the actor, action or target name (case-sensitive).
/// <see cref="Cursor"/> continues a previous page (its <c>nextCursor</c>).
/// </summary>
public sealed record AuditEventListRequest(DateTime? From, DateTime? To, string? Category, Guid? ClusterId, string? Search, string? Cursor,
    int? PageSize);

/// <param name="Details">The event's small JSON object (names only, never secret values), or null.</param>
public sealed record AuditEventResponse(
    Guid Id,
    DateTime OccurredAt,
    string Category,
    string Action,
    string Outcome,
    string ActorName,
    Guid? ActorUserId,
    Guid? ClusterId,
    string? ClusterName,
    string TargetType,
    string TargetKey,
    string TargetName,
    string? Details,
    string? TraceId);

/// <param name="NextCursor">Pass as <c>cursor</c> for the next (older) page; null = no more events in the range.</param>
public sealed record AuditEventPageResponse(IReadOnlyList<AuditEventResponse> Items, string? NextCursor);
