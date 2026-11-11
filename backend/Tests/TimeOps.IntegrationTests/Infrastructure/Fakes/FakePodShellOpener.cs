using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Exec;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// Scripted pod shells (no WebSocket): a prompt naming the container, echo of input, <see cref="FakePodShell.ExitInput"/>
/// ends the shell. A pod named <see cref="NoShellPod"/> fails like an image without <c>/bin/sh</c>.
/// </summary>
public sealed class FakePodShellOpener : IPodShellOpener
{
    public const string NoShellPod = "distroless";
    public const string NoShellMessage = "exec: \"/bin/sh\": stat /bin/sh: no such file or directory";

    public ConcurrentQueue<(PodShellTarget Target, FakePodShell Shell)> Opened { get; } = new();

    public Task<IPodShell> OpenAsync(IClusterSession session, PodShellTarget target, int columns, int rows, CancellationToken ct)
    {
        var shell = new FakePodShell(target, columns, rows, target.Pod == NoShellPod ? NoShellMessage : null);
        Opened.Enqueue((target, shell));
        return Task.FromResult<IPodShell>(shell);
    }
}

public sealed class FakePodShell : IPodShell
{
    public const string ExitInput = "exit\r";

    private readonly Channel<byte[]> _output = Channel.CreateUnbounded<byte[]>();
    private readonly string? _failure;
    private byte[]? _pending;
    private int _offset;

    public FakePodShell(PodShellTarget target, int columns, int rows, string? failure)
    {
        Sizes.Enqueue((columns, rows));
        _failure = failure;
        if (failure is null) _output.Writer.TryWrite(Encoding.UTF8.GetBytes(Prompt(target.Container)));
        else _output.Writer.TryComplete();
    }

    public static string Prompt(string container) => $"{container}# ";

    public ConcurrentQueue<(int Columns, int Rows)> Sizes { get; } = new();

    public bool Disposed { get; private set; }

    public string? FailureMessage { get; private set; }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        _output.Writer.TryWrite(input.ToArray());
        if (Encoding.UTF8.GetString(input.Span) == ExitInput) _output.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    public Task ResizeAsync(int columns, int rows, CancellationToken ct)
    {
        Sizes.Enqueue((columns, rows));
        return Task.CompletedTask;
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (_pending is null || _offset >= _pending.Length)
        {
            if (!await _output.Reader.WaitToReadAsync(ct) || !_output.Reader.TryRead(out _pending))
            {
                FailureMessage = _failure;
                return 0;
            }
            _offset = 0;
        }
        var count = Math.Min(buffer.Length, _pending.Length - _offset);
        _pending.AsMemory(_offset, count).CopyTo(buffer);
        _offset += count;
        return count;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        _output.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}
