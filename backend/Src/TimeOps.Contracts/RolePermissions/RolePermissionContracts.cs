namespace TimeOps.Contracts.RolePermissions;

/// <param name="Permissions">What the role may do in every workspace, as <c>feature.action</c>.</param>
/// <param name="Available">Every permission there is.</param>
public sealed record RolePermissionsResponse(IReadOnlyList<string> Permissions, IReadOnlyList<string> Available);

/// <summary>Replaces every permission the role has; an empty list leaves reading only.</summary>
public sealed record UpdateRolePermissionsRequest(IReadOnlyList<string> Permissions);
