using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class BuildRunConfiguration : IEntityTypeConfiguration<BuildRun>
{
    public const string TableName = "build_runs";
    public const string ActiveHostIndex = "ux_build_runs_active_host";
    private const string ActiveFilter = "status IN ('queued', 'running')";

    public void Configure(EntityTypeBuilder<BuildRun> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasAlternateKey(r => new { r.WorkspaceId, r.Id });

        builder.Property(r => r.SourceKind).HasSnakeCaseConversion();
        builder.Property(r => r.BuildMethod).HasSnakeCaseConversion();
        builder.Property(r => r.RepositoryName).HasMaxLength(BuildRun.NameMaxLength);
        builder.Property(r => r.Revision).HasMaxLength(BuildRun.RevisionMaxLength);
        builder.Property(r => r.SourcePath).HasMaxLength(BuildRun.PathMaxLength);
        builder.Property(r => r.DockerHostName).HasMaxLength(BuildRun.NameMaxLength);
        builder.Property(r => r.DockerfilePath).HasMaxLength(BuildRun.RelativePathMaxLength);
        builder.Property(r => r.ContextPath).HasMaxLength(BuildRun.RelativePathMaxLength);
        builder.Property(r => r.ImageName).HasMaxLength(BuildRun.ImageNameMaxLength);
        builder.Property(r => r.ImageTag).HasMaxLength(BuildRun.ImageTagMaxLength);
        builder.Property(r => r.BuiltTag).HasMaxLength(BuildRun.ImageTagMaxLength);
        builder.Property(r => r.CommitSha).HasMaxLength(BuildRun.ShaMaxLength);
        builder.Property(r => r.ImageId).HasMaxLength(BuildRun.ImageIdMaxLength);
        builder.Property(r => r.Status).HasSnakeCaseConversion();
        builder.Property(r => r.TriggeredBy).HasMaxLength(BuildRun.TriggeredByMaxLength);
        builder.Property(r => r.OwnerId).HasMaxLength(BuildRun.OwnerIdMaxLength);
        builder.Property(r => r.ErrorMessage).HasMaxLength(BuildRun.ErrorMessageMaxLength);
        builder.Property(r => r.StepsJson).HasMaxLength(BuildRun.StepsJsonMaxLength);

        // Tenant only. No FK to the repository or the host: history survives their deletion (names are snapshots) and
        // the Builds tables do not depend on those features' tables (spec 2026-12-12-builds-design "Data").
        builder.HasOne<Workspace>().WithMany().HasForeignKey(r => r.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Builds page, newest first.
        builder.HasIndex(r => new { r.WorkspaceId, r.QueuedAt });
        // Builds of one repository.
        builder.HasIndex(r => new { r.WorkspaceId, r.RepositoryId, r.QueuedAt });
        // Builds on one Docker host (the build holding a busy host).
        builder.HasIndex(r => new { r.WorkspaceId, r.DockerHostId, r.QueuedAt });
        // One active build per host (partial unique index; same SQL on SQLite and Postgres).
        builder.HasIndex(r => r.DockerHostId).IsUnique().HasFilter(ActiveFilter).HasDatabaseName(ActiveHostIndex);
        // Worker: expired leases, queued backlog.
        builder.HasIndex(r => new { r.Status, r.LeaseExpiresAt });
    }
}

public sealed class BuildRunLogConfiguration : IEntityTypeConfiguration<BuildRunLog>
{
    public const string TableName = "build_run_logs";

    public void Configure(EntityTypeBuilder<BuildRunLog> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Content).HasMaxLength(BuildRunLog.ContentMaxLength);

        builder.HasOne<BuildRun>().WithMany()
            .HasForeignKey(l => new { l.WorkspaceId, l.RunId })
            .HasPrincipalKey(r => new { r.WorkspaceId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        // Ordered replay and afterSeq paging (and the FK index).
        builder.HasIndex(l => new { l.WorkspaceId, l.RunId, l.SeqFrom }).IsUnique();
    }
}
