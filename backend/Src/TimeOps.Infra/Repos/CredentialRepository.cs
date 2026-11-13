using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class CredentialRepository(AppDbContext db) : Repository<Credential>(db), ICredentialRepository
{
    public Task<Credential?> FindAsync(Guid workspaceId, Guid credentialId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(c => c.WorkspaceId == workspaceId && c.Id == credentialId, ct);

    public Task<Credential?> FindWorkspaceKeyAsync(Guid workspaceId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(c => c.WorkspaceId == workspaceId && c.Source == CredentialSource.Generated, ct);

    public async Task<IReadOnlyList<Credential>> ListLibraryAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(c => c.WorkspaceId == workspaceId && (c.Name != null || c.Source == CredentialSource.Generated))
            .OrderBy(c => c.Source == CredentialSource.Generated ? 0 : 1).ThenBy(c => c.Name).ThenBy(c => c.Id)
            .ToListAsync(ct);

    public Task<bool> NameExistsAsync(Guid workspaceId, string name, CancellationToken ct) =>
        Set.AnyAsync(c => c.WorkspaceId == workspaceId && c.Name == name, ct);
}
