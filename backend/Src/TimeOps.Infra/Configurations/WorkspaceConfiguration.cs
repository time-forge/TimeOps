using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class WorkspaceConfiguration : IEntityTypeConfiguration<Workspace>
{
    public const string TableName = "workspaces";

    public void Configure(EntityTypeBuilder<Workspace> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).ValueGeneratedNever();

        builder.Property(w => w.Name).HasMaxLength(Workspace.NameMaxLength).IsRequired();
        builder.Property(w => w.Slug).HasMaxLength(Workspace.SlugMaxLength).IsRequired();
        builder.Property(w => w.Description).HasMaxLength(Workspace.DescriptionMaxLength);

        // Lookup by slug; protects the default-workspace seed against concurrent starts.
        builder.HasIndex(w => w.Slug).IsUnique();
    }
}
