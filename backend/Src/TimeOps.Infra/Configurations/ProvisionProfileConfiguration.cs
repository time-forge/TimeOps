using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class ProvisionProfileConfiguration : IEntityTypeConfiguration<ProvisionProfile>
{
    public const string TableName = "provision_profiles";

    public void Configure(EntityTypeBuilder<ProvisionProfile> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasAlternateKey(p => new { p.WorkspaceId, p.Id });

        builder.Property(p => p.Name).HasMaxLength(ProvisionProfile.NameMaxLength);
        builder.Property(p => p.Description).HasMaxLength(ProvisionProfile.DescriptionMaxLength);
        builder.Property(p => p.Yaml).HasMaxLength(ProvisionProfile.YamlMaxLength);
        builder.Property(p => p.ContentHash).HasMaxLength(ProvisionProfile.ContentHashMaxLength);
        builder.Property(p => p.SourceTemplate).HasMaxLength(ProvisionProfile.SourceTemplateMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(p => p.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Name uniqueness per workspace; also the profile list (ordered by name) and the FK index.
        builder.HasIndex(p => new { p.WorkspaceId, p.Name }).IsUnique();
    }
}
