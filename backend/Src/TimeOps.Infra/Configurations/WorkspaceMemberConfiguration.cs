using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class WorkspaceMemberConfiguration : IEntityTypeConfiguration<WorkspaceMember>
{
    public const string TableName = "workspace_members";
    public const string RoleConstraint = "ck_workspace_members_role";

    /// <summary>Named like the Identity tables' keys (<c>IdentityTables.ApplyNaming</c>), not after the CLR default.</summary>
    public const string UserForeignKeyName = "fk_workspace_members_users_user_id";

    /// <summary>Portable SQL (SQLite and Postgres).</summary>
    private static readonly string RoleSql = $"role IN ({string.Join(", ", WorkspaceRoles.All.Select(r => $"'{r}'"))})";

    public void Configure(EntityTypeBuilder<WorkspaceMember> builder)
    {
        builder.ToTable(TableName, t => t.HasCheckConstraint(RoleConstraint, RoleSql));
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Role).HasMaxLength(WorkspaceRoles.MaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(m => m.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(m => m.UserId).HasConstraintName(UserForeignKeyName)
            .OnDelete(DeleteBehavior.Cascade);

        // One role per user and workspace; the role lookup, a workspace's members and the workspace FK.
        builder.HasIndex(m => new { m.WorkspaceId, m.UserId }).IsUnique();
        // FK; a user's workspaces.
        builder.HasIndex(m => m.UserId);
    }
}
