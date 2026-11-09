using Microsoft.EntityFrameworkCore;

namespace TimeOps.Infra.Contexts;

/// <summary>Options every host and design-time factory must apply, so runtime and migrations agree.</summary>
public static class AppDbContextOptions
{
    public static DbContextOptionsBuilder ApplyTimeOpsConventions(this DbContextOptionsBuilder builder) =>
        builder.UseSnakeCaseNamingConvention();

    public static DbContextOptionsBuilder<TContext> ApplyTimeOpsConventions<TContext>(
        this DbContextOptionsBuilder<TContext> builder)
        where TContext : DbContext
    {
        builder.UseSnakeCaseNamingConvention();
        return builder;
    }
}
