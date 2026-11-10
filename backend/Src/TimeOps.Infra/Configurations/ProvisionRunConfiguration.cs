using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class ProvisionRunConfiguration : IEntityTypeConfiguration<ProvisionRun>
{
    public const string TableName = "provision_runs";
    public const string ActiveServerIndex = "ux_provision_runs_active_server";
    private const string ActiveFilter = "status IN ('queued', 'running')";

    public void Configure(EntityTypeBuilder<ProvisionRun> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasAlternateKey(r => new { r.WorkspaceId, r.Id });

        builder.Property(r => r.ServerName).HasMaxLength(ProvisionRun.ServerNameMaxLength);
        builder.Property(r => r.ServerHost).HasMaxLength(ProvisionRun.ServerHostMaxLength);
        builder.Property(r => r.Profile).HasMaxLength(ProvisionRun.ProfileMaxLength);
        builder.Property(r => r.ProfileHash).HasMaxLength(ProvisionRun.ProfileHashMaxLength);
        builder.Property(r => r.InputsJson).HasMaxLength(ProvisionRun.InputsJsonMaxLength);
        builder.Property(r => r.Status).HasSnakeCaseConversion();
        builder.Property(r => r.TriggeredBy).HasMaxLength(ProvisionRun.TriggeredByMaxLength);
        builder.Property(r => r.OwnerId).HasMaxLength(ProvisionRun.OwnerIdMaxLength);
        builder.Property(r => r.ErrorMessage).HasMaxLength(ProvisionRun.ErrorMessageMaxLength);
        builder.Property(r => r.ProfileYaml).HasMaxLength(ProvisionRun.ProfileYamlMaxLength);
        builder.Property(r => r.SourceTemplate).HasMaxLength(ProvisionRun.SourceTemplateMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(r => r.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Runs page, newest first.
        builder.HasIndex(r => new { r.WorkspaceId, r.QueuedAt });
        // One active run per server (partial unique index; same SQL on SQLite and Postgres).
        builder.HasIndex(r => r.ServerId).IsUnique().HasFilter(ActiveFilter).HasDatabaseName(ActiveServerIndex);
        // Worker: expired leases, queued backlog.
        builder.HasIndex(r => new { r.Status, r.LeaseExpiresAt });
    }
}

public sealed class ProvisionRunStepConfiguration : IEntityTypeConfiguration<ProvisionRunStep>
{
    public const string TableName = "provision_run_steps";

    public void Configure(EntityTypeBuilder<ProvisionRunStep> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.StepKey).HasMaxLength(ProvisionRunStep.StepKeyMaxLength);
        builder.Property(s => s.Name).HasMaxLength(ProvisionRunStep.NameMaxLength);
        builder.Property(s => s.Status).HasMaxLength(ProvisionRunStep.StatusMaxLength);
        builder.Property(s => s.Message).HasMaxLength(ProvisionRunStep.MessageMaxLength);

        builder.HasOne<ProvisionRun>().WithMany()
            .HasForeignKey(s => new { s.WorkspaceId, s.RunId })
            .HasPrincipalKey(r => new { r.WorkspaceId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        // Step list of a run (and the FK index).
        builder.HasIndex(s => new { s.WorkspaceId, s.RunId, s.Sequence });
    }
}

public sealed class ProvisionRunLogConfiguration : IEntityTypeConfiguration<ProvisionRunLog>
{
    public const string TableName = "provision_run_logs";

    public void Configure(EntityTypeBuilder<ProvisionRunLog> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Content).HasMaxLength(ProvisionRunLog.ContentMaxLength);

        builder.HasOne<ProvisionRun>().WithMany()
            .HasForeignKey(l => new { l.WorkspaceId, l.RunId })
            .HasPrincipalKey(r => new { r.WorkspaceId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        // Ordered replay and afterSeq paging (and the FK index).
        builder.HasIndex(l => new { l.WorkspaceId, l.RunId, l.SeqFrom }).IsUnique();
    }
}
