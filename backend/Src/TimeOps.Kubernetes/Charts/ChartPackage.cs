using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace TimeOps.Kubernetes.Charts;

/// <summary>The chart's own README and default values (subcharts' files are not read). Null when the chart has none.</summary>
public sealed record ChartFiles(string? Readme, bool ReadmeTruncated, string? Values, bool ValuesTruncated);

/// <summary>A chart archive (<c>.tgz</c>) that cannot be read; the message names no content.</summary>
public sealed class ChartPackageException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Reads <c>&lt;chart&gt;/README.md</c> and <c>&lt;chart&gt;/values.yaml</c> from a chart archive, streaming the tar: other
/// entries are skipped unread, and each file is cut at <see cref="MaxFileBytes"/>.
/// </summary>
public static class ChartPackage
{
    /// <summary>Longest README or values.yaml returned (the rest is dropped and flagged as truncated).</summary>
    public const int MaxFileBytes = 512 * 1024;
    /// <summary>Most bytes decompressed from one archive (a gzip bomb stops here, even before both files are found).</summary>
    public const long MaxDecompressedBytes = 200L * 1024 * 1024;
    private const string ReadmeFile = "README.md";
    private const string ValuesFile = "values.yaml";
    private const char PathSeparator = '/';

    /// <exception cref="ChartPackageException">Not a gzip-compressed tar, or more than <see cref="MaxDecompressedBytes"/> inside.</exception>
    public static async Task<ChartFiles> ReadAsync(Stream archive, CancellationToken ct)
    {
        string? readme = null, values = null;
        bool readmeCut = false, valuesCut = false;
        try
        {
            await using var gzip = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true);
            await using var bounded = new BoundedReadStream(gzip, MaxDecompressedBytes);
            await using var tar = new TarReader(bounded, leaveOpen: true);
            while (await tar.GetNextEntryAsync(copyData: false, ct) is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null) continue;
                var parts = entry.Name.Split(PathSeparator, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2) continue;   // only <chart>/<file>: never a subchart's files
                if (readme is null && parts[1].Equals(ReadmeFile, StringComparison.OrdinalIgnoreCase))
                    (readme, readmeCut) = await ReadTextAsync(entry.DataStream, ct);
                else if (values is null && parts[1] == ValuesFile)
                    (values, valuesCut) = await ReadTextAsync(entry.DataStream, ct);
                if (readme is not null && values is not null) break;
            }
        }
        catch (Exception error) when (error is InvalidDataException or FormatException or EndOfStreamException)
        {
            throw new ChartPackageException("The chart archive is not a valid .tgz.", error);
        }
        catch (BoundedReadStream.LimitExceededException error)
        {
            throw new ChartPackageException($"The chart archive holds more than {MaxDecompressedBytes / (1024 * 1024)} MiB.", error);
        }
        return new ChartFiles(readme, readmeCut, values, valuesCut);
    }

    private static async Task<(string Text, bool Truncated)> ReadTextAsync(Stream data, CancellationToken ct)
    {
        var buffer = new byte[MaxFileBytes + 1];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await data.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0) break;
            read += n;
        }
        var truncated = read > MaxFileBytes;
        return (Encoding.UTF8.GetString(buffer, 0, Math.Min(read, MaxFileBytes)), truncated);
    }
}

/// <summary>A read-only stream that fails once more than a limit has been read through it.</summary>
internal sealed class BoundedReadStream(Stream inner, long limit) : Stream
{
    public sealed class LimitExceededException() : IOException("Read limit exceeded.");

    private long _read;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _read; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        Count(await inner.ReadAsync(buffer, cancellationToken));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private int Count(int n)
    {
        _read += n;
        if (_read > limit) throw new LimitExceededException();
        return n;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
