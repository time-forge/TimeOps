using System.Formats.Tar;
using System.Globalization;

namespace TimeOps.Sources.Snapshots;

/// <summary>
/// Writes a <c>git archive</c> tar under <c>src/</c>, entry by entry, refusing anything that could escape it: paths
/// outside, symlinks whose target leaves the snapshot root, hard links and special files. Limits are checked before
/// each entry is written.
/// <para>
/// A link's target is text, but the system follows every link on the way: <c>up/..</c> is the parent of where <c>up</c>
/// leads, not the folder holding <c>up</c>. So <c>..</c> is allowed only at the start of a target, and once every entry
/// is written each link is resolved on disk, whatever order the archive chose (SEC-55).
/// </para>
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
    private const string DotDotAfterNameFormat = "Symlink '{0}' must not use '..' after a name.";
    private const string LinkLoopFormat = "Symlink '{0}' is part of a loop or a chain of more than {1} links.";
    /// <summary>The usual limit of the system (Linux <c>MAXSYMLINKS</c>).</summary>
    private const int MaxLinksFollowed = 40;
    private const char LinkSeparator = '/';
    private const string CurrentSegment = ".";
    private const string ParentSegment = "..";
    private const string DuplicateFormat = "'{0}' appears twice (or differs only in case or Unicode form).";
    private const string TrailingDataFormat = "The archive has more than {0} bytes after its end marker.";
    /// <summary>
    /// <c>git archive</c> pads its tar to a multiple of 10 KiB after the end marker; the reader stops at the marker, so
    /// the rest is read and dropped. Without it the pipe closes while git still writes, and git dies of SIGPIPE (141).
    /// </summary>
    private const int MaxTrailingBytes = 64 * 1024;

    /// <param name="srcRoot">The directory entries are written under (<c>work/…/src</c>).</param>
    /// <param name="rootPath">The snapshot root symlinks must stay inside (<c>src/&lt;SubPath&gt;</c>).</param>
    public async Task<(int Files, long Bytes)> ExtractAsync(Stream tar, string srcRoot, string rootPath, CancellationToken ct)
    {
        var src = Path.GetFullPath(srcRoot);
        var root = Path.GetFullPath(rootPath);
        var files = 0;
        long bytes = 0;
        var links = new List<(string Path, string Name)>();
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
                    if (HasParentAfterName(link))
                        throw new SourceException(SourceErrorKind.UnsafeContent, string.Format(CultureInfo.InvariantCulture, DotDotAfterNameFormat, entry.Name));
                    var resolved = Path.IsPathRooted(link) ? null : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(target)!, link));
                    if (resolved is null || !IsWithin(root, resolved))
                        throw new SourceException(SourceErrorKind.UnsafeContent, string.Format(CultureInfo.InvariantCulture, LinkOutsideFormat, entry.Name));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.CreateSymbolicLink(target, link);
                    links.Add((target, entry.Name));
                    break;
                default:
                    throw new SourceException(SourceErrorKind.UnsafeContent,
                        string.Format(CultureInfo.InvariantCulture, UnsupportedEntryFormat, entry.Name, entry.EntryType));
            }
        }
        EnsureLinksStayInside(links, root);
        await DrainTrailingAsync(tar, ct);
        return (files, bytes);
    }

    private static async Task DrainTrailingAsync(Stream tar, CancellationToken ct)
    {
        var buffer = new byte[8192];
        long total = 0;
        int read;
        while ((read = await tar.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > MaxTrailingBytes)
                throw new SourceException(SourceErrorKind.UnsafeContent,
                    string.Format(CultureInfo.InvariantCulture, TrailingDataFormat, MaxTrailingBytes));
        }
    }

    /// <summary><c>a/../b</c>, <c>x/./../y</c>: a <c>..</c> after a name climbs from wherever that name leads.</summary>
    private static bool HasParentAfterName(string target)
    {
        var named = false;
        foreach (var segment in target.Split(LinkSeparator))
        {
            if (segment.Length == 0 || segment == CurrentSegment) continue;
            if (segment != ParentSegment) named = true;
            else if (named) return true;
        }
        return false;
    }

    /// <summary>Every link resolved on disk, link by link, must end inside the root (the root itself resolved too).</summary>
    private static void EnsureLinksStayInside(List<(string Path, string Name)> links, string root)
    {
        if (links.Count == 0) return;
        var budget = MaxLinksFollowed;
        var realRoot = RealPath(root, ref budget) ?? root;
        foreach (var (path, name) in links)
        {
            budget = MaxLinksFollowed;
            var real = RealPath(path, ref budget);
            if (real is null)
                throw new SourceException(SourceErrorKind.UnsafeContent,
                    string.Format(CultureInfo.InvariantCulture, LinkLoopFormat, name, MaxLinksFollowed));
            if (!IsWithin(realRoot, real))
                throw new SourceException(SourceErrorKind.UnsafeContent, string.Format(CultureInfo.InvariantCulture, LinkOutsideFormat, name));
        }
    }

    /// <summary>
    /// Like <c>realpath</c>: components from the top, each link replaced by its own resolution, <c>..</c> applied to the
    /// resolved folder (never as text). Missing components are kept as written. Null past <paramref name="budget"/> links.
    /// </summary>
    private static string? RealPath(string path, ref int budget)
    {
        var current = Path.GetPathRoot(path)!;
        foreach (var segment in path[current.Length..].Split(Path.DirectorySeparatorChar))
        {
            if (segment.Length == 0 || segment == CurrentSegment) continue;
            if (segment == ParentSegment)
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }
            var next = Path.Combine(current, segment);
            if (new FileInfo(next).LinkTarget is { } target)
            {
                if (--budget < 0) return null;
                var resolved = RealPath(Path.IsPathRooted(target) ? target : Path.Combine(current, target), ref budget);
                if (resolved is null) return null;
                next = resolved;
            }
            current = next;
        }
        return current;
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
