using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>Identity roles: the system roles (<see cref="Roles.System"/>) and the ones system admins add.</summary>
public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable(IdentityTables.Roles);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.Name).HasMaxLength(Role.NameMaxLength);
        builder.Property(r => r.NormalizedName).HasMaxLength(Role.NameMaxLength);
        builder.Property(r => r.ConcurrencyStamp).HasMaxLength(User.StampMaxLength);

        // Rows with fixed ids: workspace_members and role_permissions point at them.
        builder.HasData(WorkspaceRoles.All.Select(name => new
        {
            Id = WorkspaceRoles.IdOf(name),
            Name = name,
            NormalizedName = name.ToUpperInvariant(),
            ConcurrencyStamp = WorkspaceRoles.IdOf(name).ToString(),
        }));
    }
}
