using TimeOps.Application.Features.Secrets;
using TimeOps.Infra.Services.Secrets;
using TimeOps.Kubernetes.Rendering;
using TimeOps.Kubernetes.Apply;
using Microsoft.Extensions.Options;
using TimeOps.Infra.Kubernetes;
using TimeOps.Infra.Docker;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Application;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Services;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.EfCore.Extensions.Repos.Abstractions;
using TimeOps.Infra.Contexts;
using TimeOps.Infra.Security;
using TimeOps.Infra.Services.Profiles;
using TimeOps.Infra.Services.Runs;
using TimeOps.Infra.Services.ServerFiles;
using TimeOps.Infra.Services.Servers;
using TimeOps.Infra.Services.Terminal;
using TimeOps.Provisioning;

using TimeOps.Application.Features.ApiTokens;
using TimeOps.Infra.Services.ApiTokens;
using TimeOps.Infra.Health;

namespace TimeOps.Infra.Extensions;

public static class InfraSetup
{
    /// <summary>Data Protection application name: keys are isolated per application name.</summary>
    public const string DataProtectionApplicationName = "TimeOps";

    /// <summary>Convention registration: sealed classes with these suffixes map to their matching interface.</summary>
    private const string ServiceSuffix = "Service";
    private const string RepositorySuffix = "Repository";

    private const string SqliteProviderName = "Microsoft.EntityFrameworkCore.Sqlite";
    private const string SqliteEnableWal = "PRAGMA journal_mode=WAL;";

    /// <summary>
    /// Registers the database. The host decides the provider (CLI: SQLite only; Api: config switch),
    /// so <paramref name="configureProvider"/> calls UseSqlite/UseNpgsql with the matching migrations assembly.
    /// </summary>
    public static IServiceCollection AddTimeOpsData(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder> configureProvider)
    {
        services.AddDbContext<AppDbContext>(options =>
        {
            configureProvider(options);
            options.ApplyTimeOpsConventions();
        });

        services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<AppDbContext>());

        // Key ring in the database, each key encrypted with the master key from the host's `Encryption` settings
        // (docs/database.md "Key ring", docs/superpowers/specs/2026-11-23-master-key-design.md).
        // Every host binds and validates it at start (Api: EncryptionConfig.AddTimeOpsEncryption); unbound, the first
        // read of the key ring fails with the settings' problem.
        services.AddOptions<EncryptionOptions>();
        services.AddSingleton<IMasterKeySource, ConfiguredMasterKeySource>();
        services.AddScoped<KeyRingProtection>();
        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToDbContext<AppDbContext>();
        services.AddOptions<KeyManagementOptions>()
            .Configure<IMasterKeySource>((options, keys) => options.XmlEncryptor = new MasterKeyXmlEncryptor(keys));
        // The only user of Data Protection for secrets (.claude/rules/backend.md "Secrets").
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();

