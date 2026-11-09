using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Conversions;

namespace TimeOps.Infra.Contexts;

/// <summary>
/// One context for both providers. The host picks SQLite or Postgres and the migrations assembly
/// (see <see cref="Extensions.InfraSetup.AddTimeOpsData"/>); schema: docs/database.md.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Workspace> Workspaces => Set<Workspace>();

    /// <summary>ASP.NET Data Protection key ring (installation level; known limitation in docs/database.md).</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // UTC everywhere (.claude/rules/database.md).
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }
}
