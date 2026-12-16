using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Hubs;
using TimeOps.Contracts.Terminal;
using Xunit;

namespace TimeOps.IntegrationTests.Infrastructure;

/// <summary>A signed-in <c>/hubs/terminal</c> connection that collects output and close events per session.</summary>
public sealed class TerminalHubClient(HubConnection hub) : IAsyncDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private readonly ConcurrentDictionary<Guid, StringBuilder> _output = new();
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<string>> _closed = new();

    public HubConnection Hub { get; } = hub;

    /// <param name="cookie">Another user's session; null = the factory's system admin.</param>
    public static async Task<TerminalHubClient> ConnectAsync(TimeOpsApiFactory api, string? cookie = null)
    {
        cookie ??= await api.GetAuthCookieAsync();
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, TerminalHub.Route.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling; // the test server has no real sockets
                options.Headers["Cookie"] = cookie;
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)))
            .Build();
        var client = new TerminalHubClient(connection);
        client.Listen();
        await connection.StartAsync(Ct);
        return client;
    }

    private void Listen()
    {
        Hub.On<Guid, string>(TerminalHub.Events.Output, (id, data) =>
        {
            var text = _output.GetOrAdd(id, _ => new StringBuilder());
            lock (text) text.Append(data);
        });
        Hub.On<Guid, string>(TerminalHub.Events.Closed, (id, reason) => Closed(id).TrySetResult(reason));
    }

    public TaskCompletionSource<string> Closed(Guid id) =>
        _closed.GetOrAdd(id, _ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously));

    public string Output(Guid id)
    {
        var text = _output.GetOrAdd(id, _ => new StringBuilder());
        lock (text) return text.ToString();
    }

    public async Task WaitForOutputAsync(Guid id, string expected)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (!Output(id).Contains(expected, StringComparison.Ordinal))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Output never contained '{expected}': '{Output(id)}'");
            await Task.Delay(20, Ct);
        }
    }

    public Task<TerminalOpenResponse> OpenAsync(TestWorkspace ws, Guid serverId, int columns = 80, int rows = 24) =>
        Hub.InvokeAsync<TerminalOpenResponse>(nameof(TerminalHub.Open), ws.Id, serverId, columns, rows, Ct);

    public Task<TerminalOpenResponse> OpenPodAsync(TestWorkspace ws, Guid clusterId, string ns, string pod, string? container = null,
        int columns = 80, int rows = 24) =>
        Hub.InvokeAsync<TerminalOpenResponse>(nameof(TerminalHub.OpenPod), ws.Id, clusterId, ns, pod, container, columns, rows, Ct);

    public Task<TerminalOpenResponse> OpenDockerContainerAsync(TestWorkspace ws, Guid dockerHostId, string container, int columns = 80,
        int rows = 24) =>
        Hub.InvokeAsync<TerminalOpenResponse>(nameof(TerminalHub.OpenDockerContainer), ws.Id, dockerHostId, container, columns, rows, Ct);

    public ValueTask DisposeAsync() => Hub.DisposeAsync();
}
