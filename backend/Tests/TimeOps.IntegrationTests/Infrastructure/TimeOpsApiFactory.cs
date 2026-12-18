using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using TimeOps.Api;
using TimeOps.Api.Configs;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Auth;
using TimeOps.Infra.Contexts;
using TimeOps.Infra.Security;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Security.AspNetCore.Rules;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real Api over a real database of its own (created on start, dropped on dispose). The provider comes
/// from configuration only, so the same tests run on both providers (CI matrix). Sources, last one wins:
/// <list type="number">
/// <item><c>appsettings.test.json</c> (committed defaults): <c>Test:Database:Provider</c> = <c>sqlite</c> | <c>postgres</c>,
/// <c>Test:Database:PostgresServer</c> = server connection string (only read for <c>postgres</c>; a <c>Database=</c> in it
/// is replaced by the factory's own database).</item>
/// <item><c>appsettings.test.local.json</c> (optional, gitignored): personal overrides.</item>
/// <item>Environment variables <c>TIMEOPS_TEST_DB_PROVIDER</c> / <c>TIMEOPS_TEST_POSTGRES</c> (CI).</item>
/// </list>
/// SQLite uses a temp file per factory; Postgres a unique database per factory, dropped on dispose.
/// External systems are replaced with fakes through <see cref="ConfigureTestServices"/> (subclass per feature) or
/// <see cref="WithServices"/> (one test): never through process-wide environment variables or BuildServiceProvider.
/// </summary>
public class TimeOpsApiFactory : WebApplicationFactory<Program>
{
    public const string ProviderVariable = "TIMEOPS_TEST_DB_PROVIDER";
    public const string PostgresVariable = "TIMEOPS_TEST_POSTGRES";
    public const string SettingsFile = "appsettings.test.json";
    public const string LocalSettingsFile = "appsettings.test.local.json";
    public const string ProviderKey = "Test:Database:Provider";
    public const string PostgresServerKey = "Test:Database:PostgresServer";
    private const string TestEnvironment = "Development";
    private const string MonitoringEnabledKey = "Monitoring:Enabled";
    private const string HealthCheckEnabledKey = "HealthCheck:Enabled";
    private const string DockerHealthCheckEnabledKey = "DockerHealthCheck:Enabled";
    private const string CertificateChecksEnabledKey = "Domains:CertificateChecksEnabled";

    /// <summary>The master key every test Api runs with (32 fixed bytes, Base64): never a real one.</summary>
    public const string TestMasterKey = "VGltZU9wcyB0ZXN0IG1hc3RlciBrZXkgLSAzMiBieXQ=";
    public const string MasterKeySetting = EncryptionOptions.MasterKeySetting;

    /// <summary>Read once; immutable (no static mutable configuration).</summary>
    private static readonly IConfiguration Settings = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile(SettingsFile, optional: false)
        .AddJsonFile(LocalSettingsFile, optional: true)
        .Build();

    /// <summary>The factory's first user (system admin), created by <see cref="CreateSignedInClientAsync"/>.</summary>
    public const string AdminEmail = "admin@timeops.test";
    public const string AdminPassword = "Test-Passw0rd!";
    private const string SetupRoute = ApiRoutes.Prefix + AuthEndpoints.Group + AuthEndpoints.Setup;
    private const string CookieHeader = "Cookie";
    private const string SetCookieHeader = "Set-Cookie";

    private readonly Action<IServiceCollection>? _replaceServices;
    private readonly SemaphoreSlim _signInLock = new(1, 1);
    private string? _authCookie;

    private readonly string _provider =
        (Environment.GetEnvironmentVariable(ProviderVariable) ?? Settings[ProviderKey] ?? DatabaseConfig.Sqlite)
        .Trim().ToLowerInvariant();

    private readonly string _sqlitePath = Path.Combine(Path.GetTempPath(), $"timeops-test-{Guid.NewGuid():N}.db");
    private readonly string _postgresDatabase = $"timeops_test_{Guid.NewGuid():N}";

    /// <summary>The single public constructor xunit uses for class and collection fixtures.</summary>
    public TimeOpsApiFactory()
    {
    }

    private TimeOpsApiFactory(Action<IServiceCollection> replaceServices)
    {
        _replaceServices = replaceServices;
    }

    /// <summary>
    /// A factory with its own database and one-off replacements:
    /// <c>await using var api = TimeOpsApiFactory.WithServices(s => s.Replace(ServiceDescriptor.Scoped&lt;IX, FakeX&gt;()));</c>
    /// </summary>
    public static TimeOpsApiFactory WithServices(Action<IServiceCollection> replaceServices) => new(replaceServices);

    public string Provider => _provider;

    /// <summary>
    /// A client signed in as the factory's system admin. The first call completes first-run setup (this factory's
    /// database starts without users); every call returns a new client carrying that session cookie. Tests about setup
    /// itself must use a factory of their own and never call this.
    /// </summary>
    public async Task<HttpClient> CreateSignedInClientAsync()
    {
        await _signInLock.WaitAsync();
        try
        {
            _authCookie ??= await CompleteSetupAsync();
        }
        finally
        {
            _signInLock.Release();
        }

        // HandleCookies = false: the session cookie is sent as a fixed header instead of a per-client cookie jar.
        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add(CookieHeader, _authCookie);
        return client;
    }

