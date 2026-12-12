using TimeOps.Application.Features.Builds;
using TimeOps.Builds;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.BuildTest;

/// <summary>The one rule of which built images a host keeps (no host, no database).</summary>
public sealed class BuildImageRetentionTests
{
    private static readonly DateTime At = new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

    private static HostImageRef Image(string tag, int minute) => new($"shop/web:{tag}", At.AddMinutes(minute));

    private static IReadOnlySet<string> Built(params string[] tags) => tags.Select(t => $"shop/web:{t}").ToHashSet();

    [Fact]
    public void ToRemove_KeepsTheNewest()
    {
        var images = new[] { Image("a", 1), Image("d", 4), Image("b", 2), Image("c", 3) };

        Assert.Equal(["shop/web:a"], BuildImageRetention.ToRemove(images, Built("a", "b", "c", "d"), 3, "shop/web:d"));
        Assert.Equal(["shop/web:a", "shop/web:b", "shop/web:c"], BuildImageRetention.ToRemove(images, Built("a", "b", "c", "d"), 1, "shop/web:d"));
    }

    [Fact]
    public void ToRemove_NeverRemovesTheImageJustBuilt()
    {
        // The image just built may look older (a cached build keeps the image's creation time).
        var images = new[] { Image("old", 1), Image("b", 2), Image("c", 3) };

        Assert.Equal(["shop/web:b"], BuildImageRetention.ToRemove(images, Built("old", "b", "c"), 1, "shop/web:old"));
    }

    [Fact]
    public void ToRemove_NeverRemovesATagAPersonAdded()
    {
        // ":prod" sits on an old build: it is not a tag any build gave, so it stays and does not take a kept place.
        var images = new[] { Image("prod", 1), Image("a", 1), Image("b", 2), Image("c", 3) };

        Assert.Equal(["shop/web:a"], BuildImageRetention.ToRemove(images, Built("a", "b", "c"), 2, "shop/web:c"));
    }

    [Fact]
    public void ToRemove_CountsTheImageJustBuilt_ThoughItsBuildIsNotRecordedYet()
    {
        var images = new[] { Image("1", 1), Image("2", 2), Image("3", 3), Image("4", 4) };

        Assert.Equal(["shop/web:1"], BuildImageRetention.ToRemove(images, Built("1", "2", "3"), 3, "shop/web:4"));
    }

    [Fact]
    public void ToRemove_KeepZero_RemovesNothing() =>
        Assert.Empty(BuildImageRetention.ToRemove([Image("a", 1), Image("b", 2)], Built("a", "b"), 0, "shop/web:b"));

    [Fact]
    public void Filters_FindOnlyThisWorkspacesBuilds()
    {
        var workspace = Guid.Parse("0199a000-0000-7000-8000-000000000001");

        Assert.Equal([BuildLabels.Build, $"{BuildLabels.Workspace}=0199a000-0000-7000-8000-000000000001"], BuildImageRetention.Filters(workspace));
    }
}
