using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Infra.Configurations;
using TimeOps.EfCore.Extensions.Conversions;

namespace TimeOps.Infra.Contexts;

/// <summary>
/// One context for both providers. The host picks SQLite or Postgres and the migrations assembly
/// (see <see cref="Extensions.InfraSetup.AddTimeOpsData"/>); schema: docs/database.md.
/// </summary>
/// <remarks>Identity's users/roles tables come from <see cref="IdentityDbContext{TUser,TRole,TKey}"/>; renamed in
/// Configurations/ (users, roles, user_roles, ...).</remarks>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<User, Role, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Workspace> Workspaces => Set<Workspace>();

    public DbSet<Credential> Credentials => Set<Credential>();

    public DbSet<Server> Servers => Set<Server>();

    public DbSet<ServerMetricSample> ServerMetricSamples => Set<ServerMetricSample>();

    public DbSet<ProvisionRun> ProvisionRuns => Set<ProvisionRun>();

    public DbSet<ProvisionRunStep> ProvisionRunSteps => Set<ProvisionRunStep>();

    public DbSet<ProvisionRunLog> ProvisionRunLogs => Set<ProvisionRunLog>();

    /// <summary>ASP.NET Data Protection key ring (installation level; known limitation in docs/database.md).</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Identity's own mapping first; our configurations then rename and bound its tables.
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        IdentityTables.ApplyNaming(modelBuilder);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // UTC everywhere (.claude/rules/database.md).
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }
}
