using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>A position in the audit feed: events strictly older than it (newest first, id breaks ties).</summary>
public sealed record AuditCursor(DateTime OccurredAt, Guid Id);

/// <summary>Filters of the audit feed of one workspace; <see cref="From"/> and <see cref="To"/> are always set.</summary>
/// <param name="Search">Contained in the actor name, action or target name (case-sensitive on both providers).</param>
public sealed record AuditFilter(DateTime From, DateTime To, AuditCategory? Category, Guid? ClusterId, string? Search);

/// <summary>Append-only audit trail; read newest first with a keyset cursor (no offsets, no totals).</summary>
public interface IAuditEventRepository : IRepository<AuditEvent>
{
    /// <summary>Up to <paramref name="take"/> events of the workspace matching the filter, older than the cursor; no tracking.</summary>
    Task<IReadOnlyList<AuditEvent>> ListAsync(Guid workspaceId, AuditFilter filter, AuditCursor? after, int take, CancellationToken ct);
}