        return services;
    }

    /// <summary>
    /// Convention registration: sealed classes named `*Service` or `*Repository` in Application and Infra are
    /// registered as their matching interface (WorkspaceService → IWorkspaceService), scoped.
    /// </summary>
    public static IServiceCollection AddTimeOpsServices(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        // Hosts with users (the Api) replace it with the request's user.
        services.TryAddScoped<ICurrentActor, NoActor>();
        // Not a *Service (convention registration): the MCP host authenticates access tokens through it.
        services.AddScoped<IApiTokenAuthenticator, ApiTokenAuthenticator>();
        services.AddScoped<IDatabaseHealth, DatabaseHealth>();
        // Not a *Service: the security rules library reads the rules through it (spec 2026-12-17-security-rules-design).
        services.AddScoped<TimeOps.Security.Rules.IRuleSource, TimeOps.Infra.Services.SecurityRules.SecurityRuleSource>();
        services.AddTimeOpsProvisioning();
        services.AddScoped<ServerSsh>();
        // Files page: SFTP sessions kept between requests (single Api instance).
        services.AddSingleton<IServerFileSessions, InMemoryServerFileSessions>();
        services.AddScoped<ServerSftp>();
        // Runs: in-process queue, live log buffer, cancellation registry and secret inputs (single Api instance).
        services.AddSingleton<IRunQueue, InMemoryRunQueue>();
        services.AddSingleton<IRunLogBuffer, InMemoryRunLogBuffer>();
        services.AddSingleton<IRunCancellation, InMemoryRunCancellation>();
        services.AddSingleton<RunInputVault>();
        services.AddSingleton<SecretApplyGate>();
        services.AddScoped<ISecretApplySequencer, SecretApplySequencer>();
        // Terminal: live PTY sessions outlive any scope (single Api instance).
        services.AddSingleton<ITerminalSessions, InMemoryTerminalSessions>();
        services.AddSingleton<TimeOps.Kubernetes.Exec.IPodShellOpener, TimeOps.Kubernetes.Exec.WebSocketPodShellOpener>();
        // Profile templates: the built-ins today; a cloud catalog later replaces this registration only.
        services.AddSingleton<IProfileTemplateSource, BuiltInProfileTemplateSource>();
        // Kubernetes: API sessions through an SSH tunnel to the cluster's server node (kubeconfig never stored).
        services.AddSingleton<IClusterSessionFactory, KubeconfigSessionFactory>();
        // Charts page: public Helm repositories read over HTTP(S) (one client, size caps), reads cached in memory.
        services.AddSingleton<TimeOps.Kubernetes.Charts.IChartRepositoryReader>(_ =>
            new TimeOps.Kubernetes.Charts.HttpChartRepositoryReader(TimeOps.Kubernetes.Charts.HttpChartRepositoryReader.CreateClient()));
        services.AddSingleton<IChartIndexCache, TimeOps.Infra.Charts.InMemoryChartIndexCache>();
        services.AddScoped<SshTunnelClusterConnector>();
        services.AddScoped<IClusterConnector, ClusterConnector>();
        // Deploy engine: helm CLI renderer (HelmOptions bound by the host), server-side applier, app-run queue.
        services.AddSingleton<IManifestRenderer>(sp => new HelmTemplateRenderer(sp.GetRequiredService<IOptions<HelmOptions>>().Value));
        services.AddSingleton<IManifestApplier>(sp => new ServerSideApplier(sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IAppRunQueue, InMemoryAppRunQueue>();
        services.AddSingleton<IDockerAppRunQueue, InMemoryDockerAppRunQueue>();
        // Built-in Docker templates, parsed here: a broken one stops the start (bad config fails at startup).
        services.AddSingleton(TimeOps.Application.Features.Docker.Templates.DockerTemplateCatalog.BuiltIn);
        services.AddScoped<DockerHostSessions>();
        // Domains (spec 2026-12-05-docker-domains-design): one seam per responsibility; swapping a provider changes one line.
        services.AddSingleton<TimeOps.Application.Abstractions.IDnsResolver, TimeOps.Infra.DomainNames.DnsClientResolver>();
        services.AddScoped<TimeOps.Application.Features.DomainNames.IDomainDnsChecker, TimeOps.Infra.DomainNames.DomainDnsChecker>();
        services.AddSingleton<TimeOps.Application.Features.DomainNames.IDnsRecordSuggester, TimeOps.Infra.DomainNames.DnsRecordSuggester>();
        services.AddSingleton<TimeOps.Application.Features.DomainNames.IGeneratedDomainFactory, TimeOps.Infra.DomainNames.SslipDomainFactory>();
        services.AddSingleton<TimeOps.Application.Features.DomainNames.ICertificateIssuer, TimeOps.Infra.DomainNames.TraefikHttpChallengeIssuer>();
        services.AddSingleton<TimeOps.Application.Features.DomainNames.ITlsInspector, TimeOps.Infra.DomainNames.TlsInspector>();
        services.AddScoped<TimeOps.Application.Features.DomainNames.ICertificateProbe, TimeOps.Infra.DomainNames.DockerCertificateProbe>();
        services.AddSingleton<TimeOps.Application.Features.Docker.IProxyRouteRenderer, TimeOps.Infra.DomainNames.TraefikRouteRenderer>();
        services.AddScoped<TimeOps.Application.Features.Docker.IDockerProxyLocator, TimeOps.Infra.Services.Docker.DockerProxyLocator>();
        services.AddScoped<TimeOps.Application.Features.Docker.IDockerRouteSync, TimeOps.Infra.Services.Docker.DockerRouteSync>();
        services.AddScoped<TimeOps.Application.Features.Docker.IDockerCertificateCheck, TimeOps.Infra.Services.Docker.DockerCertificateCheck>();
        services.AddScoped<TimeOps.Application.Features.Outbox.IOutboxHandler, TimeOps.Infra.Services.Docker.DockerRouteSyncHandler>();
        // Outbox (docs/outbox.md): the table decides claims; the signal only wakes the worker. One handler per message type.
        services.AddScoped<TimeOps.Application.Features.Outbox.IOutbox, TimeOps.Infra.Services.Outbox.Outbox>();
        services.AddSingleton<TimeOps.Application.Features.Outbox.IOutboxSignal, TimeOps.Infra.Services.Outbox.InMemoryOutboxSignal>();
        services.AddSingleton<TimeOps.Application.Features.Outbox.IOutboxProcessor, TimeOps.Infra.Services.Outbox.OutboxProcessor>();
        // Container shells: Docker API over SSH (dial-stdio); replace this registration to change the transport.
        services.AddScoped<TimeOps.Application.Features.Terminal.IContainerShellOpener, TimeOps.Infra.Docker.DockerApiContainerShellOpener>();
        // Builds (spec 2026-12-12-builds-design): the feature reaches sources and hosts only through these ports.
        services.AddSingleton<TimeOps.Application.Features.Builds.IBuildRunQueue, TimeOps.Infra.Builds.InMemoryBuildRunQueue>();
        services.AddScoped<TimeOps.Application.Features.Builds.IBuildSources, TimeOps.Infra.Builds.BuildSources>();
        services.AddScoped<TimeOps.Application.Features.Builds.IBuildHosts, TimeOps.Infra.Builds.DockerBuildHosts>();
        services.AddSingleton<TimeOps.Application.Features.Pipelines.IPipelineRunQueue, TimeOps.Infra.Pipelines.InMemoryPipelineRunQueue>();
        services.AddScoped<TimeOps.Infra.Services.Pipelines.PipelineFileReader>();
        // Source engine (SourcesOptions bound by the host): one instance for fetching and for cache cleanup.
        services.AddSingleton(sp => new TimeOps.Sources.GitSources(sp.GetRequiredService<IOptions<TimeOps.Sources.SourcesOptions>>().Value,
            sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<TimeOps.Sources.ISourceFetcher>(sp => sp.GetRequiredService<TimeOps.Sources.GitSources>());
        services.AddSingleton<TimeOps.Sources.ISourceCache>(sp => sp.GetRequiredService<TimeOps.Sources.GitSources>());

        services.Scan(scan => scan
            .FromAssemblies(typeof(InfraSetup).Assembly, typeof(ApplicationSetup).Assembly)
            .AddClasses(classes => classes.Where(type =>
                type.IsSealed
                && (type.Name.EndsWith(ServiceSuffix, StringComparison.Ordinal)
                    || type.Name.EndsWith(RepositorySuffix, StringComparison.Ordinal))), publicOnly: false)
            .AsMatchingInterface()
            .WithScopedLifetime());

        return services;
    }

    /// <summary>Startup: apply migrations, tune SQLite, create the default workspace, the fixed roles and the system security rules, move legacy Git tokens.</summary>
    public static async Task InitializeTimeOpsDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.MigrateAsync(ct);

        if (db.Database.ProviderName == SqliteProviderName)
        {
            // Several processes (the Api, the CLI) may share the file: WAL lets readers and one writer coexist.
            await db.Database.ExecuteSqlRawAsync(SqliteEnableWal, ct);
        }

        // Before anything below can read or create a key (the legacy token move decrypts secrets).
        await scope.ServiceProvider.GetRequiredService<KeyRingProtection>().ProtectAsync(ct);

        await scope.ServiceProvider.GetRequiredService<IWorkspaceBootstrapService>().EnsureDefaultWorkspaceAsync(ct);
        await scope.ServiceProvider.GetRequiredService<IRoleBootstrapService>().EnsureRolesAsync(ct);
        await scope.ServiceProvider.GetRequiredService<ISecurityRuleBootstrapService>().EnsureSystemRulesAsync(ct);
        await scope.ServiceProvider.GetRequiredService<ICredentialMoveService>().MoveLegacyTokensAsync(ct);
    }
}
