using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Workspace secrets and the applies they trigger after a value change.</summary>
public interface IWorkspaceSecretRepository : IRepository<WorkspaceSecret>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<WorkspaceSecret?> FindAsync(Guid workspaceId, Guid secretId, CancellationToken ct);

    /// <summary>By canonical name; tracked.</summary>
    Task<WorkspaceSecret?> FindByNameAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>Ordered by name; no tracking.</summary>
    Task<IReadOnlyList<WorkspaceSecret>> ListAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The secrets among <paramref name="names"/> that exist; no tracking.</summary>
    Task<IReadOnlyList<WorkspaceSecret>> ListByNamesAsync(Guid workspaceId, IReadOnlyCollection<string> names, CancellationToken ct);

    void AddApplyItem(SecretApplyItem item);

    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<SecretApplyItem?> FindApplyItemAsync(Guid workspaceId, Guid itemId, CancellationToken ct);

    // Sequencer (all workspaces; each item carries its workspace id):

    /// <summary>Clusters that have pending items.</summary>
    Task<IReadOnlyList<Guid>> ListPendingApplyClusterIdsAsync(CancellationToken ct);

    /// <summary>The cluster's next pending item (oldest request first, then request order); tracked.</summary>
    Task<SecretApplyItem?> FindNextPendingApplyItemAsync(Guid clusterId, CancellationToken ct);
}
