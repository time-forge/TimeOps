using TimeOps.Application.Features.Docker;
using Xunit;

namespace TimeOps.UnitTests.Features.Docker;

/// <summary>The stats cache key: one entry per host and set of containers, whatever order the snapshot lists them in.</summary>
public sealed class DockerContainerKeyTests
{
    private static readonly Guid Host = Guid.CreateVersion7();
    private static readonly DockerContainerKey A = new("a", "id-a");
    private static readonly DockerContainerKey B = new("b", null);

    [Fact]
    public void StatsCacheKey_SameSetInAnotherOrder_IsTheSameKey() =>
        Assert.Equal(DockerContainerKey.StatsCacheKey(Host, [A, B]), DockerContainerKey.StatsCacheKey(Host, [B, A]));

    [Fact]
    public void StatsCacheKey_AnotherSet_IsAnotherKey() =>
        Assert.NotEqual(DockerContainerKey.StatsCacheKey(Host, [A]), DockerContainerKey.StatsCacheKey(Host, [A, B]));

    [Fact]
    public void StatsCacheKey_AnotherHost_IsAnotherKey() =>
        Assert.NotEqual(DockerContainerKey.StatsCacheKey(Host, [A]), DockerContainerKey.StatsCacheKey(Guid.CreateVersion7(), [A]));

    [Fact]
    public void StatsCacheKey_UsesTheIdWhenKnown_ElseTheName()
    {
        Assert.Equal(DockerContainerKey.StatsCacheKey(Host, [A]), DockerContainerKey.StatsCacheKey(Host, [new("renamed", "id-a")]));
        Assert.NotEqual(DockerContainerKey.StatsCacheKey(Host, [B]), DockerContainerKey.StatsCacheKey(Host, [new("c", null)]));
    }

    [Fact]
    public void StatsCacheKey_ManyContainers_IsNoLongerThanOne()
    {
        var many = Enumerable.Range(0, 500).Select(i => new DockerContainerKey($"project-service-{i}", new string('f', 64))).ToList();

        Assert.Equal(DockerContainerKey.StatsCacheKey(Host, [A]).Length, DockerContainerKey.StatsCacheKey(Host, many).Length);
    }
}
