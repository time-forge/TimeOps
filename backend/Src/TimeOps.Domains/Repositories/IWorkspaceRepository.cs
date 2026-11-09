using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// Repository of the Workspace aggregate (domain port, implemented in TimeOps.Infra/Repos). Workspace is the tenant
/// root, so its methods take the workspace id itself instead of a parent workspace id. Returns entities or primitives
/// only (the Domain does not know Contracts); services map to responses.
/// </summary>
public interface IWorkspaceRepository : IRepository<Workspace>
{
    /// <summary>Tracked entity for updates; null when it does not exist.</summary>
    Task<Workspace?> FindAsync(Guid workspaceId, CancellationToken ct);

    Task<IReadOnlyList<Workspace>> ListAsync(CancellationToken ct);

    /// <summary>True when another workspace (not <paramref name="exceptWorkspaceId"/>) already uses the slug.</summary>
    Task<bool> SlugExistsAsync(string slug, Guid? exceptWorkspaceId, CancellationToken ct);

    /// <summary>Slugs equal to <paramref name="baseSlug"/> or starting with "<paramref name="baseSlug"/>-".</summary>
    Task<IReadOnlyList<string>> ListSlugsLikeAsync(string baseSlug, CancellationToken ct);

    Task<bool> AnyAsync(CancellationToken ct);

    Task<int> CountAsync(CancellationToken ct);
}
