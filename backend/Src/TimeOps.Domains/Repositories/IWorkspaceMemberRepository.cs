using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Members of workspaces. Who may do what is decided by <c>IWorkspaceAccessService</c>, not from these rows alone.</summary>
public interface IWorkspaceMemberRepository : IRepository<WorkspaceMember>
{
    /// <summary>The user's role in each of these workspaces; a workspace the user is not a member of is missing.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ListRolesAsync(Guid userId, IReadOnlyCollection<Guid> workspaceIds, CancellationToken ct);

    /// <summary>Tracked (to change the user's roles), every workspace.</summary>
    Task<IReadOnlyList<WorkspaceMember>> ListForUserAsync(Guid userId, CancellationToken ct);

    /// <summary>Every member of every workspace (the system admins' Users page).</summary>
    Task<IReadOnlyList<WorkspaceMember>> ListAllAsync(CancellationToken ct);
}
