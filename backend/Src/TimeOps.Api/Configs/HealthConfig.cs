using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TimeOps.Application.Abstractions;

namespace TimeOps.Api.Configs;

/// <summary>
/// Probes for Kubernetes and Docker: <see cref="ApiRoutes.Liveness"/> checks nothing but the process (a slow database
/// must never restart the pod), <see cref="ApiRoutes.Readiness"/> checks the database (no traffic until it answers).
/// Anonymous; the body is the status only (<c>Healthy</c> / <c>Unhealthy</c>), never details about the infrastructure.
/// </summary>
internal static class HealthConfig
{
    private const string DatabaseCheck = "database";
    private const string ReadyTag = "ready";

    public static IServiceCollection AddTimeOpsHealth(this IServiceCollection services)
    {
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>(DatabaseCheck, tags: [ReadyTag]);
        return services;
    }

    public static WebApplication MapTimeOpsHealth(this WebApplication app)
    {
        app.MapHealthChecks(ApiRoutes.Liveness, new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        app.MapHealthChecks(ApiRoutes.Readiness, new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) })
            .AllowAnonymous();
        return app;
    }

    /// <summary>Runs in a scope of its own per probe (the health check service creates one), so it may use scoped ports.</summary>
    private sealed class DatabaseHealthCheck(IDatabaseHealth database) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
            await database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }
}
