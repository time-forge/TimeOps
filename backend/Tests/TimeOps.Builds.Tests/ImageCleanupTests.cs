using TimeOps.Builds.Tests.Support;
using Xunit;

namespace TimeOps.Builds.Tests;

/// <summary>The image list and removal scripts in a local <c>sh</c> against <see cref="FakeDockerHost"/>.</summary>
public sealed class ImageCleanupTests : IDisposable
{
    private readonly FakeDockerHost _host = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task ListImages_PassesTheFilters_AndReadsCreationTimes()
    {
        _host.WriteFile("images", "shop/web:aaa 2026-12-12T10:00:00.123456789+07:00\nshop/web:<none> 2026-12-12T09:00:00Z\nshop/web:bbb 2026-12-12T04:00:00Z\n");
        var builder = new ImageBuilder(_host.CreateShell());

        var images = await builder.ListImagesAsync(new ImageQuery("shop/web", ["io.timeops.build", "io.timeops.workspace=0199a"]), Timeout, Ct);

        Assert.Equal(
        [
            new HostImageRef("shop/web:aaa", new DateTime(2026, 12, 12, 3, 0, 0, DateTimeKind.Utc).AddTicks(1234567)),
            new HostImageRef("shop/web:bbb", new DateTime(2026, 12, 12, 4, 0, 0, DateTimeKind.Utc)),
        ], images);
        Assert.Contains("image ls --filter label=io.timeops.build --filter label=io.timeops.workspace=0199a --filter reference=shop/web " +
                        "--format {{.Repository}}:{{.Tag}}", _host.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_host.Temp));
    }

    [Fact]
    public async Task RemoveImages_InUse_IsKeptWithDockersReason()
    {
        _host.WriteFile("in-use", "shop/web:bbb\n");
        var builder = new ImageBuilder(_host.CreateShell());

        var results = await builder.RemoveImagesAsync(["shop/web:aaa", "shop/web:bbb"], Timeout, Ct);

        Assert.Equal("shop/web:aaa\n", _host.ReadFile("removed"));
        Assert.Equal(new ImageRemovalResult("shop/web:aaa", true, null), results[0]);
        Assert.False(results[1].Removed);
        Assert.Equal("shop/web:bbb", results[1].Reference);
        Assert.Contains("is using its referenced image", results[1].Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("shop/web:1", "io.timeops.build")]
    [InlineData("Shop", "io.timeops.build")]
    [InlineData("shop/web", "a b")]
    [InlineData("shop/web", "io.timeops.build=x y")]
    [InlineData("shop/web", "io.timeops.build=$(id)")]
    public async Task ListImages_WithInvalidQuery_ThrowsInvalidRequest(string repository, string filter)
    {
        var e = await Assert.ThrowsAsync<BuildException>(() =>
            new ImageBuilder(_host.CreateShell()).ListImagesAsync(new ImageQuery(repository, [filter]), Timeout, Ct));

        Assert.Equal(BuildFailure.InvalidRequest, e.Failure);
        Assert.Empty(_host.Calls);
    }

    [Fact]
    public async Task ListImages_RepositoryWithRegistryPort_IsValid() =>
        await new ImageBuilder(_host.CreateShell()).ListImagesAsync(new ImageQuery("registry.example.com:5000/shop", []), Timeout, Ct);

    [Theory]
    [InlineData("web; rm -rf /")]
    [InlineData("--force")]
    public async Task RemoveImages_WithInvalidReference_ThrowsInvalidRequest(string reference)
    {
        var e = await Assert.ThrowsAsync<BuildException>(() => new ImageBuilder(_host.CreateShell()).RemoveImagesAsync([reference], Timeout, Ct));

        Assert.Equal(BuildFailure.InvalidRequest, e.Failure);
    }

    [Theory]
    [InlineData("2026-12-12T10:00:00Z", "2026-12-12T10:00:00.0000000Z")]
    [InlineData("2026-12-12T10:00:00.123456789+07:00", "2026-12-12T03:00:00.1234567Z")]
    [InlineData("not a time", null)]
    public void CreatedAt_ReadsDockersTime(string value, string? expected) =>
        Assert.Equal(expected, ImageBuilder.CreatedAt(value)?.ToString("O", System.Globalization.CultureInfo.InvariantCulture));

    public void Dispose() => _host.Dispose();
}
