using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using k8s;
using TimeOps.Kubernetes.Connection;

namespace TimeOps.Kubernetes.Exec;

/// <summary>
/// Opens a shell with KubernetesClient's exec WebSocket. The library applies the session's CA, client certificate and
/// token to the WebSocket itself (it does not go through the <c>HttpClient</c> handlers).
/// </summary>
public sealed class WebSocketPodShellOpener : IPodShellOpener
{
    public async Task<IPodShell> OpenAsync(IClusterSession session, PodShellTarget target, int columns, int rows, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(target);
        // A TTY merges stderr into stdout; the API server refuses tty together with stderr.
        var socket = await session.Client.WebSocketNamespacedPodExecAsync(target.Pod, target.Namespace, PodShell.Command,
            target.Container, stderr: false, stdin: true, stdout: true, tty: true, cancellationToken: ct).ConfigureAwait(false);
        var shell = new WebSocketPodShell(socket);
        try
        {
            await shell.ResizeAsync(columns, rows, ct).ConfigureAwait(false);
        }
        catch
        {
            await shell.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return shell;
    }
}

/// <summary>
/// One exec WebSocket (<c>v4.channel.k8s.io</c> or v5): stdin (0), stdout (1), the status channel (3) and resize (4),
/// demultiplexed by <see cref="StreamDemuxer"/>. Writes are serialized (a WebSocket allows one send at a time).
/// </summary>
public sealed class WebSocketPodShell : IPodShell
{
    private const string V5Protocol = "v5.channel.k8s.io";
    private const string StatusField = "status";
    private const string MessageField = "message";
    private const string ReasonField = "reason";
    private const string SuccessStatus = "Success";
    private const string NonZeroExitCodeReason = "NonZeroExitCode";
    private const int StatusMaxBytes = 64 * 1024;
    private static readonly TimeSpan StatusWait = TimeSpan.FromSeconds(2);

    private readonly StreamDemuxer _demuxer;
    private readonly Stream _stdout;
    private readonly Stream _stdin;
    private readonly Stream _status;
    private readonly SemaphoreSlim _send = new(1, 1);
    private int _disposed;

    public WebSocketPodShell(WebSocket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _demuxer = new StreamDemuxer(socket, StreamType.RemoteCommand, ownsSocket: true, supportsClose: socket.SubProtocol == V5Protocol);
        _stdout = _demuxer.GetStream(ChannelIndex.StdOut, null);
        _status = _demuxer.GetStream(ChannelIndex.Error, null);
        _stdin = _demuxer.GetStream(null, ChannelIndex.StdIn);
        _demuxer.Start();
    }

    public string? FailureMessage { get; private set; }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        await _send.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _stdin.WriteAsync(input, ct).ConfigureAwait(false);
        }
        finally
        {
            _send.Release();
        }
    }

    public async Task ResizeAsync(int columns, int rows, CancellationToken ct)
    {
        var size = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new TerminalSizeMessage(columns, rows)));
        await _send.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _demuxer.Write(ChannelIndex.Resize, size, 0, size.Length, ct).ConfigureAwait(false);
        }
        finally
        {
            _send.Release();
        }
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        var read = await _stdout.ReadAsync(buffer, ct).ConfigureAwait(false);
        if (read == 0) FailureMessage = await ReadFailureAsync(ct).ConfigureAwait(false);
        return read;
    }

    /// <summary>The status channel's message when the exec failed; null for a normal exit (any exit code).</summary>
    private async Task<string?> ReadFailureAsync(CancellationToken ct)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(StatusWait);
        var bytes = new MemoryStream();
        var chunk = new byte[4096];
        try
        {
            int n;
            while (bytes.Length < StatusMaxBytes && (n = await _status.ReadAsync(chunk, wait.Token).ConfigureAwait(false)) > 0)
                bytes.Write(chunk, 0, n);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // No status in time: treat it as a normal end.
        }
        if (bytes.Length == 0) return null;
        try
        {
            var status = JsonNode.Parse(bytes.ToArray());
            if ((string?)status?[StatusField] == SuccessStatus || (string?)status?[ReasonField] == NonZeroExitCodeReason) return null;
            return (string?)status?[MessageField];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return ValueTask.CompletedTask;
        _demuxer.Dispose(); // the semaphore is left to the GC: a pending write may still release it
        return ValueTask.CompletedTask;
    }

    /// <summary>The resize channel's body (<c>{"Width":…,"Height":…}</c>).</summary>
    private sealed record TerminalSizeMessage(int Width, int Height);
}
