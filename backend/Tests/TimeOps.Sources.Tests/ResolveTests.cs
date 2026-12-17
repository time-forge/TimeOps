using TimeOps.Security.Tests;
using TimeOps.Sources.Tests.Support;
using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class ResolveTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("timeops-resolve").FullName;
    private readonly GitRepoBuilder _repo;
    private readonly string _first;
    private readonly string _second;

    public ResolveTests()
    {
        _repo = GitRepoBuilder.Create(Path.Combine(_dir, "repo"));
        _first = _repo.Commit(new Dictionary<string, string> { ["a.txt"] = "1" }, "first");
        _repo.Tag("v1", annotated: false);
        _repo.Tag("v1-annotated", annotated: true);
        _second = _repo.Commit(new Dictionary<string, string> { ["a.txt"] = "2" }, "second");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SourcesOptions Options(string? gitPath = null) => new()
    {
        CacheDirectory = Path.Combine(_dir, "cache"),
        AllowedSchemes = ["file"],
        GitPath = gitPath ?? "git",
    };

    private Task<ResolvedRevision> Resolve(string revision, string? url = null, SourcesOptions? options = null)
    {
        options ??= Options();
        return new GitSources(options, TimeProvider.System)
            .ResolveAsync(SourceLocation.Parse(url ?? _repo.Url, "ws", options), SourceCredentials.None, revision, Ct);
    }

    private async Task<SourceErrorKind> Fails(string revision, string? url = null) =>
        (await Assert.ThrowsAsync<SourceException>(() => Resolve(revision, url))).Kind;

    [Fact]
    public async Task Resolve_Head_ReturnsDefaultBranchRef() =>
        Assert.Equal(new ResolvedRevision(_second, "refs/heads/main"), await Resolve("HEAD"));

    [Fact]
    public async Task Resolve_Branch_ReturnsBranchSha() =>
        Assert.Equal(new ResolvedRevision(_second, "refs/heads/main"), await Resolve("main"));

    [Fact]
    public async Task Resolve_Branch_WithSlash_ReturnsBranchSha()
    {
        _repo.Git("branch", "feature/x", _first);
        Assert.Equal(new ResolvedRevision(_first, "refs/heads/feature/x"), await Resolve("feature/x"));
    }

    [Fact]
    public async Task Resolve_LightweightTag_ReturnsCommitSha() =>
        Assert.Equal(new ResolvedRevision(_first, "refs/tags/v1"), await Resolve("v1"));

    [Fact]
    public async Task Resolve_AnnotatedTag_ReturnsPeeledCommitSha() =>
        Assert.Equal(new ResolvedRevision(_first, "refs/tags/v1-annotated"), await Resolve("v1-annotated"));

    [Fact]
    public async Task Resolve_FullRef_AsWritten() =>
        Assert.Equal(new ResolvedRevision(_first, "refs/tags/v1"), await Resolve("refs/tags/v1"));

    [Fact]
    public async Task Resolve_FullSha_NoNetwork()
    {
        var fake = new FakeGit(_dir);
        var result = await Resolve(_first.ToUpperInvariant(), options: Options(fake.Write()));

        Assert.Equal(new ResolvedRevision(_first, null), result);
        Assert.DoesNotContain(fake.Calls(), c => c.StartsWith("ls-remote", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Resolve_ShortSha_ThrowsRevisionNotFound() =>
        Assert.Equal(SourceErrorKind.RevisionNotFound, await Fails(_first[..7]));

    [Fact]
    public async Task Resolve_BranchAndTagSameName_ThrowsAmbiguous()
    {
        _repo.Branch("same");
        _repo.Tag("same", annotated: false);
        Assert.Equal(SourceErrorKind.AmbiguousRevision, await Fails("same"));
    }

    [Fact]
    public async Task Resolve_Missing_ThrowsRevisionNotFound() => Assert.Equal(SourceErrorKind.RevisionNotFound, await Fails("nope"));

    /// <summary>Legal characters of a branch name, so only looked up: no shell ever sees them.</summary>
    [Theory]
    [InlineData(";touch${IFS}MARK")]
    [InlineData("$(touch${IFS}MARK)")]
    [InlineData("`touch${IFS}MARK`")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Resolve_ShellSyntax_IsOnlyAName(string revision)
    {
        var marker = Path.Combine(_dir, "marker");

        Assert.Equal(SourceErrorKind.RevisionNotFound, await Fails(revision.Replace("MARK", marker, StringComparison.Ordinal)));
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task Resolve_InvalidRevision_ThrowsInvalidInput() => Assert.Equal(SourceErrorKind.InvalidInput, await Fails("-x"));

    [Fact]
    public async Task Resolve_EmptyRepository_ThrowsRevisionNotFound()
    {
        var empty = GitRepoBuilder.Create(Path.Combine(_dir, "empty"));
        Assert.Equal(SourceErrorKind.RevisionNotFound, await Fails("HEAD", empty.Url));
    }

    [Fact]
    public async Task Resolve_MissingRepository_ThrowsRepositoryNotFound() =>
        Assert.Equal(SourceErrorKind.RepositoryNotFound, await Fails("HEAD", new Uri(Path.Combine(_dir, "nope")).AbsoluteUri));

    [Fact]
    public void Constructor_InvalidOptions_Throws() =>
        Assert.Throws<ArgumentException>(() => new GitSources(new SourcesOptions(), TimeProvider.System));
}
