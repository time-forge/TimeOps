using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class ProfileRepository(AppDbContext db) : Repository<ProvisionProfile>(db), IProfileRepository
{
    public Task<ProvisionProfile?> FindAsync(Guid workspaceId, Guid profileId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(p => p.WorkspaceId == workspaceId && p.Id == profileId, ct);

    public async Task<IReadOnlyList<ProvisionProfile>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(p => p.WorkspaceId == workspaceId).OrderBy(p => p.Name).ToListAsync(ct);

    public async Task<bool> TrySaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) // ix_provision_profiles_workspace_id_name: the name was taken meanwhile
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptProfileId, CancellationToken ct) =>
        Set.AnyAsync(p => p.WorkspaceId == workspaceId && p.Name == name && p.Id != exceptProfileId, ct);
}
