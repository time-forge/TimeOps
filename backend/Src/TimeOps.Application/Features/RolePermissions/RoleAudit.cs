using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.RolePermissions;

/// <summary>Audit entries of roles (installation-level: no workspace).</summary>
public static class RoleAudit
{
    public const string TargetType = "Role";

    /// <summary>Detail keys (stable: stored and filtered on).</summary>
    public static class Details
    {
        public const string Granted = "granted";
        public const string Removed = "removed";
        public const string PreviousName = "previousName";
    }

    public static AuditEntry Created(Role role) => Entry(AuditActions.RoleCreate, role, null);

    public static AuditEntry Renamed(Role role, string previousName) =>
        Entry(AuditActions.RoleUpdate, role, new Dictionary<string, object?> { [Details.PreviousName] = previousName });

    public static AuditEntry Deleted(Role role) => Entry(AuditActions.RoleDelete, role, null);

    public static AuditEntry PermissionsUpdated(Role role, IReadOnlyList<string> granted, IReadOnlyList<string> removed) =>
        Entry(AuditActions.RolePermissionsUpdate, role, new Dictionary<string, object?>
        {
            [Details.Granted] = granted,
            [Details.Removed] = removed,
        });

    private static AuditEntry Entry(string action, Role role, Dictionary<string, object?>? details) =>
        new(null, AuditCategory.Auth, action, AuditOutcome.Succeeded, TargetType, role.Id.ToString(), role.Name!, null, details);
}
