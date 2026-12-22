using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TimeOps.Sources.Tests.Support;

/// <summary>
/// A local smart-HTTP Git server: <c>git http-backend</c> as CGI behind an <see cref="HttpListener"/>, answering 401
/// unless the request carries <see cref="ExpectedAuthorization"/>. Serves the repositories under <c>projectRoot</c>.
/// </summary>
public sealed class HttpGitServer : IAsyncDisposable
{
    /// <summary>Tries before giving up: another process can take the probed port before the listener binds it.</summary>
    private const int BindAttempts = 5;

    private readonly HttpListener _listener;
    private readonly string _projectRoot;
    private readonly string _backend;
    private readonly Task _loop;
    private readonly CancellationTokenSource _stop = new();

    public HttpGitServer(string projectRoot, string expectedAuthorization)
    {
        _projectRoot = projectRoot;
        ExpectedAuthorization = expectedAuthorization;
        _backend = Path.Combine(RunGit("--exec-path").Trim(), "git-http-backend");
        (_listener, Port) = Listen();
        _loop = Task.Run(LoopAsync);
    }

    /// <summary><see cref="HttpListener"/> cannot bind port 0: probe a free port, bind it, and probe again when it was taken.</summary>
    private static (HttpListener Listener, int Port) Listen()
    {
        for (var attempt = 1; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
                return (listener, port);
            }
            catch (HttpListenerException) when (attempt < BindAttempts)
            {
                listener.Close();
            }
        }
    }

    public int Port { get; }
    public string ExpectedAuthorization { get; }
    public string UrlOf(string repoName) => $"http://127.0.0.1:{Port}/{repoName}";

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (_stop.IsCancellationRequested)
            {
                return;
            }
            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;
        try
        {
            if (request.Headers["Authorization"] != ExpectedAuthorization)
            {
                response.StatusCode = 401;
                response.AddHeader("WWW-Authenticate", "Basic realm=\"test\"");
                return;
            }

            var start = new ProcessStartInfo(_backend)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment["GIT_PROJECT_ROOT"] = _projectRoot;
            start.Environment["GIT_HTTP_EXPORT_ALL"] = "1";
            start.Environment["REQUEST_METHOD"] = request.HttpMethod;
            start.Environment["PATH_INFO"] = request.Url!.AbsolutePath;
            start.Environment["QUERY_STRING"] = request.Url.Query.TrimStart('?');
            start.Environment["CONTENT_TYPE"] = request.ContentType ?? "";
            start.Environment["REMOTE_USER"] = "test";
            start.Environment["REMOTE_ADDR"] = "127.0.0.1";
            if (request.Headers["Git-Protocol"] is { } protocol) start.Environment["GIT_PROTOCOL"] = protocol;
            if (request.Headers["Content-Encoding"] is { } encoding) start.Environment["HTTP_CONTENT_ENCODING"] = encoding;

            using var process = Process.Start(start)!;
            var copyIn = Task.Run(async () =>
            {
                await request.InputStream.CopyToAsync(process.StandardInput.BaseStream);
                process.StandardInput.Close();
            });
            using var output = new MemoryStream();
            await process.StandardOutput.BaseStream.CopyToAsync(output);
            await copyIn;
            await process.WaitForExitAsync();
            WriteCgiResponse(output.ToArray(), response);
        }
        finally
        {
            response.Close();
        }
    }

    private static void WriteCgiResponse(byte[] cgi, HttpListenerResponse response)
    {
        var separator = FindHeaderEnd(cgi);
        var headers = Encoding.ASCII.GetString(cgi, 0, separator.Start);
        foreach (var line in headers.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals("Status", StringComparison.OrdinalIgnoreCase)) response.StatusCode = int.Parse(value[..3], System.Globalization.CultureInfo.InvariantCulture);
            else if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) response.ContentType = value;
            else response.AddHeader(name, value);
        }
        var body = cgi.AsSpan(separator.End).ToArray();
        response.ContentLength64 = body.Length;
        response.OutputStream.Write(body);
    }

    private static (int Start, int End) FindHeaderEnd(byte[] data)
    {
        for (var i = 0; i < data.Length - 1; i++)
        {
            if (data[i] == '\n' && data[i + 1] == '\n') return (i, i + 2);
            if (i < data.Length - 3 && data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n') return (i, i + 4);
        }
        return (data.Length, data.Length);
    }

    private static string RunGit(string argument)
    {
        using var process = Process.Start(new ProcessStartInfo("git", argument) { RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        // Close() alone: Stop() + Close() removes the prefix twice on the managed listener (Address already in use).
        _listener.Close();
        try
        {
            await _loop;
        }
        catch (Exception error) when (error is ObjectDisposedException or HttpListenerException)
        {
        }
        _stop.Dispose();
    }
}
