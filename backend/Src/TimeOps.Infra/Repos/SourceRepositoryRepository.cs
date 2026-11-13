using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class SourceRepositoryRepository(AppDbContext db) : Repository<SourceRepository>(db), ISourceRepositoryRepository
{
    public Task<SourceRepository?> FindAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.Id == repositoryId, ct);

    public async Task<IReadOnlyList<SourceRepository>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(r => r.WorkspaceId == workspaceId).OrderBy(r => r.Name).ToListAsync(ct);

    public Task<bool> NameExistsAsync(Guid workspaceId, string name, CancellationToken ct) =>
        Set.AnyAsync(r => r.WorkspaceId == workspaceId && r.Name == name, ct);

    public async Task<IReadOnlyList<SourceRepository>> ListUsingCredentialsAsync(Guid workspaceId, IReadOnlyCollection<Guid> credentialIds,
        CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(r => r.WorkspaceId == workspaceId && r.CredentialId != null && credentialIds.Contains(r.CredentialId.Value))
            .OrderBy(r => r.Name).ToListAsync(ct);

    public async Task<IReadOnlyList<SourceRepository>> ListWithLegacyTokenAsync(CancellationToken ct) =>
        await Set.Where(r => r.LegacyTokenCiphertext != null && r.CredentialId == null).OrderBy(r => r.Id).ToListAsync(ct);

    public Task<bool> NormalizedUrlExistsAsync(Guid workspaceId, string normalizedUrl, Guid? exceptRepositoryId, CancellationToken ct) =>
        Set.AnyAsync(r => r.WorkspaceId == workspaceId && r.NormalizedUrl == normalizedUrl && r.Id != exceptRepositoryId, ct);
}
