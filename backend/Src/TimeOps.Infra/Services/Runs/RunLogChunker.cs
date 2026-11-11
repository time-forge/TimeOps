using System.Text;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Runs;

namespace TimeOps.Infra.Services.Runs;

/// <summary>
/// Log bookkeeping shared by provisioning and application runs: numbers lines per run, enforces the per-run byte cap,
/// keeps unflushed lines in the live buffer, and splits pending lines into chunks (by size and by step) for storage.
/// Not thread-safe: the reporter calls it under its own lock.
/// </summary>
internal sealed class RunLogChunker(Guid runId, long lastSeq, long bytes, bool truncated, IRunLogBuffer buffer, ProvisioningOptions options)
{
    public const string TruncatedLine = "[log truncated: the per-run log limit was reached]";

    private readonly List<RunLogLine> _pending = [];
    private long _seq = lastSeq;
    private long _bytes = bytes;
    private bool _truncated = truncated;

    /// <summary>The numbered line to publish, or null once the log is truncated.</summary>
    public RunLogLine? Append(Guid? stepId, string text)
    {
        if (_truncated) return null;
        _bytes += Encoding.UTF8.GetByteCount(text) + 1;
        if (_bytes > options.MaxLogBytes)
        {
            _truncated = true;
            text = TruncatedLine;
        }
        var line = new RunLogLine(++_seq, stepId, text.Length > options.LogChunkCharacters ? text[..options.LogChunkCharacters] : text);
        _pending.Add(line);
        buffer.Append(runId, line);
        return line;
    }

    /// <summary>Takes the pending lines as storable chunks with the log summary; null when nothing is pending.</summary>
    public (List<List<RunLogLine>> Chunks, long LastSeq, long Bytes, bool Truncated)? TakePending()
    {
        if (_pending.Count == 0) return null;
        var lines = _pending.ToList();
        _pending.Clear();
        return ([.. Chunks(lines)], lines[^1].Seq, _bytes, _truncated);
    }

    /// <summary>Lines up to <paramref name="seq"/> are stored: the live buffer drops them.</summary>
    public void Flushed(long seq) => buffer.Flushed(runId, seq);

    /// <summary>Splits by size and by step, so each chunk belongs to one step.</summary>
    private IEnumerable<List<RunLogLine>> Chunks(List<RunLogLine> lines)
    {
        var chunk = new List<RunLogLine>();
        var size = 0;
        foreach (var line in lines)
        {
            if (chunk.Count > 0 && (size + line.Text.Length + 1 > options.LogChunkCharacters || chunk[0].StepId != line.StepId))
            {
                yield return chunk;
                chunk = [];
                size = 0;
            }
            chunk.Add(line);
            size += line.Text.Length + 1;
        }
        if (chunk.Count > 0) yield return chunk;
    }
}
