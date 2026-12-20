using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class AppConfiguration : IEntityTypeConfiguration<App>
{
    public const string TableName = "applications";

    public void Configure(EntityTypeBuilder<App> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasAlternateKey(a => new { a.WorkspaceId, a.Id });

        builder.Property(a => a.Name).HasMaxLength(App.NameMaxLength);
        builder.Property(a => a.Namespace).HasMaxLength(App.NamespaceMaxLength);
        builder.Property(a => a.SourceType).HasSnakeCaseConversion();
        builder.Property(a => a.RepoUrl).HasMaxLength(App.RepoUrlMaxLength);
        builder.Property(a => a.Chart).HasMaxLength(App.ChartMaxLength);
        builder.Property(a => a.Version).HasMaxLength(App.VersionMaxLength);
        builder.Property(a => a.YamlCiphertext).HasMaxLength(App.SourceCiphertextMaxLength);
        builder.Property(a => a.ValuesCiphertext).HasMaxLength(App.SourceCiphertextMaxLength);
        builder.Property(a => a.InventoryJson).HasMaxLength(App.InventoryMaxLength);
        builder.Property(a => a.SecretRefsJson).HasMaxLength(App.SecretNamesJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(a => a.RenderedSecretRefsJson).HasMaxLength(App.SecretNamesJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(a => a.VariableRefsJson).HasMaxLength(App.SecretNamesJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(a => a.RenderedVariableRefsJson).HasMaxLength(App.SecretNamesJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(a => a.ManagedSecretName).HasMaxLength(App.ManagedSecretNameMaxLength);
        builder.Property(a => a.ManagedSecretKeysJson).HasMaxLength(App.SecretNamesJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(a => a.SourcePath).HasMaxLength(App.SourcePathMaxLength);
        builder.Property(a => a.SourceRevision).HasMaxLength(App.SourceRevisionMaxLength);
        builder.Property(a => a.ValueFilesJson).HasMaxLength(App.ValueFilesJsonMaxLength).HasDefaultValue(App.EmptyList);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(a => a.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // A cluster with applications cannot be deleted: the service answers 409 (CLUSTER_HAS_APPLICATIONS). The key cascades
        // only so that deleting a workspace works on Postgres whatever order it runs the workspace's cascades in.
        builder.HasOne<Cluster>().WithMany()
            .HasForeignKey(a => new { a.WorkspaceId, a.ClusterId })
            .HasPrincipalKey(c => new { c.WorkspaceId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Git source. A repository used by applications cannot be deleted: the service answers 409
        // (SOURCE_REPOSITORY_IN_USE). The key cascades (as every key inside a workspace, .claude/rules/database.md) so that
        // deleting a workspace works on Postgres; the service check is what protects applications.
        builder.HasOne<SourceRepository>().WithMany()
            .HasForeignKey(a => new { a.WorkspaceId, a.SourceRepositoryId })
            .HasPrincipalKey(r => new { r.WorkspaceId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Environment label. Single-column FK with SET NULL, the one exception to composite keys: deleting an environment
        // keeps its applications (decided 2026-11-13) and a composite key cannot null only environment_id. The service
        // checks the environment belongs to the application's workspace.
        builder.HasOne<AppEnvironment>().WithMany()
            .HasForeignKey(a => a.EnvironmentId)
            .HasPrincipalKey(e => e.Id)
            .OnDelete(DeleteBehavior.SetNull);

        // Attached variable groups, always loaded with the application (resolution order); replaced as a whole.
        builder.HasMany(a => a.VariableGroups).WithOne()
            .HasForeignKey(l => new { l.WorkspaceId, l.AppId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(a => a.VariableGroups).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        // One application per name in a cluster namespace; also the cluster filter and the FK index.
        builder.HasIndex(a => new { a.WorkspaceId, a.ClusterId, a.Namespace, a.Name }).IsUnique();
        // Applications filtered by environment; FK index.
        builder.HasIndex(a => new { a.WorkspaceId, a.EnvironmentId });
        // Applications page sorted by name (default order).
        builder.HasIndex(a => new { a.WorkspaceId, a.Name });
        // Applications using a repository (delete check); FK index.
        builder.HasIndex(a => new { a.WorkspaceId, a.SourceRepositoryId });
    }
}

public sealed class AppRunConfiguration : IEntityTypeConfiguration<AppRun>
{
    public const string TableName = "application_runs";
    public const string ActiveClusterIndex = "ux_application_runs_active_cluster";
    private const string ActiveFilter = "status IN ('queued', 'running')";

    public void Configure(EntityTypeBuilder<AppRun> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasAlternateKey(r => new { r.WorkspaceId, r.Id });

        builder.Property(r => r.AppName).HasMaxLength(AppRun.AppNameMaxLength);
        builder.Property(r => r.Namespace).HasMaxLength(AppRun.NamespaceMaxLength);
        builder.Property(r => r.Mode).HasSnakeCaseConversion();
        builder.Property(r => r.SourceType).HasSnakeCaseConversion();
        builder.Property(r => r.RepoUrl).HasMaxLength(AppRun.RepoUrlMaxLength);
        builder.Property(r => r.Chart).HasMaxLength(AppRun.ChartMaxLength);
        builder.Property(r => r.Version).HasMaxLength(AppRun.VersionMaxLength);
        builder.Property(r => r.ValuesCiphertext).HasMaxLength(AppRun.SourceCiphertextMaxLength);
        builder.Property(r => r.YamlCiphertext).HasMaxLength(AppRun.SourceCiphertextMaxLength);
        builder.Property(r => r.Status).HasSnakeCaseConversion();
        builder.Property(r => r.TriggeredBy).HasMaxLength(AppRun.TriggeredByMaxLength);
        builder.Property(r => r.OwnerId).HasMaxLength(AppRun.OwnerIdMaxLength);
        builder.Property(r => r.ErrorMessage).HasMaxLength(AppRun.ErrorMessageMaxLength);
        builder.Property(r => r.StepsJson).HasMaxLength(AppRun.StepsJsonMaxLength);
        builder.Property(r => r.ManagedSecretName).HasMaxLength(App.ManagedSecretNameMaxLength);
        builder.Property(r => r.ManagedSecretKeysJson).HasMaxLength(App.SecretNamesJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(r => r.SecretVersionsJson).HasMaxLength(AppRun.SecretVersionsJsonMaxLength);
        builder.Property(r => r.VariableValuesJson).HasMaxLength(AppRun.VariableValuesJsonMaxLength);
        builder.Property(r => r.VariableGroupIdsJson).HasMaxLength(App.VariableGroupIdsJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(r => r.WarningsJson).HasMaxLength(AppRun.WarningsJsonMaxLength);
        builder.Property(r => r.ObjectsJson).HasMaxLength(AppRun.ObjectsJsonMaxLength);
        builder.Property(r => r.SourcePath).HasMaxLength(App.SourcePathMaxLength);
        builder.Property(r => r.SourceRevision).HasMaxLength(App.SourceRevisionMaxLength);
        builder.Property(r => r.ConfiguredRevision).HasMaxLength(App.SourceRevisionMaxLength);
        builder.Property(r => r.ValueFilesJson).HasMaxLength(App.ValueFilesJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(r => r.CommitSha).HasMaxLength(AppRun.CommitShaMaxLength);
        builder.Property(r => r.CommitRef).HasMaxLength(AppRun.CommitRefMaxLength);
        builder.Property(r => r.CommitSubject).HasMaxLength(AppRun.CommitSubjectMaxLength);

        // No FK to applications: run history survives an application's deletion (name/namespace are snapshots).
        builder.HasOne<Workspace>().WithMany().HasForeignKey(r => r.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Application runs page, newest first.
        builder.HasIndex(r => new { r.WorkspaceId, r.QueuedAt });
        // Run history of one application.
        builder.HasIndex(r => new { r.WorkspaceId, r.AppId, r.QueuedAt });
        // One active run per cluster (partial unique index; same SQL on SQLite and Postgres).
        builder.HasIndex(r => r.ClusterId).IsUnique().HasFilter(ActiveFilter).HasDatabaseName(ActiveClusterIndex);
        // Worker: expired leases, queued backlog.
        builder.HasIndex(r => new { r.Status, r.LeaseExpiresAt });
    }
}

public sealed class AppRunLogConfiguration : IEntityTypeConfiguration<AppRunLog>
{
    public const string TableName = "application_run_logs";

    public void Configure(EntityTypeBuilder<AppRunLog> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Content).HasMaxLength(AppRunLog.ContentMaxLength);

        builder.HasOne<AppRun>().WithMany()
            .HasForeignKey(l => new { l.WorkspaceId, l.RunId })
            .HasPrincipalKey(r => new { r.WorkspaceId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        // Ordered replay and afterSeq paging (and the FK index).
        builder.HasIndex(l => new { l.WorkspaceId, l.RunId, l.SeqFrom }).IsUnique();
    }
}

public sealed class AppVariableGroupConfiguration : IEntityTypeConfiguration<AppVariableGroup>
{
    public const string TableName = "app_variable_groups";

    public void Configure(EntityTypeBuilder<AppVariableGroup> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();

        // A group attached to an application cannot be deleted: VariableGroupService answers 409 VARIABLE_GROUP_IN_USE. The
        // database cascades only for workspace deletion (Postgres checks NO ACTION before the link's own cascade).
        builder.HasOne<VariableGroup>().WithMany()
            .HasForeignKey(l => new { l.WorkspaceId, l.GroupId })
            .HasPrincipalKey(g => new { g.WorkspaceId, g.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // A group once per application; also the application's links (FK).
        builder.HasIndex(l => new { l.WorkspaceId, l.AppId, l.GroupId }).IsUnique();
        // "Applications using this group" and the group FK.
        builder.HasIndex(l => new { l.WorkspaceId, l.GroupId });
    }
}
