namespace TimeOps.Contracts.Users;

/// <summary>A user's role in one workspace, by name: "admin", "user" or one a system admin added.</summary>
public sealed record UserWorkspaceRoleRequest(Guid WorkspaceId, string Role);

/// <summary>
/// The roles of a user. Either <see cref="IsSystemAdmin"/> (then no workspaces: a system admin is an admin in every one)
/// or at least one workspace role.
/// </summary>
public interface IUserRolesRequest
{
    bool IsSystemAdmin { get; }

    IReadOnlyList<UserWorkspaceRoleRequest> Workspaces { get; }
}

/// <summary>A new user with the password the system admin typed.</summary>
public sealed record CreateUserRequest(string Email, string Password, bool IsSystemAdmin, IReadOnlyList<UserWorkspaceRoleRequest> Workspaces)
    : IUserRolesRequest;

/// <summary>Replaces every role the user has.</summary>
public sealed record UpdateUserRolesRequest(bool IsSystemAdmin, IReadOnlyList<UserWorkspaceRoleRequest> Workspaces) : IUserRolesRequest;

public sealed record UserWorkspaceRoleResponse(Guid WorkspaceId, string Name, string Role);

/// <param name="LockedAt">Locked by a system admin since then; null when the user may sign in.</param>
/// <param name="TwoFactorEnabled">Sign-in asks for a code of an authenticator app.</param>
public sealed record UserResponse(
    Guid Id,
    string Email,
    bool IsSystemAdmin,
    IReadOnlyList<UserWorkspaceRoleResponse> Workspaces,
    DateTime CreatedAt,
    DateTime? LockedAt,
    bool TwoFactorEnabled);
