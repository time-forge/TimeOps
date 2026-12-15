using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>The default grants are inserted once, by the migration: a grant removed later must not come back.</summary>
public sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public const string TableName = "role_permissions";

    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable(TableName);
        // Also serves the lookup by role and the FK.
        builder.HasKey(p => new { p.RoleId, p.Permission });
        builder.Property(p => p.Permission).HasMaxLength(Permissions.MaxLength);
        builder.HasOne<Role>().WithMany().HasForeignKey(p => p.RoleId).HasConstraintName("fk_role_permissions_roles_role_id")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
