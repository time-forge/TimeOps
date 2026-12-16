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
    }

    public static AuditEntry PermissionsUpdated(string role, IReadOnlyList<string> granted, IReadOnlyList<string> removed) =>
        new(null, AuditCategory.Auth, AuditActions.RolePermissionsUpdate, AuditOutcome.Succeeded, TargetType,
            WorkspaceRoles.IdOf(role).ToString(), role, null, new Dictionary<string, object?>
            {
                [Details.Granted] = granted,
                [Details.Removed] = removed,
            });
}
