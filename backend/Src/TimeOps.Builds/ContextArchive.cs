using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;

namespace TimeOps.Builds;

/// <summary>
/// The build context packed into a private temp <c>tar.gz</c> (spec "How a build runs" 1): <c>.dockerignore</c> applied,
/// the Dockerfile always kept, symlinks stored as links (never followed). Disposing deletes the file.
/// </summary>
internal sealed class ContextArchive : IDisposable
{
    private const string FilePrefix = "timeops-build-";
    private const string FileExtension = ".tar.gz";
    private const char Separator = '/';
    private const string TooLargeMessage = "The build context is larger than {0} bytes after .dockerignore. Exclude files with a .dockerignore.";

    private ContextArchive(string path, long bytes)
    {
        FilePath = path;
        Bytes = bytes;
    }

    public string FilePath { get; }

    /// <summary>Uncompressed size of the packed files.</summary>
    public long Bytes { get; }

    public static async Task<ContextArchive> CreateAsync(string contextPath, string dockerfilePath, long maxBytes, CancellationToken ct)
    {
        var root = Path.GetFullPath(contextPath);
        var ignore = await ReadIgnoreAsync(root, ct);
        var entries = new List<(string FullPath, string Name)>();
        long bytes = 0;
        Collect(new DirectoryInfo(root), string.Empty, ignore, dockerfilePath, entries, ref bytes, maxBytes);
        entries.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        var path = Path.Combine(Path.GetTempPath(), FilePrefix + Guid.NewGuid().ToString("N") + FileExtension);
        try
        {
            await using (var file = new FileStream(path, new FileStreamOptions
                         {
                             Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                         }))
            await using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
            await using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: false))
            {
                foreach (var (fullPath, name) in entries)
                    await tar.WriteEntryAsync(fullPath, name, ct);
            }
            return new ContextArchive(path, bytes);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    private static async Task<DockerIgnore> ReadIgnoreAsync(string root, CancellationToken ct)
    {
        var path = Path.Combine(root, DockerIgnore.FileName);
        return File.Exists(path) ? DockerIgnore.Parse(await File.ReadAllTextAsync(path, ct)) : DockerIgnore.Empty;
    }

    private static void Collect(DirectoryInfo directory, string prefix, DockerIgnore ignore, string dockerfilePath,
        List<(string, string)> entries, ref long bytes, long maxBytes)
    {
        foreach (var item in directory.EnumerateFileSystemInfos())
        {
            var name = prefix + item.Name;
            var excluded = ignore.IsExcluded(name) && name != dockerfilePath;
            var isLink = item.LinkTarget is not null;
            if (item is DirectoryInfo sub && !isLink)
            {
                // An excluded directory is skipped unless a "!" pattern may re-include something under it.
                if (excluded && !ignore.HasExceptions && !dockerfilePath.StartsWith(name + Separator, StringComparison.Ordinal)) continue;
                if (!excluded) entries.Add((item.FullName, name));
                Collect(sub, name + Separator, ignore, dockerfilePath, entries, ref bytes, maxBytes);
                continue;
            }
            if (excluded) continue;
            if (!isLink && item is FileInfo file)
            {
                bytes += file.Length;
                if (bytes > maxBytes)
                    throw new BuildException(BuildFailure.ContextTooLarge, string.Format(CultureInfo.InvariantCulture, TooLargeMessage, maxBytes));
            }
            entries.Add((item.FullName, name));
        }
    }

    public void Dispose()
    {
        try
        {
            File.Delete(FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
