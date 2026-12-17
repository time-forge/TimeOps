using System.Formats.Tar;
using TimeOps.Security.Tests;
using TimeOps.Sources.Snapshots;
using Xunit;

namespace TimeOps.Sources.Tests;

/// <summary>The extractor on hand-built tars: what git archive would never produce must still be refused.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SnapshotExtractorTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("timeops-extract").FullName;
    private string Src => Path.Combine(_dir, "src");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static MemoryStream Tar(params TarEntry[] entries)
    {
        var stream = new MemoryStream();
        using (var writer = new TarWriter(stream, TarEntryFormat.Pax, leaveOpen: true))
            foreach (var entry in entries) writer.WriteEntry(entry);
        stream.Position = 0;
        return stream;
    }

    private static PaxTarEntry File(string name, int bytes = 1, UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite) =>
        new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(new byte[bytes]), Mode = mode };

    private Task<(int Files, long Bytes)> Extract(Stream tar, SourcesOptions? options = null, string? root = null)
    {
        options ??= new SourcesOptions { CacheDirectory = _dir };
        Directory.CreateDirectory(Src);
        return new SnapshotExtractor(options).ExtractAsync(tar, Src, root ?? Src, Ct);
    }

    private async Task<SourceErrorKind> Fails(Stream tar, SourcesOptions? options = null) =>
        (await Assert.ThrowsAsync<SourceException>(() => Extract(tar, options))).Kind;

    [Fact]
    public async Task Extract_FilesAndDirectories_CountsAndWrites()
    {
        var (files, bytes) = await Extract(Tar(new PaxTarEntry(TarEntryType.Directory, "a/"), File("a/b.txt", 3), File("c.txt", 2)));

        Assert.Equal((2, 5L), (files, bytes));
        Assert.True(System.IO.File.Exists(Path.Combine(Src, "a", "b.txt")));
    }

    [Fact]
    public async Task Extract_DotDotPath_ThrowsUnsafeContent() => Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(Tar(File("../evil.txt"))));

    [Fact]
    public async Task Extract_AbsolutePath_ThrowsUnsafeContent() => Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(Tar(File("/tmp/evil.txt"))));

    [Fact]
    public async Task Extract_HardLink_ThrowsUnsafeContent() =>
        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(Tar(File("a.txt"), new PaxTarEntry(TarEntryType.HardLink, "b.txt") { LinkName = "a.txt" })));

    [Fact]
    public async Task Extract_Fifo_ThrowsUnsafeContent() =>
        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(Tar(new PaxTarEntry(TarEntryType.Fifo, "pipe"))));

    [Fact]
    public async Task Extract_SymlinkEscaping_ThrowsUnsafeContent() =>
        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(Tar(new PaxTarEntry(TarEntryType.SymbolicLink, "a/link") { LinkName = "../../etc" })));

    [Fact]
    public async Task Extract_SymlinkInside_Written()
    {
        await Extract(Tar(File("a/target.txt"), new PaxTarEntry(TarEntryType.SymbolicLink, "a/link") { LinkName = "target.txt" }));
        Assert.Equal("target.txt", new FileInfo(Path.Combine(Src, "a", "link")).LinkTarget);
    }

    [Fact]
    public async Task Extract_WriteThroughEarlierSymlink_ThrowsUnsafeContent()
    {
        // a -> . and a/b -> .. pass a lexical check, but a/b really lands at src/b pointing above src.
        var tar = Tar(
            new PaxTarEntry(TarEntryType.SymbolicLink, "a") { LinkName = "." },
            new PaxTarEntry(TarEntryType.SymbolicLink, "a/b") { LinkName = ".." },
            File("a/b/evil.txt"));

        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(tar));
        Assert.False(System.IO.File.Exists(Path.Combine(_dir, "evil.txt")));
    }

    [Fact]
    public async Task Extract_DuplicateEntry_ThrowsUnsafeContent() =>
        Assert.Equal(SourceErrorKind.UnsafeContent, await Fails(Tar(File("a.txt"), File("a.txt"))));

    [Fact]
    public async Task Extract_TooManyFiles_ThrowsLimitExceeded() =>
        Assert.Equal(SourceErrorKind.LimitExceeded, await Fails(Tar(File("a"), File("b"), File("c")), new SourcesOptions { CacheDirectory = _dir, MaxFiles = 2 }));

    [Fact]
    public async Task Extract_FileTooLarge_ThrowsLimitExceeded() =>
        Assert.Equal(SourceErrorKind.LimitExceeded, await Fails(Tar(File("a", 11)), new SourcesOptions { CacheDirectory = _dir, MaxFileBytes = 10 }));

    [Fact]
    public async Task Extract_SnapshotTooLarge_ThrowsLimitExceeded() =>
        Assert.Equal(SourceErrorKind.LimitExceeded, await Fails(Tar(File("a", 6), File("b", 6)), new SourcesOptions { CacheDirectory = _dir, MaxSnapshotBytes = 10 }));

    [Fact]
    public async Task Extract_ExecutableBit_Mode0755()
    {
        await Extract(Tar(File("run.sh", 1, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute), File("plain.txt")));

        const UnixFileMode rwx = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead
            | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        Assert.Equal(rwx, System.IO.File.GetUnixFileMode(Path.Combine(Src, "run.sh")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
            System.IO.File.GetUnixFileMode(Path.Combine(Src, "plain.txt")));
    }
}
