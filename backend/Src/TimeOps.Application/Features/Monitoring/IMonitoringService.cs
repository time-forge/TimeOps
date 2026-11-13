using FluentResults;
using TimeOps.Contracts.Monitoring;

namespace TimeOps.Application.Features.Monitoring;

/// <summary>
/// The Monitoring page: servers, clusters and applications now, and what needs attention. Step 1 assembles existing
/// sources (server samples, the Kubernetes API, metrics-server); a metrics backend (Prometheus) can replace them later
/// without changing this contract (docs/roadmap.md "Monitoring plan").
/// </summary>
public interface IMonitoringService
{
    Task<Result<MonitoringOverviewResponse>> GetOverviewAsync(Guid workspaceId, CancellationToken ct);
}
