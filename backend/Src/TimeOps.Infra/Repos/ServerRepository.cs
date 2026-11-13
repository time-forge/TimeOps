using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Queries;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class ServerRepository(AppDbContext db) : Repository<Server>(db), IServerRepository
{
    private DbSet<ServerMetricSample> Samples => DbContext.Set<ServerMetricSample>();

    public Task<Server?> FindAsync(Guid workspaceId, Guid serverId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(s => s.WorkspaceId == workspaceId && s.Id == serverId, ct);

    public async Task<(IReadOnlyList<Server> Items, int Total)> ListAsync(Guid workspaceId, ServerFilter filter, int skip, int take,
        CancellationToken ct)
    {
        var query = Set.AsNoTracking().Where(s => s.WorkspaceId == workspaceId);
        if (filter.Status is { } status) query = query.Where(s => s.Status == status);
        // A free-text filter, not a lookup: lower() on both providers (ASCII-only on SQLite) is enough.
        if (filter.Search is { } search)
            query = query.Where(s => s.Name.ToLower().Contains(search) || s.Host.ToLower().Contains(search));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByProperty(filter.SortBy ?? nameof(Server.Name), filter.Descending).ThenBy(s => s.Id).Skip(skip).Take(take).ToListAsync(ct);
        return (items, total);
    }

    public Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptServerId, CancellationToken ct) =>
        Set.AnyAsync(s => s.WorkspaceId == workspaceId && s.Name == name && (exceptServerId == null || s.Id != exceptServerId), ct);

    public Task<bool> IsCredentialInUseAsync(Guid workspaceId, Guid credentialId, IReadOnlyCollection<Guid> exceptServerIds,
        CancellationToken ct) =>
        Set.AnyAsync(s => s.WorkspaceId == workspaceId && s.CredentialId == credentialId && !exceptServerIds.Contains(s.Id), ct);

    public async Task<IReadOnlyList<Server>> ListUsingCredentialsAsync(Guid workspaceId, IReadOnlyCollection<Guid> credentialIds,
        CancellationToken ct) =>
        await Set.AsNoTracking().Where(s => s.WorkspaceId == workspaceId && credentialIds.Contains(s.CredentialId)).OrderBy(s => s.Name)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ServerRef>> ListMonitoringTargetsAsync(CancellationToken ct) =>
        await Set.AsNoTracking().Select(s => new ServerRef(s.WorkspaceId, s.Id)).ToListAsync(ct);

    public async ValueTask AddSampleAsync(ServerMetricSample sample, CancellationToken ct) =>
        await Samples.AddAsync(sample, ct);

    public async Task<IReadOnlyList<ServerMetricSample>> ListSamplesAsync(Guid workspaceId, Guid serverId, DateTime since, CancellationToken ct) =>
        await Samples.AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId && s.ServerId == serverId && s.SampledAt >= since)
            .OrderBy(s => s.SampledAt)
            .ToListAsync(ct);

    public async Task<bool> TrySaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) // concurrency token mismatch, or the server (sample FK parent) is gone
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<int> DeleteSamplesBeforeAsync(DateTime cutoff, CancellationToken ct) =>
        Samples.Where(s => s.SampledAt < cutoff).ExecuteDeleteAsync(ct);

}
