using System.Text;
using Xunit;

namespace TimeOps.Docker.Tests;

/// <summary>The minimal HTTP client of the Docker API over a relay stream, including broken or hostile answers.</summary>
public sealed class DockerApiConnectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Answers reads from scripted chunks (each read returns at most one chunk); records what was written.</summary>
    private sealed class ScriptedStream(params string[] chunks) : IDockerStream
    {
        private readonly Queue<byte[]> _chunks = new(chunks.Select(c => Encoding.UTF8.GetBytes(c)));
        private readonly MemoryStream _written = new();

        public string Written => Encoding.UTF8.GetString(_written.ToArray());

        public int? ExitStatus { get; set; }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
        {
            _written.Write(data.Span);
            return ValueTask.CompletedTask;
        }

        public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
        {
            if (_chunks.Count == 0) return ValueTask.FromResult(0);
            var chunk = _chunks.Peek();
            var n = Math.Min(buffer.Length, chunk.Length);
            chunk.AsSpan(0, n).CopyTo(buffer.Span);
            if (n == chunk.Length) _chunks.Dequeue();
            else
            {
                _chunks.Dequeue();
                _chunks.Enqueue(chunk[n..]); // (only used with small buffers in tests)
            }
            return ValueTask.FromResult(n);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Send_WritesTheRequest_AndReadsAContentLengthBody_SplitAcrossReads()
    {
        var stream = new ScriptedStream("HTTP/1.1 201 Created\r\nContent-Ty", "pe: application/json\r\nContent-Length: 10\r\n\r\n{\"Id\":", "\"x\"}");
        var connection = new DockerApiConnection(stream);

        var response = await connection.SendAsync("POST", "/v1.41/containers/c/exec", "{\"a\":1}", Ct);

        Assert.Equal((201, "{\"Id\":\"x\"}"), (response.Status, response.Body));
        Assert.Equal("application/json", response.Headers["content-type"]);
        Assert.StartsWith("POST /v1.41/containers/c/exec HTTP/1.1\r\n", stream.Written);
        Assert.Contains("Content-Length: 7\r\n\r\n{\"a\":1}", stream.Written);
        Assert.DoesNotContain("Upgrade", stream.Written);
    }

    [Fact]
    public async Task Send_ChunkedBody_WithTrailers_IsJoined()
    {
        var stream = new ScriptedStream("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n4;ext=1\r\n{\"Ru\r\n", "9\r\nnning\":1}\r\n0\r\nX-Trailer: y\r\n\r\n");

        var response = await new DockerApiConnection(stream).SendAsync("GET", "/x", null, Ct);

        Assert.Equal("{\"Running\":1}", response.Body);
        Assert.DoesNotContain("Content-Type", stream.Written);
    }

    [Fact]
    public async Task Send_NoLengthAndNotChunked_HasAnEmptyBody_AndTheNextRequestStillWorks()
    {
        var stream = new ScriptedStream("HTTP/1.1 200 OK\r\n\r\n", "HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n");
        var connection = new DockerApiConnection(stream);

        Assert.Equal((200, ""), ((await connection.SendAsync("POST", "/start", "{}", Ct)).Status, ""));
        Assert.Equal(204, (await connection.SendAsync("POST", "/resize", null, Ct)).Status);
    }

    [Theory]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 99999999\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: -1\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\nzz\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n500000\r\n")]
    [InlineData("SSH-2.0-not-http\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\nshort")]
    [InlineData("")]
    public async Task Send_BrokenOrHostileAnswers_AreRefused(string answer)
    {
        var connection = new DockerApiConnection(new ScriptedStream(answer));

        await Assert.ThrowsAsync<DockerApiProtocolException>(() => connection.SendAsync("GET", "/x", null, Ct));
    }

    [Fact]
    public async Task Send_ALineLongerThanTheLimit_IsRefused()
    {
        var connection = new DockerApiConnection(new ScriptedStream("HTTP/1.1 200 OK\r\nX: " + new string('a', 20_000) + "\r\n\r\n"));

        await Assert.ThrowsAsync<DockerApiProtocolException>(() => connection.SendAsync("GET", "/x", null, Ct));
    }

    [Fact]
    public async Task Hijack_101_SendsUpgradeHeaders_ThenRawBytes_BufferedOnesFirst()
    {
        var stream = new ScriptedStream("HTTP/1.1 101 UPGRADED\r\nConnection: Upgrade\r\nUpgrade: tcp\r\n\r\n/ # ", "echo hi\r\n");
        var connection = new DockerApiConnection(stream);

        var response = await connection.HijackAsync("/v1.41/exec/e/start", "{\"Detach\":false}", Ct);
        var raw = new StringBuilder();
        var buffer = new byte[64];
        int n;
        while ((n = await connection.ReadRawAsync(buffer, Ct)) > 0) raw.Append(Encoding.UTF8.GetString(buffer, 0, n));

        Assert.Equal(101, response.Status);
        Assert.Contains("Connection: Upgrade\r\nUpgrade: tcp\r\n", stream.Written);
        Assert.Equal("/ # echo hi\r\n", raw.ToString());
        await connection.WriteRawAsync("ls\n"u8.ToArray(), Ct);
        Assert.EndsWith("ls\n", stream.Written);
    }

    [Fact]
    public async Task Hijack_Refused_ReadsTheErrorBody()
    {
        var connection = new DockerApiConnection(new ScriptedStream("HTTP/1.1 409 Conflict\r\nContent-Length: 28\r\n\r\n{\"message\":\"is not running\"}"));

        var response = await connection.HijackAsync("/exec/e/start", "{}", Ct);

        Assert.Equal(409, response.Status);
        Assert.Contains("not running", response.Body);
    }
}
