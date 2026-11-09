using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TimeOps.Infra.Contexts;

namespace TimeOps.Migrations.Sqlite;

/// <summary>Used by `dotnet ef migrations add ... --project Src/TimeOps.Migrations.Sqlite`.</summary>
public sealed class SqliteDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    /// <summary>Only used to build the model for `dotnet ef`; no data is written.</summary>
    private const string DesignTimeConnectionString = "Data Source=design-time.db";

    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(DesignTimeConnectionString, x => x.MigrationsAssembly(MigrationsAssembly.Name))
            .ApplyTimeOpsConventions()
            .Options);
}

public static class MigrationsAssembly
{
    public static readonly string Name = typeof(MigrationsAssembly).Assembly.GetName().Name!;
}
