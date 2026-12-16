namespace TimeOps.Contracts.RolePermissions;

/// <param name="IsSystem">Ships with TimeOps: cannot be renamed or deleted.</param>
/// <param name="HoldsEveryPermission">An admin role: its permissions cannot be changed.</param>
/// <param name="IsWorkspaceRole">Can be given to a user in a workspace; false for the system admin role.</param>
/// <param name="UserCount">Users holding it, in any workspace.</param>
public sealed record RoleResponse(Guid Id, string Name, bool IsSystem, bool HoldsEveryPermission, bool IsWorkspaceRole, int UserCount);

/// <summary>A new role; it may only read until permissions are granted.</summary>
public sealed record CreateRoleRequest(string Name);

public sealed record UpdateRoleRequest(string Name);

/// <param name="Permissions">What the role may do in every workspace, as <c>feature.action</c>.</param>
/// <param name="Available">Every permission there is.</param>
public sealed record RolePermissionsResponse(IReadOnlyList<string> Permissions, IReadOnlyList<string> Available);

/// <summary>Replaces every permission the role has; an empty list leaves reading only.</summary>
public sealed record UpdateRolePermissionsRequest(IReadOnlyList<string> Permissions);
