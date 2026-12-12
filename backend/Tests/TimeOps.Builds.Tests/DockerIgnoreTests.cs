using Xunit;

namespace TimeOps.Builds.Tests;

public sealed class DockerIgnoreTests
{
    [Theory]
    [InlineData("node_modules", "node_modules", true)]
    [InlineData("node_modules", "node_modules/a/b.js", true)]
    [InlineData("node_modules", "src/node_modules", false)]
    [InlineData("/node_modules", "node_modules/x", true)]
    [InlineData("*.log", "app.log", true)]
    [InlineData("*.log", "logs/app.log", false)]
    [InlineData("**/*.log", "logs/deep/app.log", true)]
    [InlineData("**/*.log", "app.log", true)]
    [InlineData("src/**/test", "src/test", true)]
    [InlineData("src/**/test", "src/a/b/test/x.cs", true)]
    [InlineData("temp?", "temp1", true)]
    [InlineData("temp?", "temp12", false)]
    [InlineData("[ab].txt", "a.txt", true)]
    [InlineData("[^ab].txt", "a.txt", false)]
    [InlineData("[^ab].txt", "c.txt", true)]
    [InlineData("./build/", "build/out", true)]
    [InlineData("**", "anything/at/all", true)]
    public void IsExcluded_OnePattern_FollowsDockerRules(string pattern, string path, bool excluded) =>
        Assert.Equal(excluded, DockerIgnore.Parse(pattern).IsExcluded(path));

    [Fact]
    public void IsExcluded_WithException_LastMatchWins()
    {
        var ignore = DockerIgnore.Parse("""
            # everything but the sources
            *
            !src
            src/secret.txt

            """);
        Assert.True(ignore.HasExceptions);
        Assert.True(ignore.IsExcluded("README.md"));
        Assert.False(ignore.IsExcluded("src"));
        Assert.False(ignore.IsExcluded("src/main.go"));
        Assert.True(ignore.IsExcluded("src/secret.txt"));
    }

    [Fact]
    public void Parse_CommentsAndBlankLines_AreIgnored()
    {
        var ignore = DockerIgnore.Parse("# comment\n\n   \r\n.git\r\n");
        Assert.False(ignore.HasExceptions);
        Assert.True(ignore.IsExcluded(".git/config"));
        Assert.False(ignore.IsExcluded("comment"));
    }

    [Fact]
    public void IsExcluded_WithoutPatterns_ExcludesNothing() => Assert.False(DockerIgnore.Empty.IsExcluded("a/b"));
}
