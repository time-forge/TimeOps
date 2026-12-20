using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Workspace variables (the applies they trigger are items of <see cref="IWorkspaceSecretRepository"/>).</summary>
public interface IWorkspaceVariableRepository : IRepository<WorkspaceVariable>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<WorkspaceVariable?> FindAsync(Guid workspaceId, Guid variableId, CancellationToken ct);

    /// <summary>By canonical name in a group; tracked.</summary>
    Task<WorkspaceVariable?> FindByNameAsync(Guid workspaceId, Guid groupId, string name, CancellationToken ct);

    /// <summary>Ordered by name; no tracking.</summary>
    Task<IReadOnlyList<WorkspaceVariable>> ListAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The variables named <paramref name="names"/> in the given groups (every group holding a name); no tracking.</summary>
    Task<IReadOnlyList<WorkspaceVariable>> ListInGroupsAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, IReadOnlyCollection<string> names,
        CancellationToken ct);

    /// <summary>Every variable of the given groups; no tracking.</summary>
    Task<IReadOnlyList<WorkspaceVariable>> ListByGroupsAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, CancellationToken ct);

    /// <summary>Variable count per group (groups without variables are absent).</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountByGroupAsync(Guid workspaceId, CancellationToken ct);
}
