using Microsoft.EntityFrameworkCore;
using TimeOps.Infra.Extensions;

namespace TimeOps.Api.Configs;

/// <summary>The Api chooses the provider: `Database:Provider` = sqlite (default) | postgres.</summary>
internal static class DatabaseConfig
{
    public const string Sqlite = "sqlite";
    public const string Postgres = "postgres";

    public const string ProviderKey = "Database:Provider";
    public const string ConnectionStringName = "TimeOps";

    public static IServiceCollection AddTimeOpsDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = (configuration[ProviderKey] ?? Sqlite).Trim().ToLowerInvariant();
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
                               ?? throw new InvalidOperationException(
                                   $"ConnectionStrings:{ConnectionStringName} is missing: copy appsettings.Sample.json to appsettings.json (ignored by Git).");

        return services.AddTimeOpsData(options => _ = provider switch
        {
            Sqlite => options.UseSqlite(connectionString,
                x => x.MigrationsAssembly(Migrations.Sqlite.MigrationsAssembly.Name)),
            Postgres => options.UseNpgsql(connectionString,
                x => x.MigrationsAssembly(Migrations.Postgres.MigrationsAssembly.Name).EnableRetryOnFailure()),
            _ => throw new InvalidOperationException(
                $"{ProviderKey} '{provider}' is not supported (use '{Sqlite}' or '{Postgres}')."),
        });
    }
}
