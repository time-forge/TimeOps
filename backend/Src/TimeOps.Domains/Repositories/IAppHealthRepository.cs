using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

public interface IAppHealthRepository : IRepository<AppHealthRecord>
{
    /// <summary>Tracked; null before the application's first check.</summary>
    Task<AppHealthRecord?> FindAsync(Guid workspaceId, AppHealthKind kind, Guid appId, CancellationToken ct);

    /// <summary>The workspace's records, optionally of one kind and some applications; ordered by app id.</summary>
    Task<IReadOnlyList<AppHealthRecord>> ListAsync(Guid workspaceId, AppHealthKind? kind, IReadOnlyCollection<Guid>? appIds, CancellationToken ct);

    /// <summary>Adds and saves; false when a record for the same application appeared meanwhile (two checks racing).</summary>
    Task<bool> TryAddAsync(AppHealthRecord record, CancellationToken ct);

    Task DeleteAsync(Guid workspaceId, AppHealthKind kind, Guid appId, CancellationToken ct);

    /// <summary>Every record of a kind as (id, workspace id, app id), all workspaces: the health worker's prune.</summary>
    Task<IReadOnlyList<(Guid Id, Guid WorkspaceId, Guid AppId)>> ListKeysAsync(AppHealthKind kind, CancellationToken ct);

    /// <summary>Deletes records by id (the health worker's prune).</summary>
    Task DeleteByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);
}
