using FluentResults;
using TimeOps.Contracts.Docker;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// Settings → Instance domain (spec 2026-12-07-instance-domain-design): TimeOps itself as the hidden system Docker app
/// <c>timeops</c> with one ordinary domain on the proxy of the host it runs on.
/// </summary>
public interface IInstanceDomainService
{
    Task<Result<InstanceDomainResponse>> GetAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>
    /// Checks the target (proxy installed, TimeOps' container running there), creates the <c>timeops</c> application when
    /// missing (or moves it from another host), then creates or replaces its one domain.
    /// </summary>
    Task<Result<InstanceDomainResponse>> SetAsync(Guid workspaceId, SetInstanceDomainRequest request, string actor, CancellationToken ct);

    /// <summary>Deletes the <c>timeops</c> application: the route sync removes its route. TimeOps stays on its port.</summary>
    Task<Result> DeleteAsync(Guid workspaceId, CancellationToken ct);
}
