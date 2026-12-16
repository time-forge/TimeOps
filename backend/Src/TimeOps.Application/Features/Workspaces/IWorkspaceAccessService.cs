using FluentResults;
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

    /// <summary>The name of the role (<see cref="WorkspaceRoles.Admin"/> for a system admin); null when the user has no role there, or nobody is signed in.</summary>
    Task<string?> GetRoleAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>
    /// What the current user may do there (<see cref="Permissions"/>): everything for an admin, the role's grants for
    /// others, empty without a role.
    /// </summary>
    Task<IReadOnlySet<string>> ListPermissionsAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>
    /// For what an endpoint cannot declare because it depends on the request or the data (an uninstall, a Secret's YAML):
    /// <c>WORKSPACE_PERMISSION_REQUIRED</c> unless the current user holds <paramref name="permission"/>. Fails without a user.
    /// </summary>
    Task<Result> RequireAsync(Guid workspaceId, string permission, CancellationToken ct);

    /// <summary>
    /// <see cref="RequireAsync"/> of <see cref="Permissions.Apps.DeployProtected"/> when the environment is protected; null or
    /// unprotected always passes (the endpoint declares <see cref="Permissions.Apps.Deploy"/>).
    /// </summary>
    Task<Result> RequireEnvironmentAsync(Guid workspaceId, Guid? environmentId, CancellationToken ct);

    /// <summary><see cref="GetRoleAsync"/> for many workspaces; one without a role is missing.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ListRolesAsync(IReadOnlyCollection<Guid> workspaceIds, CancellationToken ct);
}
