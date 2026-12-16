using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A user's role in one workspace (at most one row per user and workspace). System admins have no row: they are
/// admins everywhere. Spec: <c>docs/superpowers/specs/2026-12-15-workspace-members-design.md</c>.
/// </summary>
public sealed class WorkspaceMember : AggregateRoot
{
    public WorkspaceMember(Guid workspaceId, Guid userId, Guid roleId, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (userId == Guid.Empty) throw new ArgumentException("User id is required.", nameof(userId));
        if (roleId == Guid.Empty) throw new ArgumentException("Role id is required.", nameof(roleId));

        WorkspaceId = workspaceId;
        UserId = userId;
        RoleId = roleId;
    }

    private WorkspaceMember()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>A <see cref="Role"/> with <see cref="Role.IsWorkspaceRole"/>.</summary>
    public Guid RoleId { get; private set; }

    public void ChangeRole(Guid roleId, string updatedBy, DateTime now)
    {
        if (roleId == Guid.Empty) throw new ArgumentException("Role id is required.", nameof(roleId));
        RoleId = roleId;
        SetUpdatedBy(updatedBy, now);
    }
}
