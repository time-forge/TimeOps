using System.Formats.Tar;
using System.Globalization;

namespace TimeOps.Sources.Snapshots;

/// <summary>
/// Writes a <c>git archive</c> tar under <c>src/</c>, entry by entry, refusing anything that could escape it: paths
/// outside, symlinks whose target leaves the snapshot root, hard links and special files. Limits are checked before
/// each entry is written.
/// </summary>
internal sealed class SnapshotExtractor(SourcesOptions options)
{
    private const UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    private const UnixFileMode ExecutableMode = FileMode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
    private const UnixFileMode AnyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
    private const string OutsideFormat = "'{0}' is outside the repository.";
    private const string LinkOutsideFormat = "Symlink '{0}' points outside the source path.";
    private const string UnsupportedEntryFormat = "'{0}' is a {1}; only files, directories and symlinks are allowed.";
    private const string TooManyFilesFormat = "The source has more than {0} files.";
    private const string FileTooLargeFormat = "'{0}' is larger than {1} bytes.";
    private const string TooLargeFormat = "The source is larger than {0} bytes.";
    private const string ThroughLinkFormat = "'{0}' goes through a symlink.";
    private const string DuplicateFormat = "'{0}' appears twice (or differs only in case or Unicode form).";

    /// <param name="srcRoot">The directory entries are written under (<c>work/…/src</c>).</param>
    /// <param name="rootPath">The snapshot root symlinks must stay inside (<c>src/&lt;SubPath&gt;</c>).</param>
    public async Task<(int Files, long Bytes)> ExtractAsync(Stream tar, string srcRoot, string rootPath, CancellationToken ct)
    {
        var src = Path.GetFullPath(srcRoot);
        var root = Path.GetFullPath(rootPath);
        var files = 0;
        long bytes = 0;
        await using var reader = new TarReader(tar, leaveOpen: true);
        while (await reader.GetNextEntryAsync(copyData: false, ct) is { } entry)
        {
            if (entry.EntryType is TarEntryType.GlobalExtendedAttributes) continue;
            var target = Inside(src, entry.Name);
            // Lexical checks are not enough once links exist on disk: never write through one, never overwrite.
            EnsureNoLinkOnPath(src, entry.EntryType == TarEntryType.Directory ? target : Path.GetDirectoryName(target)!, entry.Name);
            if (entry.EntryType != TarEntryType.Directory && Occupied(target))
                throw new SourceException(SourceErrorKind.UnsafeContent, string.Format(CultureInfo.InvariantCulture, DuplicateFormat, entry.Name));
            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    Directory.CreateDirectory(target);
                    break;
                case TarEntryType.RegularFile or TarEntryType.V7RegularFile:
                    if (++files > options.MaxFiles) throw Limit(TooManyFilesFormat, options.MaxFiles);
                    if (entry.Length > options.MaxFileBytes) throw Limit(FileTooLargeFormat, entry.Name, options.MaxFileBytes);
                    bytes += entry.Length;
                    if (bytes > options.MaxSnapshotBytes) throw Limit(TooLargeFormat, options.MaxSnapshotBytes);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await using (var output = new FileStream(target, new FileStreamOptions
                    {
                        Mode = System.IO.FileMode.CreateNew,
                        Access = FileAccess.Write,
                        UnixCreateMode = (entry.Mode & AnyExecute) != 0 ? ExecutableMode : FileMode,
                    }))
                    {
                        if (entry.DataStream is not null) await entry.DataStream.CopyToAsync(output, ct);
                    }
                    break;
                case TarEntryType.SymbolicLink:
                    if (++files > options.MaxFiles) throw Limit(TooManyFilesFormat, options.MaxFiles);
                    var link = entry.LinkName;
                    var resolved = Path.IsPathRooted(link) ? null : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(target)!, link));
                    if (resolved is null || !IsWithin(root, resolved))
                        throw new SourceException(SourceErrorKind.UnsafeContent, string.Format(CultureInfo.InvariantCulture, LinkOutsideFormat, entry.Name));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.CreateSymbolicLink(target, link);
                    break;
                default:
                    throw new SourceException(SourceErrorKind.UnsafeContent,
                        string.Format(CultureInfo.InvariantCulture, UnsupportedEntryFormat, entry.Name, entry.EntryType));
            }
        }
        return (files, bytes);
    }

    private static string Inside(string src, string name)
    {
        var full = Path.IsPathRooted(name) ? null : Path.GetFullPath(Path.Combine(src, name));
        if (full is null || !IsWithin(src, full))
            throw new SourceException(SourceErrorKind.UnsafeContent, string.Format(CultureInfo.InvariantCulture, OutsideFormat, name));
        return full;
    }

    /// <summary>Every existing component from <paramref name="src"/> (exclusive) to <paramref name="path"/> must be a real directory.</summary>
    private static void EnsureNoLinkOnPath(string src, string path, string name)
    {
        for (var current = path; current.Length > src.Length; current = Path.GetDirectoryName(current)!)
        {
            if (new DirectoryInfo(current).LinkTarget is not null)
                throw new SourceException(SourceErrorKind.UnsafeContent, string.Format(CultureInfo.InvariantCulture, ThroughLinkFormat, name));
        }
    }

    /// <summary>Exists, or is a (possibly dangling) symlink.</summary>
    private static bool Occupied(string path) => Path.Exists(path) || new FileInfo(path).LinkTarget is not null;

    private static bool IsWithin(string root, string path) =>
        path == root || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static SourceException Limit(string format, params object[] args) =>
        new(SourceErrorKind.LimitExceeded, string.Format(CultureInfo.InvariantCulture, format, args));
}
