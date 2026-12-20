using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.Configurations;

public sealed class DockerHostConfiguration : IEntityTypeConfiguration<DockerHost>
{
    public const string TableName = "docker_hosts";

    public void Configure(EntityTypeBuilder<DockerHost> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.HasAlternateKey(h => new { h.WorkspaceId, h.Id });

        builder.Property(h => h.Name).HasMaxLength(DockerHost.NameMaxLength);
        builder.Property(h => h.Kind).HasSnakeCaseConversion();
        builder.Property(h => h.DockerVersion).HasMaxLength(DockerHost.VersionMaxLength);
        builder.Property(h => h.ComposeVersion).HasMaxLength(DockerHost.VersionMaxLength);
        builder.Property(h => h.CheckError).HasMaxLength(DockerHost.CheckErrorMaxLength);
        builder.Property(h => h.PublicIpv4).HasMaxLength(DockerHost.Ipv4MaxLength);
        builder.Property(h => h.PublicIpv6).HasMaxLength(DockerHost.Ipv6MaxLength);
        builder.Property(h => h.RouteSyncOwner).HasMaxLength(DockerHost.RouteSyncOwnerMaxLength);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(h => h.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // A server with a Docker host cannot be deleted: the service answers 409 (SERVER_HAS_DOCKER_HOST). The key cascades
        // only so that deleting a workspace works on Postgres (.claude/rules/database.md).
        builder.HasOne<Server>().WithMany()
            .HasForeignKey(h => new { h.WorkspaceId, h.ServerId })
            .HasPrincipalKey(s => new { s.WorkspaceId, s.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Names unique per workspace; also the list order.
        builder.HasIndex(h => new { h.WorkspaceId, h.Name }).IsUnique();
        // One standalone host per server; also the FK index and the server delete check.
        builder.HasIndex(h => new { h.WorkspaceId, h.ServerId }).IsUnique();
    }
}

public sealed class DockerAppConfiguration : IEntityTypeConfiguration<DockerApp>
{
    public const string TableName = "docker_applications";
    public const string ProxyHostIndex = "ux_docker_applications_proxy_host";
    private const string ProxyFilter = "role = 'proxy'";

    public void Configure(EntityTypeBuilder<DockerApp> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.HasAlternateKey(a => new { a.WorkspaceId, a.Id });

        builder.Property(a => a.Name).HasMaxLength(DockerApp.NameMaxLength);
        builder.Property(a => a.ComposeProject).HasMaxLength(DockerApp.ComposeProjectMaxLength);
        builder.Property(a => a.ComposeCiphertext).HasMaxLength(DockerApp.ComposeCiphertextMaxLength);
        builder.Property(a => a.ContainersJson).HasMaxLength(DockerApp.ContainersJsonMaxLength).HasDefaultValue(DockerApp.EmptyList);
        builder.Property(a => a.SecretRefsJson).HasMaxLength(App.SecretNamesJsonMaxLength).HasDefaultValue(DockerApp.EmptyList);
        builder.Property(a => a.VariableRefsJson).HasMaxLength(App.SecretNamesJsonMaxLength).HasDefaultValue(DockerApp.EmptyList);
        builder.Property(a => a.Template).HasMaxLength(DockerApp.TemplateMaxLength);
        builder.Property(a => a.InputsJson).HasMaxLength(DockerApp.InputsJsonMaxLength).HasDefaultValue(DockerApp.EmptyObject);
        builder.Property(a => a.TemplateSecretsJson).HasMaxLength(DockerApp.TemplateSecretsJsonMaxLength).HasDefaultValue(DockerApp.EmptyObject);
        builder.Property(a => a.TemplateValuesCiphertext).HasMaxLength(DockerApp.TemplateValuesCiphertextMaxLength);
        builder.Property(a => a.Cpuset).HasMaxLength(DockerApp.CpusetMaxLength);
        builder.Property(a => a.Role).HasSnakeCaseConversion().HasMaxLength(DockerApp.RoleMaxLength).HasDefaultValue(DockerAppRole.App);

        builder.HasOne<Workspace>().WithMany().HasForeignKey(a => a.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        // A host with applications cannot be deleted: the service answers 409 (DOCKER_HOST_HAS_APPLICATIONS); the cascade is
        // for workspace deletion only.
        builder.HasOne<DockerHost>().WithMany()
            .HasForeignKey(a => new { a.WorkspaceId, a.DockerHostId })
            .HasPrincipalKey(h => new { h.WorkspaceId, h.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // Environment label: single-column FK with SET NULL, like applications.environment_id (deleting an environment keeps
        // its applications; a composite key cannot null only environment_id). The service checks the workspace.
        builder.HasOne<AppEnvironment>().WithMany()
            .HasForeignKey(a => a.EnvironmentId)
            .HasPrincipalKey(e => e.Id)
            .OnDelete(DeleteBehavior.SetNull);

        // Attached variable groups, always loaded with the application (resolution order); replaced as a whole.
        builder.HasMany(a => a.VariableGroups).WithOne()
            .HasForeignKey(l => new { l.WorkspaceId, l.DockerAppId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(a => a.VariableGroups).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        // Domains (at most DockerApp.MaxDomains), always loaded with the application.
        builder.HasMany(a => a.Domains).WithOne()
            .HasForeignKey(d => new { d.WorkspaceId, d.DockerAppId })
            .HasPrincipalKey(a => new { a.WorkspaceId, a.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(a => a.Domains).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();

        // One compose project per name on a host; also the host filter, the FK index and the host delete check.
        builder.HasIndex(a => new { a.WorkspaceId, a.DockerHostId, a.Name }).IsUnique();
        // One application per compose project on a host (a random suffix clash is refused, not overwritten).
        builder.HasIndex(a => new { a.DockerHostId, a.ComposeProject }).IsUnique();
        // Docker applications page sorted by name (default order).
        builder.HasIndex(a => new { a.WorkspaceId, a.Name });
        // Environment filter of the list, and the FK.
        builder.HasIndex(a => new { a.WorkspaceId, a.EnvironmentId });
        // At most one proxy per host (partial unique index; same SQL on SQLite and Postgres); also the proxy lookup.
        builder.HasIndex(a => a.DockerHostId).IsUnique().HasFilter(ProxyFilter).HasDatabaseName(ProxyHostIndex);
    }
}

public sealed class DockerAppDomainConfiguration : IEntityTypeConfiguration<DockerAppDomain>
{
    public const string TableName = "docker_application_domains";

    public void Configure(EntityTypeBuilder<DockerAppDomain> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();

        builder.Property(d => d.Hostname).HasMaxLength(Hostname.MaxLength);
        builder.Property(d => d.Path).HasMaxLength(DockerAppDomain.PathMaxLength);
        builder.Property(d => d.Service).HasMaxLength(DockerAppDomain.ServiceMaxLength);
        builder.Property(d => d.DnsStatus).HasSnakeCaseConversion().HasMaxLength(DockerAppDomain.StatusMaxLength);
        builder.Property(d => d.DnsAddressesJson).HasColumnName("dns_addresses").HasMaxLength(DockerAppDomain.DnsAddressesMaxLength);
        builder.Property(d => d.RouteStatus).HasSnakeCaseConversion().HasMaxLength(DockerAppDomain.StatusMaxLength);
        builder.Property(d => d.RouteError).HasMaxLength(DockerAppDomain.RouteErrorMaxLength);
        builder.Property(d => d.CertStatus).HasSnakeCaseConversion().HasMaxLength(DockerAppDomain.StatusMaxLength);
        builder.Property(d => d.CertIssuer).HasMaxLength(DockerAppDomain.CertIssuerMaxLength);
        builder.Property(d => d.CertError).HasMaxLength(DockerAppDomain.CertErrorMaxLength);
        builder.Property(d => d.ChangeToken).IsConcurrencyToken();

        // One router per hostname + path on a host's proxy (another app of the host may serve another path).
        builder.HasIndex(d => new { d.DockerHostId, d.Hostname, d.Path }).IsUnique();
        // "Also used by" warning: the same hostname elsewhere in the workspace.
        builder.HasIndex(d => new { d.WorkspaceId, d.Hostname });
        // The application's domains (FK).
        builder.HasIndex(d => new { d.WorkspaceId, d.DockerAppId });
        // Route sync worker: hosts with pending domains.
        builder.HasIndex(d => d.RouteStatus);
    }
}

public sealed class DockerAppRunConfiguration : IEntityTypeConfiguration<DockerAppRun>
{
    public const string TableName = "docker_application_runs";
    public const string ActiveHostIndex = "ux_docker_application_runs_active_host";
    /// <summary>Running only: a busy host queues runs (spec 2026-12-14-docker-run-queue-design); the claim keeps one running.</summary>
    private const string ActiveFilter = "status = 'running'";

    public void Configure(EntityTypeBuilder<DockerAppRun> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasAlternateKey(r => new { r.WorkspaceId, r.Id });

        builder.Property(r => r.AppName).HasMaxLength(DockerApp.NameMaxLength);
        builder.Property(r => r.ComposeProject).HasMaxLength(DockerApp.ComposeProjectMaxLength);
        builder.Property(r => r.Mode).HasSnakeCaseConversion();
        builder.Property(r => r.ComposeCiphertext).HasMaxLength(DockerApp.ComposeCiphertextMaxLength);
        builder.Property(r => r.Status).HasSnakeCaseConversion();
        builder.Property(r => r.TriggeredBy).HasMaxLength(DockerAppRun.TriggeredByMaxLength);
        builder.Property(r => r.OwnerId).HasMaxLength(DockerAppRun.OwnerIdMaxLength);
        builder.Property(r => r.ErrorMessage).HasMaxLength(DockerAppRun.ErrorMessageMaxLength);
        builder.Property(r => r.StepsJson).HasMaxLength(DockerAppRun.StepsJsonMaxLength);
        builder.Property(r => r.ContainersJson).HasMaxLength(DockerAppRun.ContainersJsonMaxLength);
        builder.Property(r => r.ChangesJson).HasMaxLength(DockerAppRun.ChangesJsonMaxLength);
        builder.Property(r => r.VariableGroupIdsJson).HasMaxLength(App.VariableGroupIdsJsonMaxLength).HasDefaultValue(App.EmptyList);
        builder.Property(r => r.TemplateValuesCiphertext).HasMaxLength(DockerApp.TemplateValuesCiphertextMaxLength);
        builder.Property(r => r.SecretVersionsJson).HasMaxLength(AppRun.SecretVersionsJsonMaxLength);
        builder.Property(r => r.VariableValuesJson).HasMaxLength(AppRun.VariableValuesJsonMaxLength);

        // No FK to the application or the host: run history survives their deletion (the name is a snapshot).
        builder.HasOne<Workspace>().WithMany().HasForeignKey(r => r.WorkspaceId).OnDelete(DeleteBehavior.Cascade);

        // Docker application runs page, newest first.
        builder.HasIndex(r => new { r.WorkspaceId, r.QueuedAt });
        // Run history of one application.
        builder.HasIndex(r => new { r.WorkspaceId, r.AppId, r.QueuedAt });
        // Runs of one Docker host (the run holding a busy host).
        builder.HasIndex(r => new { r.WorkspaceId, r.DockerHostId, r.QueuedAt });
        // One running run per host (partial unique index; same SQL on SQLite and Postgres); queued runs wait for the claim.
        builder.HasIndex(r => r.DockerHostId).IsUnique().HasFilter(ActiveFilter).HasDatabaseName(ActiveHostIndex);
        // Worker: expired leases, queued backlog.
        builder.HasIndex(r => new { r.Status, r.LeaseExpiresAt });
    }
}

public sealed class DockerAppRunLogConfiguration : IEntityTypeConfiguration<DockerAppRunLog>
{
    public const string TableName = "docker_application_run_logs";

    public void Configure(EntityTypeBuilder<DockerAppRunLog> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        builder.Property(l => l.Content).HasMaxLength(DockerAppRunLog.ContentMaxLength);

        builder.HasOne<DockerAppRun>().WithMany()
            .HasForeignKey(l => new { l.WorkspaceId, l.RunId })
            .HasPrincipalKey(r => new { r.WorkspaceId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        // Ordered replay and afterSeq paging (and the FK index).
        builder.HasIndex(l => new { l.WorkspaceId, l.RunId, l.SeqFrom }).IsUnique();
    }
}

public sealed class DockerAppVariableGroupConfiguration : IEntityTypeConfiguration<DockerAppVariableGroup>
{
    public const string TableName = "docker_app_variable_groups";

    public void Configure(EntityTypeBuilder<DockerAppVariableGroup> builder)
    {
        builder.ToTable(TableName);
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();

        // A group attached to a Docker application cannot be deleted: VariableGroupService answers 409 VARIABLE_GROUP_IN_USE.
        // The database cascades only for workspace deletion (Postgres checks NO ACTION before the link's own cascade).
        builder.HasOne<VariableGroup>().WithMany()
            .HasForeignKey(l => new { l.WorkspaceId, l.GroupId })
            .HasPrincipalKey(g => new { g.WorkspaceId, g.Id })
            .OnDelete(DeleteBehavior.Cascade);

        // A group once per application; also the application's links (FK).
        builder.HasIndex(l => new { l.WorkspaceId, l.DockerAppId, l.GroupId }).IsUnique();
        // "Docker applications attaching this group" and the group FK.
        builder.HasIndex(l => new { l.WorkspaceId, l.GroupId });
    }
}
