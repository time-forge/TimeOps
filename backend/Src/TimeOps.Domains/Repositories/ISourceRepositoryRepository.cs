using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Git repositories connected to a workspace.</summary>
public interface ISourceRepositoryRepository : IRepository<SourceRepository>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<SourceRepository?> FindAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct);

    /// <summary>Ordered by name; no tracking.</summary>
    Task<IReadOnlyList<SourceRepository>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>Repositories logging in with any of the credentials, by name (one query for a whole list); no tracking.</summary>
    Task<IReadOnlyList<SourceRepository>> ListUsingCredentialsAsync(Guid workspaceId, IReadOnlyCollection<Guid> credentialIds, CancellationToken ct);

    /// <summary>Repositories still holding a legacy token (the one-time move); tracked. Every workspace: run at startup only.</summary>
    Task<IReadOnlyList<SourceRepository>> ListWithLegacyTokenAsync(CancellationToken ct);

    /// <summary>Another repository of the workspace has this normalized URL.</summary>
    Task<bool> NormalizedUrlExistsAsync(Guid workspaceId, string normalizedUrl, Guid? exceptRepositoryId, CancellationToken ct);
}
