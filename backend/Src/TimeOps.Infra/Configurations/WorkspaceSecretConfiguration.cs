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
        // A group with secrets cannot be deleted: SecretGroupService answers 409 SECRET_GROUP_NOT_EMPTY. The database
        // cascades only for workspace deletion (Postgres checks NO ACTION before the secrets' own cascade).
        builder.HasOne<SecretGroup>().WithMany()
            .HasForeignKey(s => new { s.WorkspaceId, s.GroupId })
            .HasPrincipalKey(g => new { g.WorkspaceId, g.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Names are stored canonical (UPPER_SNAKE_CASE): one secret per name in a group; also the group FK and the
        // lookup of names in attached groups.
        builder.HasIndex(s => new { s.WorkspaceId, s.GroupId, s.Name }).IsUnique();
        // The list order (by name across groups) and "which groups hold this name".
        builder.HasIndex(s => new { s.WorkspaceId, s.Name });
    }
}

public sealed class SecretApplyItemConfiguration : IEntityTypeConfiguration<SecretApplyItem>
{
    public const string TableName = "secret_apply_items";
    public const string OneSourceConstraint = "ck_secret_apply_items_one_source";
    /// <summary>Portable SQL (SQLite and Postgres): exactly one of the source columns is set.</summary>
    private const string OneSourceSql = "(secret_id IS NULL) <> (variable_id IS NULL)";

    public void Configure(EntityTypeBuilder<SecretApplyItem> builder)
    {
        builder.ToTable(TableName, t => t.HasCheckConstraint(OneSourceConstraint, OneSourceSql));
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Status).HasSnakeCaseConversion();
        builder.Property(i => i.Reason).HasMaxLength(SecretApplyItem.ReasonMaxLength);

        // Items follow their secret or variable; the application and run are plain ids (an item outliving its app is skipped).
        builder.HasOne<WorkspaceSecret>().WithMany()
            .HasForeignKey(i => new { i.WorkspaceId, i.SecretId })
            .HasPrincipalKey(s => new { s.WorkspaceId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<WorkspaceVariable>().WithMany()
            .HasForeignKey(i => new { i.WorkspaceId, i.VariableId })
            .HasPrincipalKey(v => new { v.WorkspaceId, v.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // The sequencer: pending items per cluster in order.
        builder.HasIndex(i => new { i.Status, i.ClusterId, i.Order });
    }
}