    /// <summary>The admin's session cookie ("name=value"), e.g. for a SignalR client.</summary>
    public async Task<string> GetAuthCookieAsync()
    {
        await CreateSignedInClientAsync();
        return _authCookie!;
    }

    private async Task<string> CompleteSetupAsync()
    {
        var response = await CreateClient().PostAsJsonAsync(SetupRoute, new SetupRequest(AdminEmail, AdminPassword));
        response.EnsureSuccessStatusCode();
        var setCookie = response.Headers.GetValues(SetCookieHeader)
            .Single(c => c.StartsWith(AuthConfig.CookieName + "=", StringComparison.Ordinal));
        return setCookie.Split(';')[0]; // "name=value" without attributes
    }

    /// <summary>Every test client has the same (empty) address: the sign-in limit would stop tests that sign in often.</summary>
    protected virtual bool AppliesRateLimits => false;

    /// <summary>Override in a feature factory to swap external ports for fakes (e.g. IRemoteShell). Runs after the
    /// Api's own registrations, so <c>services.Replace(...)</c> wins.</summary>
    protected virtual void ConfigureTestServices(IServiceCollection services)
    {
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(TestEnvironment);
        // Only appsettings.test.json and the settings below: never the developer's own appsettings*.json next to the Api
        // (git-ignored), or a test would pass on one machine and fail on CI.
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            foreach (var file in configuration.Sources.OfType<JsonConfigurationSource>().ToList()) configuration.Sources.Remove(file);
        });
        builder.UseSetting(DatabaseConfig.ProviderKey, _provider);
        // Tests drive monitoring explicitly (IServerMonitoringService); the background worker stays off.
        builder.UseSetting(MonitoringEnabledKey, bool.FalseString);
        // Same for the application health worker (tests call ClusterAppHealthWorker.RunRoundAsync).
        builder.UseSetting(HealthCheckEnabledKey, bool.FalseString);
        builder.UseSetting(DockerHealthCheckEnabledKey, bool.FalseString);
        // And the certificate worker (tests call DockerCertificateWorker.RunRoundAsync / IDockerCertificateCheck).
        builder.UseSetting(CertificateChecksEnabledKey, bool.FalseString);
        // Short leases so the worker's periodic sweep is observable in tests.
        builder.UseSetting("Provisioning:LeaseRenewSeconds", "5");
        builder.UseSetting("Provisioning:LeaseSeconds", "15");
        builder.UseSetting($"ConnectionStrings:{DatabaseConfig.ConnectionStringName}", ConnectionString());
        builder.UseSetting(MasterKeySetting, TestMasterKey);
        // Source engine: a cache of this factory's own, and file:// so tests use local fixture repositories.
        builder.UseSetting("Sources:CacheDirectory", SourcesCacheDirectory);
        builder.UseSetting("Sources:AllowedSchemes:0", "https");
        builder.UseSetting("Sources:AllowedSchemes:1", "file");
        builder.ConfigureTestServices(services =>
        {
            if (!AppliesRateLimits) services.Replace(ServiceDescriptor.Singleton<IRuleCounter, UnlimitedRuleCounter>());
            ConfigureTestServices(services);
            _replaceServices?.Invoke(services);
        });
    }

    private string ConnectionString() => _provider switch
    {
        DatabaseConfig.Sqlite => $"Data Source={_sqlitePath};Default Timeout=30",
        // The configured string points at the server; the database is always this factory's own (any Database=
        // in the setting is replaced, so tests never share or keep a database).
        DatabaseConfig.Postgres => new NpgsqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable(PostgresVariable) ?? Settings[PostgresServerKey]
                ?? throw new InvalidOperationException($"{PostgresServerKey} is missing in {SettingsFile}."))
            { Database = _postgresDatabase }.ConnectionString,
        _ => throw new InvalidOperationException($"{ProviderVariable} '{_provider}' is not supported."),
    };

    /// <summary>This factory's source cache (deleted on dispose).</summary>
    public string SourcesCacheDirectory { get; } = Path.Combine(Path.GetTempPath(), "timeops-test-sources-" + Guid.NewGuid().ToString("N"));

    /// <summary>False for a factory whose host never starts (startup tests): reaching <c>Services</c> to drop the
    /// Postgres database would start it again, and there is no database to drop.</summary>
    protected virtual bool DropsDatabaseOnDispose => true;

    public override async ValueTask DisposeAsync()
    {
        if (_provider == DatabaseConfig.Postgres && DropsDatabaseOnDispose)
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
        }

        await base.DisposeAsync();

        if (Directory.Exists(SourcesCacheDirectory)) Directory.Delete(SourcesCacheDirectory, recursive: true);

        if (_provider == DatabaseConfig.Sqlite)
        {
            SqliteConnection.ClearAllPools();
            foreach (var file in new[] { _sqlitePath, $"{_sqlitePath}-wal", $"{_sqlitePath}-shm" })
                File.Delete(file);
        }

        GC.SuppressFinalize(this);
    }
}
