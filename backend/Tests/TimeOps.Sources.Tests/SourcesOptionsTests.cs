using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class SourcesOptionsTests
{
    [Fact]
    public void Validate_Defaults_WithCacheDirectory_ReturnsNull() =>
        Assert.Null(new SourcesOptions { CacheDirectory = "/tmp/x" }.Validate());

    [Fact]
    public void Validate_EmptyCacheDirectory_ReturnsProblem() =>
        Assert.NotNull(new SourcesOptions().Validate());

    [Theory]
    [InlineData(4)]
    [InlineData(901)]
    public void Validate_TimeoutOutOfRange_ReturnsProblem(int seconds) =>
        Assert.NotNull(new SourcesOptions { CacheDirectory = "/tmp/x", CommandTimeoutSeconds = seconds }.Validate());

    [Fact]
    public void Validate_UnknownScheme_ReturnsProblem() =>
        Assert.NotNull(new SourcesOptions { CacheDirectory = "/tmp/x", AllowedSchemes = ["ftp"] }.Validate());

    [Fact]
    public void Validate_EmptyGitPath_ReturnsProblem() =>
        Assert.NotNull(new SourcesOptions { CacheDirectory = "/tmp/x", GitPath = " " }.Validate());
}
