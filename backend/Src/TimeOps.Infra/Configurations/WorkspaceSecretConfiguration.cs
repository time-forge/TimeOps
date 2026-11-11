using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class WorkspaceSecretConfiguration : IEntityTypeConfiguration<WorkspaceSecret>
{
    public const string TableName = "workspace_secrets";

    public void Configure(EntityTypeBuilder<WorkspaceSecret> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.HasAlternateKey(s => new { s.WorkspaceId, s.Id });

        builder.Property(s => s.Name).HasMaxLength(WorkspaceSecret.NameMaxLength);
        builder.Property(s => s.Description).HasMaxLength(WorkspaceSecret.DescriptionMaxLength);
        builder.Property(s => s.ValueCiphertext).HasMaxLength(WorkspaceSecret.ValueCiphertextMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(s => s.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Names are stored canonical (UPPER_SNAKE_CASE): one secret per name in a workspace; also the list order.
        builder.HasIndex(s => new { s.WorkspaceId, s.Name }).IsUnique();
    }
}

public sealed class SecretApplyItemConfiguration : IEntityTypeConfiguration<SecretApplyItem>
{
    public const string TableName = "secret_apply_items";

    public void Configure(EntityTypeBuilder<SecretApplyItem> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Status).HasSnakeCaseConversion();
        builder.Property(i => i.Reason).HasMaxLength(SecretApplyItem.ReasonMaxLength);

        // Items follow their secret; the application and run are plain ids (an item outliving its app is skipped).
        builder.HasOne<WorkspaceSecret>().WithMany()
            .HasForeignKey(i => new { i.WorkspaceId, i.SecretId })
            .HasPrincipalKey(s => new { s.WorkspaceId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // The sequencer: pending items per cluster in order.
        builder.HasIndex(i => new { i.Status, i.ClusterId, i.Order });
    }
}
