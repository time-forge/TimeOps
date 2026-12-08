using FluentResults;
using TimeOps.Contracts.Overview;

namespace TimeOps.Application.Features.Overview;

/// <summary>The Overview page (spec 2026-12-08-overview-by-runtime-design): what the workspace's runtime mode shows.</summary>
public interface IOverviewService
{
    /// <summary>Servers and runs always; Docker and / or Kubernetes by the runtime mode (the hidden ones are not read).</summary>
    Task<Result<OverviewResponse>> GetAsync(Guid workspaceId, CancellationToken ct);
}
