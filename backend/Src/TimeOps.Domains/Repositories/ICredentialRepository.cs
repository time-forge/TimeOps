using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

public interface ICredentialRepository : IRepository<Credential>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<Credential?> FindAsync(Guid workspaceId, Guid credentialId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>The workspace's generated key ("TimeOps key"), tracked; null until first requested.</summary>
    Task<Credential?> FindWorkspaceKeyAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The library: named credentials and the TimeOps key (private ones excluded); no tracking.</summary>
    Task<IReadOnlyList<Credential>> ListLibraryAsync(Guid workspaceId, CancellationToken ct);
}
