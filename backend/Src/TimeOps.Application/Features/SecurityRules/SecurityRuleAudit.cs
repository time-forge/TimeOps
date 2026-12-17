using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.SecurityRules;

/// <summary>Audit entries of security rules (installation-level: no workspace).</summary>
public static class SecurityRuleAudit
{
    public const string TargetType = "SecurityRule";

    /// <summary>Detail key (stable): the names of the changed fields, never their values.</summary>
    private const string FieldsDetail = "fields";

    public static AuditEntry Created(SecurityRule rule) => Entry(AuditActions.SecurityRuleCreate, rule, null);

    public static AuditEntry Updated(SecurityRule rule, IReadOnlyList<string> fields) =>
        Entry(AuditActions.SecurityRuleUpdate, rule, new Dictionary<string, object?> { [FieldsDetail] = fields });

    public static AuditEntry Deleted(SecurityRule rule) => Entry(AuditActions.SecurityRuleDelete, rule, null);

    private static AuditEntry Entry(string action, SecurityRule rule, Dictionary<string, object?>? details) =>
        new(null, AuditCategory.Settings, action, AuditOutcome.Succeeded, TargetType, rule.Id.ToString(), rule.Name, null, details);
}
