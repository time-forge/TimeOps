using FluentResults;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;

namespace TimeOps.Application.Features.Apps;

public interface IAppService
{
    Task<Result<PagedResponse<AppSummaryResponse>>> ListAsync(Guid workspaceId, AppListRequest request, CancellationToken ct);

    /// <summary>Every application named <paramref name="name"/> (names are lowercase; compared lowercased), any cluster.</summary>
    Task<Result<IReadOnlyList<AppSummaryResponse>>> ListByNameAsync(Guid workspaceId, string name, CancellationToken ct);

    Task<Result<AppResponse>> GetAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    Task<Result<AppResponse>> CreateAsync(Guid workspaceId, CreateAppRequest request, string actor, CancellationToken ct);

    Task<Result<AppResponse>> UpdateAsync(Guid workspaceId, Guid appId, UpdateAppRequest request, string actor, CancellationToken ct);

    /// <summary>
    /// Allowed when nothing is deployed (never applied, or uninstalled). Otherwise only with <paramref name="forget"/>,
    /// which removes it from TimeOps without touching the cluster. Run history stays.
    /// </summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid appId, bool forget, CancellationToken ct);
}
