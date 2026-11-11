using System.Text;
using Microsoft.Extensions.Logging;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Exec;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Terminal;

/// <summary>
/// A pod shell seen as a terminal session, so the terminal service drives SSH and pod shells alike. Owns the cluster
/// session the shell runs over. When the exec itself failed (e.g. no <c>/bin/sh</c> in the image), the API server's
/// message is shown once as the last output line.
/// </summary>
internal sealed class PodTerminalSession(IPodShell shell, IClusterSession cluster, ILogger logger) : ITerminalSession
{
    private const string FailurePrefix = "\r\n\u001b[31m";
    private const string FailureSuffix = "\u001b[0m\r\n";
    private byte[]? _pendingFailure;
    private bool _ended;

    public ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct) => shell.WriteAsync(input, ct);

    /// <summary>Fire and forget like SSH's window-change; a failure here surfaces on the next read.</summary>
    public void Resize(TerminalSize size) =>
        _ = shell.ResizeAsync(size.Columns, size.Rows, CancellationToken.None).ContinueWith(
            t => logger.LogDebug("Pod shell resize failed: {Error}", t.Exception!.InnerException?.GetType().Name),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (_pendingFailure is { } pending) return Drain(pending, buffer);
        if (_ended) return 0;
        var read = await shell.ReadAsync(buffer, ct);
        if (read > 0) return read;
        _ended = true;
        if (shell.FailureMessage is not { Length: > 0 } message) return 0;
        // Our own colour codes only: control characters in the API server's text are dropped.
        var text = new string(message.Where(c => !char.IsControl(c)).ToArray());
        return Drain(Encoding.UTF8.GetBytes(FailurePrefix + text + FailureSuffix), buffer);
    }

    private int Drain(byte[] pending, Memory<byte> buffer)
    {
        var n = Math.Min(pending.Length, buffer.Length);
        pending.AsSpan(0, n).CopyTo(buffer.Span);
        _pendingFailure = n < pending.Length ? pending[n..] : null;
        return n;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await shell.DisposeAsync();
        }
        finally
        {
            await cluster.DisposeAsync();
        }
    }
}
