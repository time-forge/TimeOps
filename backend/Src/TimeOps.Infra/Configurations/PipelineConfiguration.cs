using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class PipelineConfiguration : IEntityTypeConfiguration<Pipeline>
{
    public const string TableName = "pipelines";

    public void Configure(EntityTypeBuilder<Pipeline> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.HasAlternateKey(p => new { p.WorkspaceId, p.Id });

        builder.Property(p => p.Name).HasMaxLength(Pipeline.NameMaxLength);
        builder.Property(p => p.Yaml).HasMaxLength(Pipeline.YamlMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(p => p.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // Name uniqueness per workspace; also the list (ordered by name) and the FK index.
        builder.HasIndex(p => new { p.WorkspaceId, p.Name }).IsUnique();
    }
}

public sealed class PipelineRunConfiguration : IEntityTypeConfiguration<PipelineRun>
{
    public const string TableName = "pipeline_runs";
    public const string ActiveIndex = "ux_pipeline_runs_active";
    private const string ActiveFilter = "status IN ('queued', 'running')";

    public void Configure(EntityTypeBuilder<PipelineRun> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasAlternateKey(r => new { r.WorkspaceId, r.Id });

        builder.Property(r => r.PipelineName).HasMaxLength(Pipeline.NameMaxLength);
        builder.Property(r => r.Tag).HasMaxLength(PipelineRun.TagMaxLength);
        builder.Property(r => r.Yaml).HasMaxLength(Pipeline.YamlMaxLength);
        builder.Property(r => r.DockerHostName).HasMaxLength(PipelineRun.HostNameMaxLength);
        builder.Property(r => r.CommitsJson).HasMaxLength(PipelineRun.CommitsJsonMaxLength);
        builder.Property(r => r.ApprovedEnvironmentsJson).HasMaxLength(PipelineRun.ApprovedEnvironmentsJsonMaxLength);
        builder.Property(r => r.Status).HasSnakeCaseConversion();
        builder.Property(r => r.TriggeredBy).HasMaxLength(PipelineRun.TriggeredByMaxLength);
        builder.Property(r => r.OwnerId).HasMaxLength(PipelineRun.OwnerIdMaxLength);
        builder.Property(r => r.ErrorMessage).HasMaxLength(PipelineRun.ErrorMessageMaxLength);

        // The host and the repositories have no FK: history survives their deletion (names are snapshots).
        builder.HasOne<Pipeline>().WithMany()
            .HasForeignKey(r => new { r.WorkspaceId, r.PipelineId })
            .HasPrincipalKey(p => new { p.WorkspaceId, p.Id })
            .OnDelete(DeleteBehavior.Cascade);
        // Numbers never repeat; also the run list of a pipeline (newest first), its last run, and the FK index.
        builder.HasIndex(r => new { r.WorkspaceId, r.PipelineId, r.Number }).IsUnique();
        // One active run per pipeline (partial unique index; same SQL on SQLite and Postgres).
        builder.HasIndex(r => r.PipelineId).IsUnique().HasFilter(ActiveFilter).HasDatabaseName(ActiveIndex);
        // Worker: expired leases, queued backlog.
        builder.HasIndex(r => new { r.Status, r.LeaseExpiresAt });
    }
}

public sealed class PipelineRunStepConfiguration : IEntityTypeConfiguration<PipelineRunStep>
{
    public const string TableName = "pipeline_run_steps";

    public void Configure(EntityTypeBuilder<PipelineRunStep> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Name).HasMaxLength(PipelineRunStep.NameMaxLength);
        builder.Property(s => s.Type).HasMaxLength(PipelineRunStep.TypeMaxLength);
        builder.Property(s => s.Status).HasSnakeCaseConversion();
        builder.Property(s => s.Message).HasMaxLength(PipelineRunStep.MessageMaxLength);
        builder.Property(s => s.ChildrenJson).HasMaxLength(PipelineRunStep.ChildrenJsonMaxLength);
        builder.Ignore(s => s.IsEnded);

        builder.HasOne<PipelineRun>().WithMany()
            .HasForeignKey(s => new { s.WorkspaceId, s.RunId })
            .HasPrincipalKey(r => new { r.WorkspaceId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        // Step list of a run (and the FK index).
        builder.HasIndex(s => new { s.WorkspaceId, s.RunId, s.Sequence }).IsUnique();
    }
}
