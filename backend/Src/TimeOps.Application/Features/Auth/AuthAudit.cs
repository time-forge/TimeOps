using TimeOps.Application.Services;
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
    }

    public static AuditEntry PasswordReset(User user) =>
        new(null, AuditCategory.Auth, AuditActions.UserPasswordReset, AuditOutcome.Succeeded, TargetType, user.Id.ToString(),
            user.Email ?? user.Id.ToString(), null, new Dictionary<string, object?> { [Details.Via] = Details.ViaCommandLine });
}
