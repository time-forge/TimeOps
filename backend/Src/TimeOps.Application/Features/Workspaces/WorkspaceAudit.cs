using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Workspaces;

/// <summary>
/// Audit entries of workspaces. Create and update go to the workspace's own trail (its Audit log page); delete is
/// installation-level, because that trail can no longer be opened. Details name things; the description is only named as
/// changed, never copied.
/// </summary>
public static class WorkspaceAudit
{
    public const string TargetType = "Workspace";

    /// <summary>Detail keys (stable: stored and filtered on).</summary>
    public static class Details
    {
        public const string Slug = "slug";
        public const string Changed = "changed";
        public const string PreviousName = "previousName";
        public const string PreviousSlug = "previousSlug";
    }

    /// <summary>Field names in <see cref="Details.Changed"/>.</summary>
    public static class Fields
    {
        public const string Name = "name";
        public const string Slug = "slug";
        public const string Description = "description";
    }

    public static AuditEntry Created(Workspace workspace) =>
        new(workspace.Id, AuditCategory.Workspace, AuditActions.WorkspaceCreate, AuditOutcome.Succeeded, TargetType,
            workspace.Id.ToString(), workspace.Name, null, new Dictionary<string, object?> { [Details.Slug] = workspace.Slug });

    /// <summary>Null when nothing changed: an unchanged save is not audited.</summary>
    public static AuditEntry? Updated(Workspace workspace, string previousName, string previousSlug, string? previousDescription)
    {
        var changed = new List<string>();
        if (workspace.Name != previousName) changed.Add(Fields.Name);
        if (workspace.Slug != previousSlug) changed.Add(Fields.Slug);
        if (workspace.Description != previousDescription) changed.Add(Fields.Description);
        if (changed.Count == 0) return null;

        var details = new Dictionary<string, object?> { [Details.Changed] = changed, [Details.Slug] = workspace.Slug };
        if (changed.Contains(Fields.Name)) details[Details.PreviousName] = previousName;
        if (changed.Contains(Fields.Slug)) details[Details.PreviousSlug] = previousSlug;
        return new(workspace.Id, AuditCategory.Workspace, AuditActions.WorkspaceUpdate, AuditOutcome.Succeeded, TargetType,
            workspace.Id.ToString(), workspace.Name, null, details);
    }

    public static AuditEntry Deleted(Workspace workspace) =>
        new(null, AuditCategory.Workspace, AuditActions.WorkspaceDelete, AuditOutcome.Succeeded, TargetType,
            workspace.Id.ToString(), workspace.Name, null, new Dictionary<string, object?> { [Details.Slug] = workspace.Slug });
}
