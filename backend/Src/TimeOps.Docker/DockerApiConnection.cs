using System.Globalization;
using System.Text;

namespace TimeOps.Docker;

/// <summary>An HTTP response of the Docker API: status, lower-case header names, the body as text.</summary>
internal sealed record DockerApiResponse(int Status, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>
/// A minimal HTTP/1.1 client of the Docker API over one <see cref="IDockerStream"/> (a <c>dial-stdio</c> relay): one
/// request at a time, JSON bodies, <c>Content-Length</c> or chunked responses, and the hijack of an exec start (after
/// it the connection is the exec's raw TTY stream). No NuGet package: the engine stays dependency-free.
/// </summary>
internal sealed class DockerApiConnection(IDockerStream stream) : IAsyncDisposable
{
    /// <summary>Docker 20.10 (2020): every call below exists with this shape.</summary>
    public static readonly Version MinApiVersion = new(1, 41);
    public const string ApiPrefix = "/v1.41";

    /// <summary>Bodies above this are refused (an inspect is a few KiB): a broken relay cannot fill the memory.</summary>
    public const int MaxBodyBytes = 4 * 1024 * 1024;

    private const int MaxLineBytes = 16 * 1024;
    private const int ReadSize = 8192;
    private const string JsonContentType = "application/json";
    private const string ChunkedEncoding = "chunked";
    private const string ContentLengthHeader = "content-length";
    private const string TransferEncodingHeader = "transfer-encoding";
    private const string Crlf = "\r\n";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly byte[] _buffer = new byte[ReadSize];
    private int _start;
    private int _end;

    public IDockerStream Stream => stream;

    /// <summary>Sends a request and reads the whole response. <paramref name="json"/> null = no body.</summary>
    public async Task<DockerApiResponse> SendAsync(string method, string path, string? json, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await WriteRequestAsync(method, path, json, upgrade: false, ct);
            var (status, headers) = await ReadHeadAsync(ct);
            return new DockerApiResponse(status, headers, await ReadBodyAsync(headers, ct));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Sends an upgrade request (<c>Connection: Upgrade</c>, <c>Upgrade: tcp</c>) and returns its status; on 101 or 200 the
    /// connection now carries the raw stream: use <see cref="ReadRawAsync"/> / <see cref="WriteRawAsync"/> only.
    /// </summary>
    public async Task<DockerApiResponse> HijackAsync(string path, string json, CancellationToken ct)
    {
        await WriteRequestAsync("POST", path, json, upgrade: true, ct);
        var (status, headers) = await ReadHeadAsync(ct);
        // A refused start has a body; an accepted one is the stream (no body to read).
        var body = status is 101 or 200 ? "" : await ReadBodyAsync(headers, ct);
        return new DockerApiResponse(status, headers, body);
    }

    /// <summary>Raw bytes after a hijack (bytes already buffered with the response head first); 0 = ended.</summary>
    public async ValueTask<int> ReadRawAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (_end > _start)
        {
            var n = Math.Min(buffer.Length, _end - _start);
            _buffer.AsMemory(_start, n).CopyTo(buffer);
            _start += n;
            return n;
        }
        return await stream.ReadAsync(buffer, ct);
    }

    public ValueTask WriteRawAsync(ReadOnlyMemory<byte> data, CancellationToken ct) => stream.WriteAsync(data, ct);

    private async Task WriteRequestAsync(string method, string path, string? json, bool upgrade, CancellationToken ct)
    {
        var body = json is null ? [] : Encoding.UTF8.GetBytes(json);
        var head = new StringBuilder()
            .Append(method).Append(' ').Append(path).Append(" HTTP/1.1").Append(Crlf)
            .Append("Host: docker").Append(Crlf)
            .Append("User-Agent: timeops").Append(Crlf);
        if (json is not null) head.Append("Content-Type: ").Append(JsonContentType).Append(Crlf);
        if (upgrade) head.Append("Connection: Upgrade").Append(Crlf).Append("Upgrade: tcp").Append(Crlf);
        head.Append("Content-Length: ").Append(body.Length.ToString(CultureInfo.InvariantCulture)).Append(Crlf).Append(Crlf);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct);
        if (body.Length > 0) await stream.WriteAsync(body, ct);
    }

    private async Task<(int Status, Dictionary<string, string> Headers)> ReadHeadAsync(CancellationToken ct)
    {
        var statusLine = await ReadLineAsync(ct);
        var parts = statusLine.Split(' ', 3);
        if (parts.Length < 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var status))
            throw new DockerApiProtocolException("Unexpected status line from the Docker API.");
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        while (await ReadLineAsync(ct) is { Length: > 0 } line)
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim().ToLowerInvariant()] = line[(colon + 1)..].Trim();
        }
        return (status, headers);
    }

    private async Task<string> ReadBodyAsync(IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        if (headers.TryGetValue(ContentLengthHeader, out var lengthText))
        {
            if (!int.TryParse(lengthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) || length is < 0 or > MaxBodyBytes)
                throw new DockerApiProtocolException("The Docker API answered with an unexpected body length.");
            return Encoding.UTF8.GetString(await ReadExactAsync(length, ct));
        }
        if (!string.Equals(headers.GetValueOrDefault(TransferEncodingHeader), ChunkedEncoding, StringComparison.OrdinalIgnoreCase)) return "";
        using var body = new MemoryStream();
        while (true)
        {
            var sizeText = (await ReadLineAsync(ct)).Split(';')[0].Trim();
            if (!int.TryParse(sizeText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) || size < 0)
                throw new DockerApiProtocolException("The Docker API sent a broken chunk.");
            if (size == 0)
            {
                while ((await ReadLineAsync(ct)).Length > 0) { } // trailers
                return Encoding.UTF8.GetString(body.ToArray());
            }
            if (body.Length + size > MaxBodyBytes) throw new DockerApiProtocolException("The Docker API answer is too large.");
            body.Write(await ReadExactAsync(size, ct));
            await ReadLineAsync(ct);
        }
    }

    private async Task<string> ReadLineAsync(CancellationToken ct)
    {
        var line = new List<byte>();
        while (true)
        {
            if (_start == _end && !await FillAsync(ct)) throw new DockerApiProtocolException(EndedMessage);
            var b = _buffer[_start++];
            if (b == '\n') return Encoding.ASCII.GetString(line.ToArray()).TrimEnd('\r');
            if (line.Count >= MaxLineBytes) throw new DockerApiProtocolException("The Docker API sent a line that is too long.");
            line.Add(b);
        }
    }

    private async Task<byte[]> ReadExactAsync(int count, CancellationToken ct)
    {
        var result = new byte[count];
        var done = 0;
        while (done < count)
        {
            if (_start == _end && !await FillAsync(ct)) throw new DockerApiProtocolException(EndedMessage);
            var n = Math.Min(count - done, _end - _start);
            Array.Copy(_buffer, _start, result, done, n);
            _start += n;
            done += n;
        }
        return result;
    }

    private async Task<bool> FillAsync(CancellationToken ct)
    {
        _start = 0;
        _end = await stream.ReadAsync(_buffer, ct);
        return _end > 0;
    }

    private const string EndedMessage = "The Docker API connection ended.";

    public async ValueTask DisposeAsync()
    {
        await stream.DisposeAsync();
        _gate.Dispose();
    }
}

/// <summary>The relay answered something that is not the Docker API (or ended early).</summary>
internal sealed class DockerApiProtocolException(string message) : Exception(message);
