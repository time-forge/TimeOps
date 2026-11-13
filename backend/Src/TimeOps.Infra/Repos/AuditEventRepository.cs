using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class AuditEventRepository(AppDbContext db) : Repository<AuditEvent>(db), IAuditEventRepository
{
    public async Task<IReadOnlyList<AuditEvent>> ListAsync(Guid workspaceId, AuditFilter filter, AuditCursor? after, int take,
        CancellationToken ct)
    {
        // Uses (workspace_id, occurred_at, id) or the category / cluster indexes; the time range is always bounded.
        var query = Set.AsNoTracking()
            .Where(e => e.WorkspaceId == workspaceId && e.OccurredAt >= filter.From && e.OccurredAt < filter.To);
        if (filter.Category is { } category) query = query.Where(e => e.Category == category);
        if (filter.ClusterId is { } clusterId) query = query.Where(e => e.ClusterId == clusterId);
        if (filter.Search is { } search)
            query = query.Where(e => e.ActorName.Contains(search) || e.Action.Contains(search) || e.TargetName.Contains(search));
        if (after is { } cursor)
            query = query.Where(e => e.OccurredAt < cursor.OccurredAt || (e.OccurredAt == cursor.OccurredAt && e.Id.CompareTo(cursor.Id) < 0));
        return await query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(take).ToListAsync(ct);
    }
}
