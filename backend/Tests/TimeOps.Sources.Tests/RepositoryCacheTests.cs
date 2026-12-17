using System.Text.Json;
using TimeOps.Security.Tests;
using TimeOps.Sources.Cache;
using TimeOps.Sources.Git;
using TimeOps.Sources.Tests.Support;
using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class RepositoryCacheTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("timeops-cache").FullName;
    private readonly GitRepoBuilder _repo;
    private readonly string _first;
    private readonly string _second;
    private readonly FakeGit _fake;

    public RepositoryCacheTests()
    {
        _repo = GitRepoBuilder.Create(Path.Combine(_dir, "repo"));
        _first = _repo.Commit(new Dictionary<string, string> { ["a.txt"] = "1" }, "first");
        _second = _repo.Commit(new Dictionary<string, string> { ["a.txt"] = "2" }, "second");
        _fake = new FakeGit(Directory.CreateDirectory(Path.Combine(_dir, "fake")).FullName);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SourcesOptions Options() => new()
    {
        CacheDirectory = Path.Combine(_dir, "cache"),
        AllowedSchemes = ["file"],
        GitPath = _fake.Write(),
    };

    private (RepositoryCache Cache, SourceLocation Source, SourcesOptions Options) Create()
    {
        var options = Options();
        return (new RepositoryCache(options, new GitRunner(options), TimeProvider.System), SourceLocation.Parse(_repo.Url, "ws", options), options);
    }

    private static bool HasCommit(string repoDir, string sha) =>
        new GitRepoBuilderProbe(repoDir).Has(sha);

    private string[] Fetches() => [.. _fake.Calls().Where(c => c.Contains(" fetch ", StringComparison.Ordinal))];

    [Fact]
    public async Task EnsureCommit_FirstTime_FetchesAndCreatesInfo()
    {
        var (cache, source, options) = Create();

        var repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, "refs/heads/main"), Ct);

        Assert.Equal(CacheLayout.RepoDir(options, source.CacheKey), repoDir);
        Assert.True(HasCommit(repoDir, _second));
        var info = JsonSerializer.Deserialize<CacheEntryInfo>(File.ReadAllText(Path.Combine(repoDir, CacheLayout.Info)))!;
        Assert.Equal(source.NormalizedUrl, info.NormalizedUrl);
        Assert.Equal("ws", info.Scope);
        Assert.Single(Fetches());
    }

    [Fact]
    public async Task EnsureCommit_CachedCommit_NoFetch()
    {
        var (cache, source, _) = Create();
        await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, null), Ct);

        await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, null), Ct);

        Assert.Single(Fetches());
    }

    [Fact]
    public async Task EnsureCommit_NewCommitOnBranch_FetchesAgain()
    {
        var (cache, source, _) = Create();
        await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, null), Ct);
        var third = _repo.Commit(new Dictionary<string, string> { ["a.txt"] = "3" }, "third");

        var repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(third, null), Ct);

        Assert.True(HasCommit(repoDir, third));
        Assert.Equal(2, Fetches().Length);
    }

    [Fact]
    public async Task EnsureCommit_OldShaNotAtTip_Fetched()
    {
        var (cache, source, _) = Create();
        await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, null), Ct);

        var repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_first, null), Ct);

        Assert.True(HasCommit(repoDir, _first));
    }

    [Fact]
    public async Task EnsureCommit_ServerRefusesShaFetch_FallsBackToFullFetch()
    {
        _fake.FailWhen = "--depth 1";
        _fake.FailStderr = $"error: Server does not allow request for unadvertised object {_first}";
        var (cache, source, _) = Create();

        var repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_first, null), Ct);

        Assert.True(HasCommit(repoDir, _first));
        Assert.Contains(Fetches(), f => f.Contains("+refs/heads/*:refs/remotes/origin/*", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EnsureCommit_ShallowCacheThenFullFetch_GetsOlderCommit()
    {
        var (cache, source, _) = Create();
        await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, null), Ct);
        _fake.FailWhen = "--depth 1";
        _fake.FailStderr = "error: Server does not allow request for unadvertised object";

        var repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_first, null), Ct);

        Assert.True(HasCommit(repoDir, _first));
    }

    [Fact]
    public async Task EnsureCommit_UnknownSha_ThrowsRevisionNotFound()
    {
        var (cache, source, _) = Create();
        var error = await Assert.ThrowsAsync<SourceException>(() =>
            cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(new string('d', 40), null), Ct));
        Assert.Equal(SourceErrorKind.RevisionNotFound, error.Kind);
    }

    [Fact]
    public async Task EnsureCommit_AuthFailure_NoFallback()
    {
        _fake.FailWhen = "fetch";
        _fake.FailStderr = "fatal: Authentication failed for 'https://h/r/'";
        var (cache, source, _) = Create();

        var error = await Assert.ThrowsAsync<SourceException>(() =>
            cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_first, null), Ct));

        Assert.Equal(SourceErrorKind.AuthenticationFailed, error.Kind);
        Assert.Single(Fetches());
    }

    [Fact]
    public async Task EnsureCommit_CorruptCache_RefetchesOnce()
    {
        var (cache, source, options) = Create();
        var repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, null), Ct);
        File.Delete(Path.Combine(repoDir, "HEAD"));
        Directory.Delete(Path.Combine(repoDir, "objects"), recursive: true);

        repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, null), Ct);

        Assert.True(HasCommit(repoDir, _second));
    }

    [Fact]
    public async Task EnsureCommit_StaleGitLockFiles_Removed()
    {
        var (cache, source, _) = Create();
        var repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_second, null), Ct);
        File.WriteAllText(Path.Combine(repoDir, "shallow.lock"), "");
        File.WriteAllText(Path.Combine(repoDir, "packed-refs.lock"), "");
        var third = _repo.Commit(new Dictionary<string, string> { ["a.txt"] = "3" }, "third");

        repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(third, null), Ct);

        Assert.True(HasCommit(repoDir, third));
    }

    [Fact]
    public async Task EnsureCommit_ShaFetchNotFound_FallsBackToFullFetch()
    {
        _fake.FailWhen = "--depth 1";
        _fake.FailStderr = "fatal: remote error: object not found";
        var (cache, source, _) = Create();

        var repoDir = await cache.EnsureCommitAsync(source, SourceCredentials.None, new ResolvedRevision(_first, null), Ct);

        Assert.True(HasCommit(repoDir, _first));
    }

    [Fact]
    public async Task Lock_SecondAcquire_WaitsUntilReleased()
    {
        var file = Path.Combine(_dir, "x.lock");
        var first = await RepositoryLock.AcquireAsync(file, TimeSpan.FromSeconds(10), Ct);
        var second = RepositoryLock.AcquireAsync(file, TimeSpan.FromSeconds(10), Ct);

        Assert.False(second.IsCompleted);
        await first.DisposeAsync();
        await using var acquired = await second;
    }

    [Fact]
    public async Task Lock_WaitExceeded_ThrowsTimedOut()
    {
        var file = Path.Combine(_dir, "y.lock");
        await using var held = await RepositoryLock.AcquireAsync(file, TimeSpan.FromSeconds(10), Ct);

        var error = await Assert.ThrowsAsync<SourceException>(() => RepositoryLock.AcquireAsync(file, TimeSpan.FromMilliseconds(300), Ct));
        Assert.Equal(SourceErrorKind.TimedOut, error.Kind);
    }

    [Fact]
    public async Task TryAcquire_Held_ReturnsNull()
    {
        var file = Path.Combine(_dir, "z.lock");
        await using var held = await RepositoryLock.AcquireAsync(file, TimeSpan.FromSeconds(10), Ct);
        Assert.Null(RepositoryLock.TryAcquire(file));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void CacheRoot_CreatedWithMode0700()
    {
        var options = Options();
        CacheLayout.EnsureRoot(options);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(options.CacheDirectory));
    }

    /// <summary>Checks a commit with the plain git (outside the engine).</summary>
    private sealed class GitRepoBuilderProbe(string gitDir)
    {
        public bool Has(string sha)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git") { RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var a in new[] { "--git-dir", gitDir, "cat-file", "-e", sha + "^{commit}" }) start.ArgumentList.Add(a);
            using var process = System.Diagnostics.Process.Start(start)!;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
    }
}
