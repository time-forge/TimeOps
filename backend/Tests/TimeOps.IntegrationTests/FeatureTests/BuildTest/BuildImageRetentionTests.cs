using TimeOps.Application.Features.Builds;
using TimeOps.Builds;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.BuildTest;

/// <summary>The one rule of which built images a host keeps (no host, no database).</summary>
public sealed class BuildImageRetentionTests
{
    private static readonly DateTime At = new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);

    private static HostImageRef Image(string tag, int minute) => new($"shop/web:{tag}", At.AddMinutes(minute));

    [Fact]
    public void ToRemove_KeepsTheNewest()
    {
        var images = new[] { Image("a", 1), Image("d", 4), Image("b", 2), Image("c", 3) };

        Assert.Equal(["shop/web:a"], BuildImageRetention.ToRemove(images, 3, "shop/web:d"));
        Assert.Equal(["shop/web:a", "shop/web:b", "shop/web:c"], BuildImageRetention.ToRemove(images, 1, "shop/web:d"));
    }

    [Fact]
    public void ToRemove_NeverRemovesTheImageJustBuilt()
    {
        // The image just built may look older (a cached build keeps the image's creation time).
        var images = new[] { Image("old", 1), Image("b", 2), Image("c", 3) };

        Assert.Equal(["shop/web:b"], BuildImageRetention.ToRemove(images, 1, "shop/web:old"));
    }

    [Fact]
    public void ToRemove_KeepZero_RemovesNothing() =>
        Assert.Empty(BuildImageRetention.ToRemove([Image("a", 1), Image("b", 2)], 0, "shop/web:b"));

    [Fact]
    public void Filters_FindOnlyThisWorkspacesBuilds()
    {
        var workspace = Guid.Parse("0199a000-0000-7000-8000-000000000001");

        Assert.Equal([BuildLabels.Build, $"{BuildLabels.Workspace}=0199a000-0000-7000-8000-000000000001"], BuildImageRetention.Filters(workspace));
    }
}
