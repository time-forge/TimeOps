using TimeOps.Sources.Cache;
using TimeOps.Sources.Snapshots;
using TimeOps.Sources.Tests.Support;
using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class PruneTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("timeops-prune").FullName;
    private readonly GitRepoBuilder _repo;
    private readonly string _sha;
    private readonly FakeGit _fake;
    private readonly FakeTime _time = new(new DateTime(2026, 11, 12, 8, 0, 0, DateTimeKind.Utc));
    private readonly SourcesOptions _options;
    private readonly GitSources _sources;

    public PruneTests()
    {
        _repo = GitRepoBuilder.Create(Path.Combine(_dir, "repo"));
        _sha = _repo.Commit(new Dictionary<string, string> { ["a.txt"] = "a" }, "first");
        _fake = new FakeGit(Directory.CreateDirectory(Path.Combine(_dir, "fake")).FullName);
        _options = new SourcesOptions { CacheDirectory = Path.Combine(_dir, "cache"), AllowedSchemes = ["file"], GitPath = _fake.Write() };
        _sources = new GitSources(_options, _time);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Func<WorkOwner, CancellationToken, Task<bool>> Active(params WorkOwner[] active) =>
        (owner, _) => Task.FromResult(active.Contains(owner));

    private SourceLocation Location(string scope = "ws") => SourceLocation.Parse(_repo.Url, scope, _options);

    /// <summary>Checks out and keeps the work directory (as if the process died before dispose).</summary>
    private async Task<(WorkOwner Owner, string WorkDir)> Abandoned(string scope = "ws")
    {
        var owner = new WorkOwner("app-run", Guid.NewGuid());
        var snapshot = await _sources.CheckoutAsync(Location(scope), SourceCredentials.None, new ResolvedRevision(_sha, null), new CheckoutOptions(), owner, Ct);
        return (owner, snapshot.WorkDirectory);
    }

    private string RepoDir(string scope = "ws") => CacheLayout.RepoDir(_options, Location(scope).CacheKey);

    [Fact]
    public async Task Prune_InactiveOwner_DeletesWorkDir()
    {
        var (_, workDir) = await Abandoned();
        var result = await _sources.PruneAsync(Active(), Ct);

        Assert.False(Directory.Exists(workDir));
        Assert.Equal(1, result.WorkDirsDeleted);
    }

    [Fact]
    public async Task Prune_ActiveOwner_Keeps()
    {
        var (owner, workDir) = await Abandoned();
        await _sources.PruneAsync(Active(owner), Ct);
        Assert.True(Directory.Exists(workDir));
    }

    [Fact]
    public async Task Prune_ActiveButOlderThanMaxAge_Deletes()
    {
        var (owner, workDir) = await Abandoned();
        _time.Advance(TimeSpan.FromHours(_options.MaxWorkAgeHours + 1));

        await _sources.PruneAsync(Active(owner), Ct);

        Assert.False(Directory.Exists(workDir));
    }

    [Fact]
    public async Task Prune_NoOwnerFile_Deletes()
    {
        var (owner, workDir) = await Abandoned();
        File.Delete(Path.Combine(workDir, CacheLayout.OwnerFile));

        await _sources.PruneAsync(Active(owner), Ct);

        Assert.False(Directory.Exists(workDir));
    }

    [Fact]
    public async Task Prune_RepoUnusedTooLong_Evicts()
    {
        await Abandoned();
        _time.Advance(TimeSpan.FromDays(_options.CacheMaxAgeDays + 1));

        var result = await _sources.PruneAsync(Active(), Ct);

        Assert.False(Directory.Exists(RepoDir()));
        Assert.Equal(1, result.ReposEvicted);
        Assert.True(result.BytesFreed > 0);
    }

    [Fact]
    public async Task Prune_RecentRepo_Kept()
    {
        await Abandoned();
        _time.Advance(TimeSpan.FromDays(_options.CacheMaxAgeDays - 1));

        await _sources.PruneAsync(Active(), Ct);

        Assert.True(Directory.Exists(RepoDir()));
    }

    [Fact]
    public async Task Prune_OverSizeCap_EvictsLeastRecentlyUsed()
    {
        await Abandoned("old");
        _time.Advance(TimeSpan.FromHours(1));
        await Abandoned("new");
        var newSize = Directory.EnumerateFiles(RepoDir("new"), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        _options.CacheMaxBytes = newSize + 1;

        var result = await _sources.PruneAsync(Active(), Ct);

        Assert.False(Directory.Exists(RepoDir("old")));
        Assert.True(Directory.Exists(RepoDir("new")));
        Assert.Equal(1, result.ReposEvicted);
    }

    [Fact]
    public async Task Prune_LockedRepo_SkippedAndCounted()
    {
        await Abandoned();
        _time.Advance(TimeSpan.FromDays(_options.CacheMaxAgeDays + 1));
        await using var held = await RepositoryLock.AcquireAsync(CacheLayout.LockFile(_options, Location().CacheKey), TimeSpan.FromSeconds(5), Ct);

        var result = await _sources.PruneAsync(Active(), Ct);

        Assert.True(Directory.Exists(RepoDir()));
        Assert.Equal(1, result.ReposSkippedLocked);
    }

    [Fact]
    public async Task Prune_KeptRepo_RunsGcOncePerDay()
    {
        await Abandoned();
        int Gcs() => _fake.Calls().Count(c => c.Contains(" gc ", StringComparison.Ordinal));

        await _sources.PruneAsync(Active(), Ct);
        await _sources.PruneAsync(Active(), Ct);
        Assert.Equal(1, Gcs());

        _time.Advance(TimeSpan.FromDays(1.5));
        await _sources.PruneAsync(Active(), Ct);
        Assert.Equal(2, Gcs());
    }

    [Fact]
    public async Task Prune_AfterGc_CommitStillCached()
    {
        await Abandoned();
        await _sources.PruneAsync(Active(), Ct);
        var fetches = _fake.Calls().Count(c => c.Contains(" fetch ", StringComparison.Ordinal));

        await using var snapshot = await _sources.CheckoutAsync(Location(), SourceCredentials.None, new ResolvedRevision(_sha, null),
            new CheckoutOptions(), new WorkOwner("app-run", Guid.NewGuid()), Ct);

        Assert.Equal(fetches, _fake.Calls().Count(c => c.Contains(" fetch ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task RemoveScope_DeletesOnlyThatScope()
    {
        await Abandoned("a");
        await Abandoned("b");

        await _sources.RemoveScopeAsync("a", Ct);

        Assert.False(Directory.Exists(RepoDir("a")));
        Assert.True(Directory.Exists(RepoDir("b")));
    }

    [Fact]
    public async Task Remove_DeletesEntry()
    {
        await Abandoned();
        await _sources.RemoveAsync(Location(), Ct);
        Assert.False(Directory.Exists(RepoDir()));
    }

    [Fact]
    public async Task Prune_EmptyCache_NothingToDo() =>
        Assert.Equal(new PruneResult(0, 0, 0, 0), await _sources.PruneAsync(Active(), Ct));
}
