using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TimeOps.Api.Configs;
using TimeOps.Infra.Contexts;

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

    /// <summary>Read once; immutable (no static mutable configuration).</summary>
    private static readonly IConfiguration Settings = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile(SettingsFile, optional: false)
        .AddJsonFile(LocalSettingsFile, optional: true)
        .Build();

    private readonly Action<IServiceCollection>? _replaceServices;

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

    /// <summary>Override in a feature factory to swap external ports for fakes (e.g. IRemoteShell). Runs after the
    /// Api's own registrations, so <c>services.Replace(...)</c> wins.</summary>
    protected virtual void ConfigureTestServices(IServiceCollection services)
    {
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(TestEnvironment);
        builder.UseSetting(DatabaseConfig.ProviderKey, _provider);
        builder.UseSetting($"ConnectionStrings:{DatabaseConfig.ConnectionStringName}", ConnectionString());
        builder.ConfigureTestServices(services =>
        {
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

    public override async ValueTask DisposeAsync()
    {
        if (_provider == DatabaseConfig.Postgres)
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
        }

        await base.DisposeAsync();

        if (_provider == DatabaseConfig.Sqlite)
        {
            SqliteConnection.ClearAllPools();
            foreach (var file in new[] { _sqlitePath, $"{_sqlitePath}-wal", $"{_sqlitePath}-shm" })
                File.Delete(file);
        }

        GC.SuppressFinalize(this);
    }
}
