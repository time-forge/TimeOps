namespace TimeOps.Domains.Entities;

/// <summary>
/// A permission granted to a role, in every workspace where someone has that role. <see cref="WorkspaceRoles.Admin"/> and
/// <see cref="Roles.SystemAdmin"/> have no rows: they hold every permission, so nobody can lock the admins out.
/// </summary>
public sealed class RolePermission
{
    public RolePermission(Guid roleId, string permission)
    {
        if (roleId == Guid.Empty) throw new ArgumentException("Role id is required.", nameof(roleId));
        if (!Permissions.IsKnown(permission)) throw new ArgumentException($"'{permission}' is not a permission.", nameof(permission));

        RoleId = roleId;
        Permission = permission;
    }

    private RolePermission()
    {
    }

    public Guid RoleId { get; private set; }

    /// <summary>One of <see cref="Permissions"/>.</summary>
    public string Permission { get; private set; } = null!;
}
