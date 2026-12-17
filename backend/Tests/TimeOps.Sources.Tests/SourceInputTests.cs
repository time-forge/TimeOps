using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class SourceInputTests
{
    private static readonly SourcesOptions Options = new() { CacheDirectory = "/tmp/x" };

    private static SourceException Throws(Action action) => Assert.Throws<SourceException>(action);

    [Fact]
    public void Parse_GitSuffixAndTrailingSlashAndHostCase_SameCacheKey()
    {
        var a = SourceLocation.Parse("https://GitHub.com/org/repo.git", "ws1", Options);
        var b = SourceLocation.Parse("https://github.com/org/repo/", "ws1", Options);

        Assert.Equal("https://github.com/org/repo", a.NormalizedUrl);
        Assert.Equal(a.CacheKey, b.CacheKey);
        Assert.Equal(32, a.CacheKey.Length);
        Assert.Equal("https://GitHub.com/org/repo.git", a.Url);
        Assert.Equal("github.com", a.Host);
    }

    [Fact]
    public void Parse_SameUrlDifferentScope_DifferentCacheKey() =>
        Assert.NotEqual(SourceLocation.Parse("https://h/r", "ws1", Options).CacheKey,
            SourceLocation.Parse("https://h/r", "ws2", Options).CacheKey);

    [Theory]
    [InlineData("http://h/r")]
    [InlineData("ssh://h/r")]
    [InlineData("file:///tmp/r")]
    [InlineData("https://user:pw@h/r")]
    [InlineData("https://h/r?x=1")]
    [InlineData("https://h/r#f")]
    [InlineData("-https://h")]
    [InlineData("--upload-pack=/tmp/x")]
    [InlineData("ext::sh -c id")]
    [InlineData("not a url")]
    [InlineData("")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Parse_Rejects(string url) =>
        Assert.Equal(SourceErrorKind.InvalidInput, Throws(() => SourceLocation.Parse(url, "ws", Options)).Kind);

    [Fact]
    public void Parse_TooLong_Rejects() =>
        Throws(() => SourceLocation.Parse("https://h/" + new string('a', 500), "ws", Options));

    [Fact]
    public void Parse_EmptyScope_Rejects() => Throws(() => SourceLocation.Parse("https://h/r", " ", Options));

    [Fact]
    public void Parse_FileAllowedByOptions_Accepted()
    {
        var location = SourceLocation.Parse("file:///tmp/repo", "ws", new SourcesOptions { CacheDirectory = "/x", AllowedSchemes = ["file"] });
        Assert.Equal("file", location.Scheme);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-x")]
    [InlineData("a..b")]
    [InlineData("a b")]
    [InlineData("a~1")]
    [InlineData("a^")]
    [InlineData("a:b")]
    [InlineData("a\\b")]
    [InlineData("a\tb")]
    [InlineData("--upload-pack=/tmp/x")]
    [InlineData("main\n")]
    [InlineData("main\n--output=x")]
    [InlineData("main; id")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void ValidateRevision_Rejects(string revision) =>
        Assert.Equal(SourceErrorKind.InvalidInput, Throws(() => SourceInput.ValidateRevision(revision)).Kind);

    [Fact]
    public void ValidateRevision_TooLong_Rejects() => Throws(() => SourceInput.ValidateRevision(new string('a', 256)));

    [Theory]
    [InlineData("main")]
    [InlineData("feature/x")]
    [InlineData("v1.2.3")]
    [InlineData("refs/tags/v1")]
    [InlineData("HEAD")]
    public void ValidateRevision_Accepts(string revision) => SourceInput.ValidateRevision(revision);

    [Theory]
    [InlineData("/abs")]
    [InlineData("a/../b")]
    [InlineData("./a")]
    [InlineData("a//b")]
    [InlineData("a\\b")]
    [InlineData("-a")]
    [InlineData("--output=/tmp/x")]
    [InlineData("charts\n")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void NormalizeSubPath_Rejects(string path) =>
        Assert.Equal(SourceErrorKind.InvalidInput, Throws(() => SourceInput.NormalizeSubPath(path)).Kind);

    [Fact]
    public void NormalizeSubPath_TooLong_Rejects() => Throws(() => SourceInput.NormalizeSubPath(new string('a', 501)));

    [Theory]
    [InlineData("charts/app/", "charts/app")]
    [InlineData("charts", "charts")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeSubPath_Normalizes(string? input, string? expected) => Assert.Equal(expected, SourceInput.NormalizeSubPath(input));

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void HttpsToken_ToString_DoesNotContainToken()
    {
        SourceCredentials credentials = new SourceCredentials.HttpsToken("me", "s3cr3t-token");
        Assert.DoesNotContain("s3cr3t-token", credentials.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("github.com", "x-access-token")]
    [InlineData("gitlab.com", "oauth2")]
    [InlineData("bitbucket.org", "x-token-auth")]
    [InlineData("git.example.com", "git")]
    public void EffectiveUsername_EmptyUsername_DefaultByHost(string host, string expected) =>
        Assert.Equal(expected, new SourceCredentials.HttpsToken("", "t").EffectiveUsername(host));

    [Fact]
    public void EffectiveUsername_Given_Kept() => Assert.Equal("me", new SourceCredentials.HttpsToken("me", "t").EffectiveUsername("github.com"));

    [Fact]
    public void FromRecorded_ShortSha_Throws() => Throws(() => ResolvedRevision.FromRecorded("abc123", null));

    [Fact]
    public void FromRecorded_RefWithoutRefsPrefix_Throws() => Throws(() => ResolvedRevision.FromRecorded(new string('a', 40), "main"));

    [Fact]
    public void FromRecorded_Valid_Kept()
    {
        var sha = new string('b', 40);
        Assert.Equal(new ResolvedRevision(sha, "refs/heads/main"), ResolvedRevision.FromRecorded(sha, "refs/heads/main"));
    }

    [Theory]
    [InlineData("App")]
    [InlineData("")]
    [InlineData("app run")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void WorkOwner_InvalidKind_Throws(string kind) => Throws(() => new WorkOwner(kind, Guid.NewGuid()));

    [Fact]
    public void WorkOwner_DirectoryName_KindAndId()
    {
        var id = Guid.NewGuid();
        Assert.Equal($"app-run-{id:N}", new WorkOwner("app-run", id).DirectoryName);
    }
}
