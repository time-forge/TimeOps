using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace TimeOps.Kubernetes.Charts;

/// <summary>Why a chart repository read failed (the Api maps each to an error code).</summary>
public enum ChartRepositoryFailure
{
    /// <summary>DNS, TLS, timeout, connection refused, or an HTTP status other than 404.</summary>
    Unreachable,

    /// <summary>The server answered 404 (no <c>index.yaml</c> or archive there).</summary>
    NotFound,

    /// <summary>The response is larger than the reader accepts.</summary>
    TooLarge,

    /// <summary><c>index.yaml</c> or the archive cannot be parsed.</summary>
    Invalid,
}

/// <summary>A failed read; <see cref="Message"/> names the URL's host at most, never response content.</summary>
public sealed class ChartRepositoryException(ChartRepositoryFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public ChartRepositoryFailure Failure { get; } = failure;
}

/// <summary>An index read: the charts and the validator for the next conditional read, or "not modified".</summary>
public sealed record ChartIndexRead(bool NotModified, IReadOnlyList<ChartEntry> Charts, string? ETag);

/// <summary>Reads public Helm repositories over HTTP(S): <c>index.yaml</c> and chart archives.</summary>
public interface IChartRepositoryReader
{
    /// <summary><c>GET &lt;repo&gt;/index.yaml</c>, conditional on <paramref name="etag"/> (304 → <c>NotModified</c>).</summary>
    /// <exception cref="ChartRepositoryException">Unreachable, 404, too large or not an index.</exception>
    Task<ChartIndexRead> ReadIndexAsync(Uri repository, string? etag, CancellationToken ct);

    /// <summary>The chart's README and values.yaml from its archive (<paramref name="archive"/>: absolute, resolved by the caller).</summary>
    /// <exception cref="ChartRepositoryException">Unreachable, 404, too large or not a chart archive.</exception>
    Task<ChartFiles> ReadFilesAsync(Uri archive, CancellationToken ct);
}

/// <summary>URL rules shared by the reader and its callers.</summary>
public static class ChartRepositoryUrls
{
    public const string IndexFile = "index.yaml";
    private const char Slash = '/';

    /// <summary>An absolute http(s) URL without user info (credentials never travel in a URL).</summary>
    public static bool TryParse(string? text, out Uri repository)
    {
        repository = null!;
        if (string.IsNullOrWhiteSpace(text) || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return false;
        repository = uri;
        return true;
    }

    /// <summary>The form used as a cache key and shown back: no trailing slash.</summary>
    public static string Normalize(Uri repository) => repository.AbsoluteUri.TrimEnd(Slash);

    public static Uri Index(Uri repository) => new(WithSlash(repository), IndexFile);

    /// <summary>An archive URL of the index: absolute, or relative to the repository (Helm's rule).</summary>
    public static Uri? Archive(Uri repository, string url) =>
        Uri.TryCreate(WithSlash(repository), url, out var resolved) && (resolved.Scheme == Uri.UriSchemeHttps || resolved.Scheme == Uri.UriSchemeHttp)
            ? resolved
            : null;

    private static Uri WithSlash(Uri repository) =>
        repository.AbsolutePath.EndsWith(Slash) ? repository : new Uri(repository.AbsoluteUri + Slash);
}

/// <summary>
/// <see cref="IChartRepositoryReader"/> over one <see cref="HttpClient"/>: size caps on every body (index
/// <see cref="MaxIndexBytes"/>, archive <see cref="MaxArchiveBytes"/>), no cookies, no credentials.
/// </summary>
public sealed class HttpChartRepositoryReader(HttpClient http) : IChartRepositoryReader
{
    /// <summary>Large public repositories publish indexes of tens of MiB.</summary>
    public const long MaxIndexBytes = 64L * 1024 * 1024;
    public const long MaxArchiveBytes = 20L * 1024 * 1024;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Reads at a time (each can hold an index of up to <see cref="MaxIndexBytes"/> in memory).</summary>
    public const int MaxConcurrentReads = 4;

    private readonly SemaphoreSlim _reads = new(MaxConcurrentReads);

