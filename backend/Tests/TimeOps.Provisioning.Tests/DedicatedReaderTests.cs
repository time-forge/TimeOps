using TimeOps.Provisioning.Ssh;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class DedicatedReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ReadAsync_BlockingReadRunsOffThreadPool()
    {
        bool? onPool = null;
        var calls = 0;
        await using var reader = new DedicatedReader(buffer =>
        {
            onPool ??= Thread.CurrentThread.IsThreadPoolThread;
            if (calls++ > 0) return 0;
            buffer[0] = 42;
            return 1;
        });

        var read = await reader.ReadAsync(new byte[8], Ct).AsTask().WaitAsync(WaitLimit, Ct);

        Assert.Equal(1, read);
        Assert.False(onPool);
    }

    [Fact]
    public async Task ReadAsync_Cancelled_ReturnsWhileReadStillBlocks()
    {
        using var never = new ManualResetEventSlim();
        await using var reader = new DedicatedReader(_ =>
        {
            never.Wait(TimeSpan.FromSeconds(30));
            return 0;
        });
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(new byte[8], cts.Token).AsTask().WaitAsync(WaitLimit, Ct));
        never.Set();
    }

    [Fact]
    public async Task ReadAsync_SmallBuffer_ReturnsRestOnNextCall_ThenZeroAtEnd()
    {
        var chunks = new Queue<byte[]>([[1, 2, 3]]);
        await using var reader = new DedicatedReader(buffer =>
        {
            if (!chunks.TryDequeue(out var chunk)) return 0;
            chunk.CopyTo(buffer, 0);
            return chunk.Length;
        });
        var small = new byte[2];

        var first = await reader.ReadAsync(small, Ct);
        var firstBytes = small[..first].ToArray();
        var second = await reader.ReadAsync(small, Ct);
        var secondBytes = small[..second].ToArray();
        var end = await reader.ReadAsync(small, Ct);

        Assert.Equal([1, 2], firstBytes);
        Assert.Equal([3], secondBytes);
        Assert.Equal(0, end);
    }

    [Fact]
    public async Task ReadAsync_ReadThrows_RethrowsToCaller()
    {
        await using var reader = new DedicatedReader(_ => throw new IOException("boom"));

        await Assert.ThrowsAsync<IOException>(() => reader.ReadAsync(new byte[8], Ct).AsTask().WaitAsync(WaitLimit, Ct));
    }
}
