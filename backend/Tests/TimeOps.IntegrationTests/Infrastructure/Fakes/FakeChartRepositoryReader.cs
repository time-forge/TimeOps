using System.Collections.Concurrent;
using TimeOps.Kubernetes.Charts;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// Chart repositories without HTTP: an index per repository URL (normalized), files per archive URL, a failure per URL,
/// and call counts (to see the cache). ETags: the index's own tag; a matching If-None-Match answers "not modified".
/// </summary>
public sealed class FakeChartRepositoryReader : IChartRepositoryReader
{
    public ConcurrentDictionary<string, (IReadOnlyList<ChartEntry> Charts, string? ETag)> Indexes { get; } = new();
    public ConcurrentDictionary<string, ChartFiles> Files { get; } = new();
    public ConcurrentDictionary<string, ChartRepositoryException> Failures { get; } = new();
    public ConcurrentQueue<(string Url, string? IfNoneMatch)> IndexReads { get; } = new();
    public ConcurrentQueue<string> FileReads { get; } = new();

    public Task<ChartIndexRead> ReadIndexAsync(Uri repository, string? etag, CancellationToken ct)
    {
        var key = ChartRepositoryUrls.Normalize(repository);
        IndexReads.Enqueue((key, etag));
        if (Failures.TryGetValue(key, out var failure)) throw failure;
        if (!Indexes.TryGetValue(key, out var index)) throw new ChartRepositoryException(ChartRepositoryFailure.NotFound, "fake: no index");
        return Task.FromResult(etag is not null && etag == index.ETag
            ? new ChartIndexRead(true, [], etag)
            : new ChartIndexRead(false, index.Charts, index.ETag));
    }

    public Task<ChartFiles> ReadFilesAsync(Uri archive, CancellationToken ct)
    {
        FileReads.Enqueue(archive.AbsoluteUri);
        if (Failures.TryGetValue(archive.AbsoluteUri, out var failure)) throw failure;
        return Task.FromResult(Files.TryGetValue(archive.AbsoluteUri, out var files) ? files : new ChartFiles(null, false, null, false));
    }
}
