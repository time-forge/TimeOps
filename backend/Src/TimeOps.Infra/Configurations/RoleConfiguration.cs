using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

/// <summary>Identity roles (installation-level, fixed list in <see cref="Roles"/>).</summary>
public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable(IdentityTables.Roles);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.Name).HasMaxLength(Role.NameMaxLength);
        builder.Property(r => r.NormalizedName).HasMaxLength(Role.NameMaxLength);
        builder.Property(r => r.ConcurrencyStamp).HasMaxLength(User.StampMaxLength);
    }
}
