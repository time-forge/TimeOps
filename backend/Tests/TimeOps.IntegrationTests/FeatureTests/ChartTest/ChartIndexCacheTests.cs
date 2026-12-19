using TimeOps.Application.Abstractions;
using TimeOps.Infra.Charts;
using TimeOps.Kubernetes.Charts;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.ChartTest;

/// <summary>The in-memory chart cache stays bounded: the entry read longest ago goes first, whatever the order it was added.</summary>
public sealed class ChartIndexCacheTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void SetIndex_OverTheLimit_DropsTheOldestCheck()
    {
        var cache = new InMemoryChartIndexCache();
        for (var i = 0; i < InMemoryChartIndexCache.MaxIndexes; i++)
            cache.SetIndex($"repo-{i}", new CachedChartIndex([], null, Now, i == 5 ? Now.AddHours(-1) : Now.AddMinutes(i)));

        cache.SetIndex("new", new CachedChartIndex([], null, Now, Now));

        Assert.Null(cache.GetIndex("repo-5"));
        Assert.NotNull(cache.GetIndex("repo-0"));
        Assert.NotNull(cache.GetIndex("new"));
    }

    [Fact]
    public void SetFiles_OverTheLimit_DropsTheOldestRead()
    {
        var cache = new InMemoryChartIndexCache();
        var files = new ChartFiles("readme", false, "values", false);
        for (var i = 0; i < InMemoryChartIndexCache.MaxFiles; i++) cache.SetFiles($"chart-{i}", files, Now.AddMinutes(i));

        cache.SetFiles("chart-1", files, Now.AddDays(1)); // read again: an update, not one more
        Assert.NotNull(cache.GetFiles("chart-0"));
        cache.SetFiles("new", files, Now.AddDays(1));

        Assert.Null(cache.GetFiles("chart-0"));
        Assert.NotNull(cache.GetFiles("chart-1"));
        Assert.NotNull(cache.GetFiles("new"));
    }
}
