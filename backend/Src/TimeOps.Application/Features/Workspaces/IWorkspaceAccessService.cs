using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Workspaces;

/// <summary>
/// The current user's role in workspaces: the only place that knows a system admin is an admin everywhere. Read from the
/// database on every call, never from the session, so a removed member loses access at once. Not for workers (no user).
/// </summary>
public interface IWorkspaceAccessService
{
    /// <summary>Whether the current user is a system admin; false when nobody is signed in.</summary>
    Task<bool> IsSystemAdminAsync(CancellationToken ct);

    /// <summary>One of <see cref="WorkspaceRoles"/>; null when the user has no role there, or nobody is signed in.</summary>
    Task<string?> GetRoleAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The same for many workspaces; one without a role is missing.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ListRolesAsync(IReadOnlyCollection<Guid> workspaceIds, CancellationToken ct);
}
