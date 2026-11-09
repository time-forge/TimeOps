using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Repositories;
using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class WorkspaceRepository(AppDbContext db) : Repository<Workspace>(db), IWorkspaceRepository
{
    public Task<Workspace?> FindAsync(Guid workspaceId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(w => w.Id == workspaceId, ct);

    public async Task<IReadOnlyList<Workspace>> ListAsync(CancellationToken ct) =>
        await Set.AsNoTracking().OrderBy(w => w.Name).ThenBy(w => w.Slug).ToListAsync(ct);

    public Task<bool> SlugExistsAsync(string slug, Guid? exceptWorkspaceId, CancellationToken ct) =>
        Set.AnyAsync(w => w.Slug == slug && (exceptWorkspaceId == null || w.Id != exceptWorkspaceId), ct);

    public async Task<IReadOnlyList<string>> ListSlugsLikeAsync(string baseSlug, CancellationToken ct)
    {
        var prefix = baseSlug + Workspace.SlugSeparator;
        // StartsWith translates to an index-friendly range/LIKE on both providers (slug has a unique index).
        return await Set.AsNoTracking()
            .Where(w => w.Slug == baseSlug || w.Slug.StartsWith(prefix))
            .Select(w => w.Slug)
            .ToListAsync(ct);
    }

    public Task<bool> AnyAsync(CancellationToken ct) => Set.AnyAsync(ct);

    public Task<int> CountAsync(CancellationToken ct) => Set.CountAsync(ct);
}
