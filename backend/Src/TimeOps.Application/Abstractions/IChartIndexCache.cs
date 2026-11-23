using TimeOps.Kubernetes.Charts;

namespace TimeOps.Application.Abstractions;

/// <summary>A repository index as last read: <see cref="FetchedAt"/> = content read, <see cref="CheckedAt"/> = last 200 or 304.</summary>
public sealed record CachedChartIndex(IReadOnlyList<ChartEntry> Charts, string? ETag, DateTime FetchedAt, DateTime CheckedAt);

/// <summary>
/// In-process cache of chart repository reads (public data only: indexes by repository URL, README / values by archive
/// URL). Bounded; the oldest entries go first. Freshness rules belong to the caller.
/// </summary>
public interface IChartIndexCache
{
    CachedChartIndex? GetIndex(string repoUrl);

    void SetIndex(string repoUrl, CachedChartIndex index);

    (ChartFiles Files, DateTime ReadAt)? GetFiles(string archiveUrl);

    void SetFiles(string archiveUrl, ChartFiles files, DateTime readAt);
}
