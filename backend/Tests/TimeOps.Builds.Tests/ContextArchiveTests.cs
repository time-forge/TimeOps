using System.Formats.Tar;
using TimeOps.Builds.Tests.Support;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Builds.Tests;

public sealed class ContextArchiveTests : IDisposable
{
    private readonly TempContext _context = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_WithDockerIgnore_PacksOnlyIncludedFilesAndDockerfile()
    {
        _context.Write("Dockerfile", TempContext.SimpleDockerfile)
            .Write(".dockerignore", "*\n!src\n")
            .Write("src/main.go", "package main")
            .Write("src/lib/util.go", "package lib")
            .Write("README.md", "readme")
            .Write("node_modules/x/index.js", "x");

        using var archive = await ContextArchive.CreateAsync(_context.Path, "Dockerfile", BuildRequest.DefaultMaxContextBytes, Ct);
        var entries = await TempContext.ReadArchiveAsync(archive.FilePath);

        Assert.Equal(["Dockerfile", "src", "src/lib", "src/lib/util.go", "src/main.go"], entries.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(TarEntryType.Directory, entries["src"]);
    }

    [Fact]
    public async Task Create_WithoutDockerIgnore_PacksEverything()
    {
        _context.Write("Dockerfile", TempContext.SimpleDockerfile).Write("a/b.txt", "b");

        using var archive = await ContextArchive.CreateAsync(_context.Path, "Dockerfile", BuildRequest.DefaultMaxContextBytes, Ct);
        var entries = await TempContext.ReadArchiveAsync(archive.FilePath);

        Assert.Equal(["Dockerfile", "a", "a/b.txt"], entries.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(TempContext.SimpleDockerfile.Length + 1, archive.Bytes);
    }

    [Fact]
    public async Task Create_WithIgnoredDockerfileInSubdirectory_StillPacksIt()
    {
        _context.Write("docker/api.Dockerfile", "FROM x\n").Write(".dockerignore", "docker\n").Write("docker/other.txt", "o");

        using var archive = await ContextArchive.CreateAsync(_context.Path, "docker/api.Dockerfile", BuildRequest.DefaultMaxContextBytes, Ct);
        var entries = await TempContext.ReadArchiveAsync(archive.FilePath);

        Assert.Contains("docker/api.Dockerfile", entries.Keys);
        Assert.DoesNotContain("docker/other.txt", entries.Keys);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Create_WithSymlink_StoresTheLinkNotItsTarget()
    {
        _context.Write("Dockerfile", TempContext.SimpleDockerfile);
        File.CreateSymbolicLink(Path.Combine(_context.Path, "passwd"), "/etc/passwd");
        Directory.CreateSymbolicLink(Path.Combine(_context.Path, "etc"), "/etc");

        using var archive = await ContextArchive.CreateAsync(_context.Path, "Dockerfile", BuildRequest.DefaultMaxContextBytes, Ct);
        var entries = await TempContext.ReadArchiveAsync(archive.FilePath);

        Assert.Equal(TarEntryType.SymbolicLink, entries["passwd"]);
        Assert.Equal(TarEntryType.SymbolicLink, entries["etc"]);
        Assert.DoesNotContain(entries.Keys, k => k.StartsWith("etc/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Create_OverSizeLimit_ThrowsContextTooLarge()
    {
        _context.Write("Dockerfile", TempContext.SimpleDockerfile).Write("big.bin", new string('x', 2048));

        var e = await Assert.ThrowsAsync<BuildException>(() => ContextArchive.CreateAsync(_context.Path, "Dockerfile", 1024, Ct));

        Assert.Equal(BuildFailure.ContextTooLarge, e.Failure);
    }

    [Fact]
    public async Task Dispose_AfterCreate_DeletesTheArchive()
    {
        _context.Write("Dockerfile", TempContext.SimpleDockerfile);
        var archive = await ContextArchive.CreateAsync(_context.Path, "Dockerfile", BuildRequest.DefaultMaxContextBytes, Ct);
        Assert.True(File.Exists(archive.FilePath));

        archive.Dispose();

        Assert.False(File.Exists(archive.FilePath));
    }

    public void Dispose() => _context.Dispose();
}
