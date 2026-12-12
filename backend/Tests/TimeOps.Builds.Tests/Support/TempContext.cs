using System.Formats.Tar;
using System.IO.Compression;

namespace TimeOps.Builds.Tests.Support;

/// <summary>A temp build context directory; files are written relative to it. Deleted on dispose.</summary>
internal sealed class TempContext : IDisposable
{
    public const string SimpleDockerfile = "FROM alpine:3.20\nCOPY . /app\n";

    public TempContext()
    {
        Directory.CreateDirectory(Path);
    }

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "timeops-build-context-" + Guid.NewGuid().ToString("N"));

    public TempContext Write(string relativePath, string content)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return this;
    }

    /// <summary>The entry names of a <c>tar.gz</c> file (directories end with <c>/</c>), with their entry types.</summary>
    public static async Task<Dictionary<string, TarEntryType>> ReadArchiveAsync(string archivePath)
    {
        var entries = new Dictionary<string, TarEntryType>();
        await using var file = File.OpenRead(archivePath);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        await using var reader = new TarReader(gzip);
        while (await reader.GetNextEntryAsync() is { } entry)
            entries[entry.Name.TrimEnd('/')] = entry.EntryType;
        return entries;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
