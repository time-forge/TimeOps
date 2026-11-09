using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TimeOps.Infra.Contexts;

namespace TimeOps.Migrations.Postgres;

/// <summary>Used by `dotnet ef migrations add ... --project Src/TimeOps.Migrations.Postgres` (no connection is opened).</summary>
public sealed class PostgresDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    /// <summary>Only used to build the model for `dotnet ef`; no connection is opened.</summary>
    private const string DesignTimeConnectionString =
        "Host=localhost;Database=timeops_design;Username=postgres;Password=postgres";

    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(DesignTimeConnectionString,
                x => x.MigrationsAssembly(MigrationsAssembly.Name))
            .ApplyTimeOpsConventions()
            .Options);
}

public static class MigrationsAssembly
{
    public static readonly string Name = typeof(MigrationsAssembly).Assembly.GetName().Name!;
}
