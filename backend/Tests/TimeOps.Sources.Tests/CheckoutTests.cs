using TimeOps.Security.Tests;
using TimeOps.Sources.Cache;
using TimeOps.Sources.Tests.Support;
using Xunit;

namespace TimeOps.Sources.Tests;

public sealed class CheckoutTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("timeops-checkout").FullName;
    private readonly GitRepoBuilder _repo;
    private readonly FakeGit _fake;
    private string _sha;

    public CheckoutTests()
    {
        _repo = GitRepoBuilder.Create(Path.Combine(_dir, "repo"));
        _sha = _repo.Commit(new Dictionary<string, string>
        {
            ["README.md"] = "hello",
            ["charts/app/Chart.yaml"] = "name: app",
            ["charts/app/values prod.yaml"] = "a: 1",
            ["charts/app/ünïcode.yaml"] = "b: 2",
            ["charts/common/_helpers.tpl"] = "x",
        }, "Add the chart");
        _fake = new FakeGit(Directory.CreateDirectory(Path.Combine(_dir, "fake")).FullName);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SourcesOptions Options(bool fake = true) => new()
    {
        CacheDirectory = Path.Combine(_dir, "cache"),
        AllowedSchemes = ["file"],
        GitPath = fake ? _fake.Write() : "git",
    };

    private Task<SourceSnapshot> Checkout(string? subPath = null, WorkOwner? owner = null, SourcesOptions? options = null,
        CheckoutOptions? checkout = null, CancellationToken? ct = null)
    {
        options ??= Options();
        return new GitSources(options, TimeProvider.System).CheckoutAsync(SourceLocation.Parse(_repo.Url, "ws", options), SourceCredentials.None,
            new ResolvedRevision(_sha, "refs/heads/main"), checkout ?? new CheckoutOptions(subPath), owner ?? NewOwner(), ct ?? Ct);
    }

    private static WorkOwner NewOwner() => new("app-run", Guid.NewGuid());

    private async Task<SourceErrorKind> Fails(Func<Task> action) => (await Assert.ThrowsAsync<SourceException>(action)).Kind;

    private string WorkRoot => Path.Combine(_dir, "cache", CacheLayout.Work);
    private string[] WorkDirs() => Directory.Exists(WorkRoot) ? Directory.GetDirectories(WorkRoot) : [];

    [Fact]
    public async Task Checkout_WholeRepo_ExtractsFilesAndCommitInfo()
    {
        await using var snapshot = await Checkout();

        Assert.Equal("hello", File.ReadAllText(Path.Combine(snapshot.RootPath, "README.md")));
        Assert.False(Directory.Exists(Path.Combine(snapshot.RootPath, ".git")));
        Assert.Equal(_sha, snapshot.Commit.Sha);
        Assert.Equal("Test Author", snapshot.Commit.Author);
        Assert.Equal("Add the chart", snapshot.Commit.Subject);
        Assert.Equal(DateTimeKind.Utc, snapshot.Commit.CommittedAt.Kind);
        Assert.Equal(5, snapshot.FileCount);
    }

    [Fact]
    public async Task Checkout_SubPath_RootPathIsSubdirectory()
    {
        await using var snapshot = await Checkout("charts/app");

        Assert.True(File.Exists(Path.Combine(snapshot.RootPath, "Chart.yaml")));
        Assert.False(File.Exists(Path.Combine(snapshot.RootPath, "README.md")));
        Assert.Equal(3, snapshot.FileCount);
    }

    [Fact]
    public async Task Checkout_PaddingWrittenAfterTheEndMarker_StillSucceeds()
    {
        // git pads its tar with zeros after the end-of-archive marker; a reader that stops at the marker and closes the
        // pipe kills git with SIGPIPE (exit 141) when that padding comes late. The fake writes it a second later.
        _fake.Prelude = """
            case "$args" in *' archive '*)
              /usr/bin/env git "$@" || exit $?
              sleep 1
              head -c 10240 /dev/zero
              exit $?;;
            esac
            """;

        await using var snapshot = await Checkout();

        Assert.Equal(5, snapshot.FileCount);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Checkout_EndlessDataAfterTheEndMarker_ThrowsUnsafeContent()
    {
        // Reading the padding must not become an endless read: past 64 KiB after the marker the checkout stops.
        _fake.Prelude = """
            case "$args" in *' archive '*)
              /usr/bin/env git "$@" || exit $?
              head -c 1048576 /dev/zero
              exit 0;;
            esac
            """;

        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(() => Checkout()));
        Assert.Empty(WorkDirs());
    }

    [Fact]
    public async Task Checkout_SpacesAndUnicodeNames_Unchanged()
    {
        await using var snapshot = await Checkout("charts/app");

        Assert.Equal("a: 1", File.ReadAllText(Path.Combine(snapshot.RootPath, "values prod.yaml")));
        Assert.Equal("b: 2", File.ReadAllText(Path.Combine(snapshot.RootPath, "ünïcode.yaml")));
    }

    [Fact]
    public async Task Checkout_MissingSubPath_ThrowsPathNotFound()
    {
        Assert.Equal(SourceErrorKind.PathNotFound, await Fails(() => Checkout("charts/nope")));
        Assert.Empty(WorkDirs());
    }

    [Fact]
    public async Task Checkout_SymlinkInside_Kept()
    {
        _repo.Symlink("charts/app/link.yaml", "Chart.yaml");
        _sha = _repo.Commit(new Dictionary<string, string>(), "link");

        await using var snapshot = await Checkout("charts/app");

        Assert.Equal("name: app", File.ReadAllText(Path.Combine(snapshot.RootPath, "link.yaml")));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Checkout_SymlinkToSibling_ThrowsUnsafeContent()
    {
        _repo.Symlink("charts/app/common", "../common");
        _sha = _repo.Commit(new Dictionary<string, string>(), "sibling link");

        var error = await Assert.ThrowsAsync<SourceException>(() => Checkout("charts/app"));

        Assert.Equal(SourceErrorKind.UnsafeContent, error.Kind);
        Assert.Contains("common", error.Message, StringComparison.Ordinal);
        Assert.Empty(WorkDirs());
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Checkout_SymlinkAbsolute_ThrowsUnsafeContent()
    {
        _repo.Symlink("passwd", "/etc/passwd");
        _sha = _repo.Commit(new Dictionary<string, string>(), "absolute link");

        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(() => Checkout()));
    }

    /// <summary>
    /// Each link stays inside when read as text, but the second one walks back up through the first, which points up:
    /// the system follows "up" first, so "up/.." is the parent of the source root, not "a/…/j".
    /// </summary>
    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Checkout_SymlinkChainLeavingTheRoot_ThrowsUnsafeContent()
    {
        const string deep = "charts/app/a/b/c/d/e/f/g/h/i/j";
        var levels = string.Join('/', Enumerable.Repeat("..", 10));
        _repo.Symlink($"{deep}/up", levels);
        _repo.Symlink($"{deep}/leak.yaml", $"up/../{levels}/etc/hosts");
        _sha = _repo.Commit(new Dictionary<string, string>(), "link chain");

        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(() => Checkout("charts/app")));
        Assert.Empty(WorkDirs());
    }

    /// <summary>The same chain, with the link that points up first in the archive (it exists on disk when the other is checked).</summary>
    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Checkout_SymlinkChainUpLinkFirst_ThrowsUnsafeContent()
    {
        const string deep = "charts/app/a/b/c/d/e/f/g/h/i/j";
        var levels = string.Join('/', Enumerable.Repeat("..", 10));
        _repo.Symlink($"{deep}/0-up", levels);
        _repo.Symlink($"{deep}/leak.yaml", $"0-up/../{levels}/etc/hosts");
        _sha = _repo.Commit(new Dictionary<string, string>(), "link chain");

        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(() => Checkout("charts/app")));
        Assert.Empty(WorkDirs());
    }

    [Theory]
    [InlineData("templates/../Chart.yaml")]
    [InlineData("x/./../Chart.yaml")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Checkout_SymlinkDotDotAfterAName_ThrowsUnsafeContent(string target)
    {
        _repo.Symlink("charts/app/link.yaml", target);
        _sha = _repo.Commit(new Dictionary<string, string>(), "dot dot after a name");

        var error = await Assert.ThrowsAsync<SourceException>(() => Checkout("charts/app"));

        Assert.Equal(SourceErrorKind.UnsafeContent, error.Kind);
        Assert.Contains("link.yaml", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Checkout_SymlinkLoop_ThrowsUnsafeContent()
    {
        _repo.Symlink("charts/app/a", "b");
        _repo.Symlink("charts/app/b", "a");
        _sha = _repo.Commit(new Dictionary<string, string>(), "loop");

        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(() => Checkout("charts/app")));
        Assert.Empty(WorkDirs());
    }

    [Fact]
    public async Task Checkout_SymlinkUpThenDown_Kept()
    {
        _repo.Symlink("charts/app/templates/deep/values.yaml", "../../values prod.yaml");
        _repo.Symlink("charts/app/current", "templates/deep");
        _sha = _repo.Commit(new Dictionary<string, string>(), "up then down");

        await using var snapshot = await Checkout("charts/app");

        Assert.Equal("a: 1", File.ReadAllText(Path.Combine(snapshot.RootPath, "current", "values.yaml")));
    }

    /// <summary>A link to a link, and a dangling one through a file (ENOTDIR on disk): both inside, both kept.</summary>
    [Fact]
    public async Task Checkout_SymlinkToALinkAndThroughAFile_Kept()
    {
        _repo.Symlink("charts/app/first.yaml", "./Chart.yaml");
        _repo.Symlink("charts/app/second.yaml", "first.yaml");
        _repo.Symlink("charts/app/broken", "Chart.yaml/x");
        _sha = _repo.Commit(new Dictionary<string, string>(), "links to links");

        await using var snapshot = await Checkout("charts/app");

        Assert.Equal("name: app", File.ReadAllText(Path.Combine(snapshot.RootPath, "second.yaml")));
    }

    [Fact]
    public async Task Checkout_LimitExceeded_DeletesWorkDir()
    {
        var options = Options();
        options.MaxFiles = 2;

        Assert.Equal(SourceErrorKind.LimitExceeded, await Fails(() => Checkout(options: options)));
        Assert.Empty(WorkDirs());
    }

    [Fact]
    public async Task Checkout_Cancelled_NoWorkDirAndLockReleased()
    {
        _fake.SleepWhen = "archive";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Checkout(ct: cts.Token));

        Assert.Empty(WorkDirs());
        await using var snapshot = await Checkout(options: Options(fake: false));
        Assert.Equal(_sha, snapshot.Commit.Sha);
    }

    [Fact]
    public async Task Checkout_SameOwnerTwice_ThrowsInvalidInput()
    {
        var owner = NewOwner();
        await using var first = await Checkout(owner: owner);

        Assert.Equal(SourceErrorKind.InvalidInput, await Fails(() => Checkout(owner: owner)));
        Assert.True(Directory.Exists(first.WorkDirectory));
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    [InlineData(false, false, 10)]
    public async Task Checkout_ReservedOptions_ThrowNotSupported(bool submodules, bool lfs, int? depth) =>
        Assert.Equal(SourceErrorKind.NotSupported, await Fails(() => Checkout(checkout: new CheckoutOptions(null, submodules, lfs, depth))));

    [Fact]
    public async Task Checkout_TwoParallelSameRepo_FetchOnce()
    {
        var options = Options();
        var a = Checkout(options: options);
        var b = Checkout(options: options);
        await using var first = await a;
        await using var second = await b;

        Assert.Single(_fake.Calls(), c => c.Contains(" fetch ", StringComparison.Ordinal));
        Assert.NotEqual(first.RootPath, second.RootPath);
    }

    [Fact]
    public async Task Dispose_DeletesWorkDir_Idempotent()
    {
        var snapshot = await Checkout();
        var workDir = snapshot.WorkDirectory;

        await snapshot.DisposeAsync();
        await snapshot.DisposeAsync();

        Assert.False(Directory.Exists(workDir));
    }

    [Fact]
    public async Task Checkout_NewOwner_WritesOwnerFile()
    {
        var owner = NewOwner();
        await using var snapshot = await Checkout(owner: owner);

        var read = await TimeOps.Sources.Snapshots.OwnerFile.TryReadAsync(snapshot.WorkDirectory, Ct);
        Assert.Equal(owner, read!.Value.Owner);
    }
}
