using System.Text;
using Xunit;

namespace TimeOps.Builds.Tests;

/// <summary>The build's stdin: the script header first, then the context archive, read in pieces of any size.</summary>
public sealed class PrefixedStreamTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PrefixedStream New(string prefix, string rest, out TrackedStream inner)
    {
        inner = new TrackedStream(Encoding.ASCII.GetBytes(rest));
        return new PrefixedStream(Encoding.ASCII.GetBytes(prefix), inner);
    }

    [Fact]
    public void Read_SmallBuffers_PrefixThenRest_NeverMixedInOneRead()
    {
        using var stream = New("head", "body", out _);
        var buffer = new byte[3];
        var reads = new List<string>();

        for (int count; (count = stream.Read(buffer, 0, buffer.Length)) > 0;) reads.Add(Encoding.ASCII.GetString(buffer, 0, count));

        Assert.Equal(["hea", "d", "bod", "y"], reads);
    }

    [Fact]
    public async Task ReadAsync_LargeBuffer_PrefixThenRest()
    {
        await using var stream = New("head", "body", out _);
        var buffer = new byte[64];
        var reads = new List<string>();

        for (int count; (count = await stream.ReadAsync(buffer.AsMemory(), Ct)) > 0;) reads.Add(Encoding.ASCII.GetString(buffer, 0, count));

        Assert.Equal(["head", "body"], reads);
    }

    [Fact]
    public async Task CopyTo_TheWholeContent_InOrder()
    {
        await using var stream = New("#!/bin/sh\n", "tar-bytes", out _);
        var copy = new MemoryStream();

        await stream.CopyToAsync(copy, Ct);

        Assert.Equal("#!/bin/sh\ntar-bytes", Encoding.ASCII.GetString(copy.ToArray()));
    }

    [Fact]
    public async Task ReadAsync_ArrayOverload_AndAnEmptyBuffer()
    {
        await using var stream = New("ab", "", out _);
        var buffer = new byte[4];

        Assert.Equal(0, await stream.ReadAsync(Memory<byte>.Empty, Ct));
        Assert.Equal(2, await stream.ReadAsync(buffer, 0, buffer.Length, Ct));
        Assert.Equal(0, await stream.ReadAsync(buffer, 0, buffer.Length, Ct));
    }

    [Fact]
    public void ReadOnly_ForwardOnly()
    {
        using var stream = New("a", "b", out _);

        Assert.Equal((true, false, false), (stream.CanRead, stream.CanSeek, stream.CanWrite));
        Assert.Throws<NotSupportedException>(() => stream.Length);
        Assert.Throws<NotSupportedException>(() => stream.Position);
        Assert.Throws<NotSupportedException>(() => stream.Position = 0);
        Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(1));
        Assert.Throws<NotSupportedException>(() => stream.Write([1], 0, 1));
        stream.Flush();
    }

    [Fact]
    public async Task Dispose_DisposesTheRest_SyncAndAsync()
    {
        var stream = New("a", "b", out var inner);
        stream.Dispose();
        Assert.True(inner.Disposed);

        var other = New("a", "b", out var otherInner);
        await other.DisposeAsync();
        Assert.True(otherInner.Disposed);
    }

    private sealed class TrackedStream(byte[] content) : MemoryStream(content)
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
