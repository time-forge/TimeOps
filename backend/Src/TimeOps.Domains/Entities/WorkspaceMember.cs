using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>
/// A user's role in one workspace (at most one row per user and workspace). System admins have no row: they are
/// admins everywhere. Spec: <c>docs/superpowers/specs/2026-12-15-workspace-members-design.md</c>.
/// </summary>
public sealed class WorkspaceMember : AggregateRoot
{
    public WorkspaceMember(Guid workspaceId, Guid userId, string role, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (userId == Guid.Empty) throw new ArgumentException("User id is required.", nameof(userId));

        WorkspaceId = workspaceId;
        UserId = userId;
        Role = ValidRole(role);
    }

    private WorkspaceMember()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>One of <see cref="WorkspaceRoles"/>.</summary>
    public string Role { get; private set; } = null!;

    public void ChangeRole(string role, string updatedBy, DateTime now)
    {
        Role = ValidRole(role);
        SetUpdatedBy(updatedBy, now);
    }

    private static string ValidRole(string role) =>
        WorkspaceRoles.All.Contains(role) ? role : throw new ArgumentException($"'{role}' is not a workspace role.", nameof(role));
}
