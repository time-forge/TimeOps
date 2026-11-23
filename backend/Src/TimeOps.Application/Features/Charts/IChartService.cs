using FluentResults;
using TimeOps.Contracts.Charts;

namespace TimeOps.Application.Features.Charts;

/// <summary>
/// The Charts page: public Helm repositories read by URL (<c>index.yaml</c>, chart archives), nothing saved. Indexes
/// are cached for a few minutes and revalidated with their ETag; <c>refresh</c> skips the cache.
/// </summary>
public interface IChartService
{
    /// <summary>Built-in suggestions plus the Helm repositories the workspace's applications use.</summary>
    Task<Result<ChartRepositoriesResponse>> ListRepositoriesAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<ChartListResponse>> ListChartsAsync(Guid workspaceId, string repoUrl, bool refresh, CancellationToken ct);

    /// <summary><paramref name="version"/> null = the newest stable version.</summary>
    Task<Result<ChartDetailResponse>> GetChartAsync(Guid workspaceId, string repoUrl, string name, string? version, CancellationToken ct);
}
