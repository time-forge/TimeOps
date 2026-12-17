using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Exec;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Kubernetes.Tests;

public sealed class PodShellTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Pod(string phase, string statuses, string annotations = "{}") =>
        ManifestParser.Parse($$"""
            apiVersion: v1
            kind: Pod
            metadata: { name: web, namespace: apps, annotations: {{annotations}} }
            spec: { initContainers: [{ name: init }], containers: [{ name: app }, { name: sidecar }] }
            status: { phase: {{phase}}, containerStatuses: {{statuses}} }
            """).Single().Body;

    private const string BothRunning = "[{ name: app, state: { running: {} } }, { name: sidecar, state: { running: {} } }]";

    [Fact]
    public void SelectContainer_NoneAsked_FirstContainer() =>
        Assert.Equal((PodShellRefusal.None, "app"), PodShell.SelectContainer(Pod("Running", BothRunning), null));

    [Fact]
    public void SelectContainer_DefaultContainerAnnotation_Wins() =>
        Assert.Equal((PodShellRefusal.None, "sidecar"),
            PodShell.SelectContainer(Pod("Running", BothRunning, "{ kubectl.kubernetes.io/default-container: sidecar }"), null));

    [Fact]
    public void SelectContainer_Asked_ThatContainer() =>
        Assert.Equal((PodShellRefusal.None, "sidecar"), PodShell.SelectContainer(Pod("Running", BothRunning), " sidecar "));

    [Fact]
    public void SelectContainer_PodPending_Refused() =>
        Assert.Equal(PodShellRefusal.PodNotRunning, PodShell.SelectContainer(Pod("Pending", "[]"), null).Refusal);

    [Theory]
    [InlineData("missing")]
    [InlineData("init")]
    public void SelectContainer_UnknownOrInitContainer_NotFound(string name) =>
        Assert.Equal(PodShellRefusal.ContainerNotFound, PodShell.SelectContainer(Pod("Running", BothRunning), name).Refusal);

    [Fact]
    public void SelectContainer_ContainerWaiting_NotRunning() =>
        Assert.Equal((PodShellRefusal.ContainerNotRunning, "sidecar"), PodShell.SelectContainer(
            Pod("Running", "[{ name: app, state: { running: {} } }, { name: sidecar, state: { waiting: { reason: CrashLoopBackOff } } }]"),
            "sidecar"));

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Command_IsFixed_BashThenSh()
    {
        Assert.Equal(["/bin/sh", "-c"], PodShell.Command.Take(2));
        Assert.Contains("exec bash || exec sh", PodShell.Command[2], StringComparison.Ordinal);
    }

    /// <summary>A connected WebSocket pair over loopback TCP: the client is the shell, the server plays the API server.</summary>
    private static async Task<(WebSocket Client, WebSocket Server, IDisposable Sockets)> PairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, Ct);
        var server = await listener.AcceptTcpClientAsync(Ct);
        listener.Stop();
        var keepAlive = TimeSpan.Zero;
        return (WebSocket.CreateFromStream(client.GetStream(), isServer: false, "v4.channel.k8s.io", keepAlive),
            WebSocket.CreateFromStream(server.GetStream(), isServer: true, "v4.channel.k8s.io", keepAlive),
            new Both(client, server));
    }

    private sealed class Both(IDisposable a, IDisposable b) : IDisposable
    {
        public void Dispose() { a.Dispose(); b.Dispose(); }
    }

    private static Task SendAsync(WebSocket server, byte channel, string text)
    {
        var frame = new byte[] { channel }.Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        return server.SendAsync(frame, WebSocketMessageType.Binary, true, Ct);
    }

    private static async Task<(byte Channel, string Text)> ReceiveAsync(WebSocket server)
    {
        var buffer = new byte[4096];
        var result = await server.ReceiveAsync(buffer, Ct);
        return (buffer[0], Encoding.UTF8.GetString(buffer, 1, result.Count - 1));
    }

    private static async Task<string> ReadAllAsync(IPodShell shell)
    {
        var text = new StringBuilder();
        var buffer = new byte[1024];
        int n;
        while ((n = await shell.ReadAsync(buffer, Ct)) > 0) text.Append(Encoding.UTF8.GetString(buffer, 0, n));
        return text.ToString();
    }

    [Fact]
    public async Task Shell_RelaysOutputInputAndResize()
    {
        var (client, server, sockets) = await PairAsync();
        using var _s = sockets;
        await using var shell = new WebSocketPodShell(client);

        await shell.ResizeAsync(120, 40, Ct);
        Assert.Equal((4, """{"Width":120,"Height":40}"""), await ReceiveAsync(server));

        await shell.WriteAsync("ls\r"u8.ToArray(), Ct);
        Assert.Equal((0, "ls\r"), await ReceiveAsync(server));

        await SendAsync(server, 1, "$ hello");
        var buffer = new byte[64];
        var read = await shell.ReadAsync(buffer, Ct);
        Assert.Equal("$ hello", Encoding.UTF8.GetString(buffer, 0, read));
    }

    [Fact]
    public async Task Shell_NonZeroExit_EndsWithoutFailure()
    {
        var (client, server, sockets) = await PairAsync();
        using var _s = sockets;
        await using var shell = new WebSocketPodShell(client);

        await SendAsync(server, 1, "bye");
        await SendAsync(server, 3, """{"metadata":{},"status":"Failure","message":"command terminated with non-zero exit code","reason":"NonZeroExitCode"}""");
        await server.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, Ct);

        Assert.Equal("bye", await ReadAllAsync(shell));
        Assert.Null(shell.FailureMessage);
    }

    [Fact]
    public async Task Shell_ExecFailed_ReportsTheServersMessage()
    {
        var (client, server, sockets) = await PairAsync();
        using var _s = sockets;
        await using var shell = new WebSocketPodShell(client);

        await SendAsync(server, 3, """{"metadata":{},"status":"Failure","message":"exec: \"/bin/sh\": stat /bin/sh: no such file or directory"}""");
        await server.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, Ct);

        Assert.Equal("", await ReadAllAsync(shell));
        Assert.Equal("exec: \"/bin/sh\": stat /bin/sh: no such file or directory", shell.FailureMessage);
    }
}
