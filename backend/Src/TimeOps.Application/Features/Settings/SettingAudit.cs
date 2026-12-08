using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Settings;

/// <summary>Audit entries of settings (category <c>settings</c>); details name the changed fields, never their values.</summary>
public static class SettingAudit
{
    public const string TargetType = "Setting";
    public const string FieldsDetail = "fields";

    public static AuditEntry Updated(Setting setting, IReadOnlyList<string> fields) =>
        new(setting.WorkspaceId, AuditCategory.Settings, AuditActions.SettingsUpdate, AuditOutcome.Succeeded, TargetType, setting.Key,
            setting.Key, null, new Dictionary<string, object?> { [FieldsDetail] = fields });
}
