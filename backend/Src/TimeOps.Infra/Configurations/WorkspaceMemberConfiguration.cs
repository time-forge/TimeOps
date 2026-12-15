using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class WorkspaceMemberConfiguration : IEntityTypeConfiguration<WorkspaceMember>
{
    public const string TableName = "workspace_members";

    /// <summary>Named like the Identity tables' keys (<c>IdentityTables.ApplyNaming</c>), not after the CLR default.</summary>
    public const string UserForeignKeyName = "fk_workspace_members_users_user_id";

    public const string RoleForeignKeyName = "fk_workspace_members_roles_role_id";

    public void Configure(EntityTypeBuilder<WorkspaceMember> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Ignore(m => m.Role);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(m => m.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany().HasForeignKey(m => m.UserId).HasConstraintName(UserForeignKeyName)
            .OnDelete(DeleteBehavior.Cascade);
        // A role in use is never deleted: its members would silently lose their access.
        builder.HasOne<Role>().WithMany().HasForeignKey(m => m.RoleId).HasConstraintName(RoleForeignKeyName)
            .OnDelete(DeleteBehavior.Restrict);

        // One role per user and workspace; the role lookup, a workspace's members and the workspace FK.
        builder.HasIndex(m => new { m.WorkspaceId, m.UserId }).IsUnique();
        // FK; a user's workspaces.
        builder.HasIndex(m => m.UserId);
        // FK.
        builder.HasIndex(m => m.RoleId);
    }
}
