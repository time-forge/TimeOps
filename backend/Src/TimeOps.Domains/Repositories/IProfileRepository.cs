using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

public interface IProfileRepository : IRepository<ProvisionProfile>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<ProvisionProfile?> FindAsync(Guid workspaceId, Guid profileId, CancellationToken ct);

    Task<IReadOnlyList<ProvisionProfile>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptProfileId, CancellationToken ct);

    /// <summary>Saves; false when the unique (workspace, name) index rejected it (two saves raced past the name check).</summary>
    Task<bool> TrySaveChangesAsync(CancellationToken ct);
}
