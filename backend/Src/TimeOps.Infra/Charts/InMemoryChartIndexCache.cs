using System.Collections.Concurrent;
using TimeOps.Application.Abstractions;
using TimeOps.Kubernetes.Charts;

namespace TimeOps.Infra.Charts;

/// <summary><see cref="IChartIndexCache"/> in process memory (singleton): at most <see cref="MaxIndexes"/> indexes and <see cref="MaxFiles"/> archives.</summary>
public sealed class InMemoryChartIndexCache : IChartIndexCache
{
    public const int MaxIndexes = 32;
    public const int MaxFiles = 128;

    private readonly ConcurrentDictionary<string, CachedChartIndex> _indexes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (ChartFiles Files, DateTime ReadAt)> _files = new(StringComparer.Ordinal);

    public CachedChartIndex? GetIndex(string repoUrl) => _indexes.TryGetValue(repoUrl, out var index) ? index : null;

    public void SetIndex(string repoUrl, CachedChartIndex index)
    {
        _indexes[repoUrl] = index;
        Trim(_indexes, MaxIndexes, e => e.CheckedAt);
    }

    public (ChartFiles Files, DateTime ReadAt)? GetFiles(string archiveUrl) => _files.TryGetValue(archiveUrl, out var entry) ? entry : null;

    public void SetFiles(string archiveUrl, ChartFiles files, DateTime readAt)
    {
        _files[archiveUrl] = (files, readAt);
        Trim(_files, MaxFiles, e => e.ReadAt);
    }

    private static void Trim<T>(ConcurrentDictionary<string, T> map, int max, Func<T, DateTime> age)
    {
        while (map.Count > max)
        {
            var oldest = map.MinBy(e => age(e.Value));
            if (oldest.Key is null || !map.TryRemove(oldest.Key, out _)) return;
        }
    }
}
