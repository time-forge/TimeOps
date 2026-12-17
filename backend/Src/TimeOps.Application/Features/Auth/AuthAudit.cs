using TimeOps.Application.Services;
using TimeOps.Contracts.Users;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Auth;

/// <summary>Audit entries of users (installation-level: no workspace).</summary>
public static class AuthAudit
{
    public const string TargetType = "User";

    /// <summary>Detail keys (stable: stored and filtered on).</summary>
    public static class Details
    {
        public const string Via = "via";
        public const string ViaCommandLine = "command-line";
        public const string SystemAdmin = "systemAdmin";
        public const string Workspaces = "workspaces";
    }

    public static AuditEntry UserCreated(User user, bool isSystemAdmin, IReadOnlyList<UserWorkspaceRoleResponse> roles) =>
        WithRoles(AuditActions.UserCreate, user, isSystemAdmin, roles);

    public static AuditEntry UserRolesUpdated(User user, bool isSystemAdmin, IReadOnlyList<UserWorkspaceRoleResponse> roles) =>
        WithRoles(AuditActions.UserRolesUpdate, user, isSystemAdmin, roles);

    private static AuditEntry WithRoles(string action, User user, bool isSystemAdmin, IReadOnlyList<UserWorkspaceRoleResponse> roles) =>
        new(null, AuditCategory.Auth, action, AuditOutcome.Succeeded, TargetType, user.Id.ToString(),
            user.Email ?? user.Id.ToString(), null, new Dictionary<string, object?>
            {
                [Details.SystemAdmin] = isSystemAdmin,
                [Details.Workspaces] = roles.Select(r => $"{r.WorkspaceId}:{r.Role}").ToList(),
            });

    public static AuditEntry PasswordChanged(User user) => Plain(AuditActions.UserPasswordChange, user);

    public static AuditEntry TwoFactorEnabled(User user) => Plain(AuditActions.UserTwoFactorEnable, user);

    public static AuditEntry TwoFactorDisabled(User user) => Plain(AuditActions.UserTwoFactorDisable, user);

    public static AuditEntry TwoFactorReset(User user) => Plain(AuditActions.UserTwoFactorReset, user);

    public static AuditEntry RecoveryCodesCreated(User user) => Plain(AuditActions.UserRecoveryCodesCreate, user);

    public static AuditEntry RecoveryCodeUsed(User user) => Plain(AuditActions.UserRecoveryCodeUse, user);

    public static AuditEntry UserLocked(User user) => Plain(AuditActions.UserLock, user);

    public static AuditEntry UserUnlocked(User user) => Plain(AuditActions.UserUnlock, user);

    public static AuditEntry UserDeleted(User user) => Plain(AuditActions.UserDelete, user);

    private static AuditEntry Plain(string action, User user) =>
        new(null, AuditCategory.Auth, action, AuditOutcome.Succeeded, TargetType, user.Id.ToString(),
            user.Email ?? user.Id.ToString(), null, null);

    public static AuditEntry PasswordReset(User user) =>
        new(null, AuditCategory.Auth, AuditActions.UserPasswordReset, AuditOutcome.Succeeded, TargetType, user.Id.ToString(),
            user.Email ?? user.Id.ToString(), null, new Dictionary<string, object?> { [Details.Via] = Details.ViaCommandLine });
}