    /// <summary>
    /// The client this reader is meant to use: timeout, automatic decompression, no cookies, and a connect guard that
    /// refuses link-local (cloud metadata), multicast and unspecified addresses on every connection, redirects and
    /// archive hosts included. Private and loopback addresses stay allowed: self-hosted repositories live there.
    /// </summary>
    public static HttpClient CreateClient() =>
        new(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            MaxAutomaticRedirections = 5,
            ConnectCallback = ConnectGuardedAsync,
        })
        { Timeout = Timeout };

    /// <summary>Addresses a chart repository is never fetched from.</summary>
    public static bool IsBlocked(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.Broadcast)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal;
        var bytes = address.GetAddressBytes();
        return bytes[0] == 169 && bytes[1] == 254   // link-local, cloud metadata (169.254.169.254)
            || bytes[0] >= 224;                     // multicast and reserved
    }

    private static async ValueTask<Stream> ConnectGuardedAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
        var allowed = addresses.Where(a => !IsBlocked(a)).ToArray();
        if (allowed.Length == 0)
            throw new HttpRequestException($"{context.DnsEndPoint.Host} resolves only to addresses TimeOps does not fetch charts from.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public async Task<ChartIndexRead> ReadIndexAsync(Uri repository, string? etag, CancellationToken ct)
    {
        await _reads.WaitAsync(ct);
        try
        {
            return await ReadIndexCoreAsync(repository, etag, ct);
        }
        finally
        {
            _reads.Release();
        }
    }

    public async Task<ChartFiles> ReadFilesAsync(Uri archive, CancellationToken ct)
    {
        await _reads.WaitAsync(ct);
        try
        {
            return await ReadFilesCoreAsync(archive, ct);
        }
        finally
        {
            _reads.Release();
        }
    }

    private async Task<ChartIndexRead> ReadIndexCoreAsync(Uri repository, string? etag, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ChartRepositoryUrls.Index(repository));
        if (etag is not null && EntityTagHeaderValue.TryParse(etag, out var tag)) request.Headers.IfNoneMatch.Add(tag);
        using var response = await SendAsync(request, repository, ct);
        if (response.StatusCode == HttpStatusCode.NotModified) return new ChartIndexRead(true, [], etag);

        using var body = await ReadBodyAsync(response, MaxIndexBytes, repository, ct);
        try
        {
            using var text = new StreamReader(body);
            return new ChartIndexRead(false, ChartIndex.Parse(text), response.Headers.ETag?.ToString());
        }
        catch (ChartIndexException error)
        {
            throw new ChartRepositoryException(ChartRepositoryFailure.Invalid, error.Message, error);
        }
    }

    private async Task<ChartFiles> ReadFilesCoreAsync(Uri archive, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, archive);
        using var response = await SendAsync(request, archive, ct);
        using var body = await ReadBodyAsync(response, MaxArchiveBytes, archive, ct);
        try
        {
            return await ChartPackage.ReadAsync(body, ct);
        }
        catch (ChartPackageException error)
        {
            throw new ChartRepositoryException(ChartRepositoryFailure.Invalid, error.Message, error);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Uri target, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new ChartRepositoryException(ChartRepositoryFailure.Unreachable, $"{target.Host} could not be reached.", error);
        }
        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotModified) return response;
        var status = (int)response.StatusCode;
        response.Dispose();
        throw response.StatusCode == HttpStatusCode.NotFound
            ? new ChartRepositoryException(ChartRepositoryFailure.NotFound, $"{target.Host} answered 404 for {target.AbsolutePath}.")
            : new ChartRepositoryException(ChartRepositoryFailure.Unreachable, $"{target.Host} answered HTTP {status}.");
    }

    /// <summary>The body in memory (positioned at 0), refused past <paramref name="max"/> bytes.</summary>
    private static async Task<MemoryStream> ReadBodyAsync(HttpResponseMessage response, long max, Uri target, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > max) throw TooLarge(target, max);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var copy = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await body.ReadAsync(buffer, ct)) > 0)
        {
            if (copy.Length + n > max) throw TooLarge(target, max);
            copy.Write(buffer, 0, n);
        }
        copy.Position = 0;
        return copy;
    }

    private static ChartRepositoryException TooLarge(Uri target, long max) =>
        new(ChartRepositoryFailure.TooLarge, $"{target.Host} returned more than {max / (1024 * 1024)} MiB for {target.AbsolutePath}.");
}
