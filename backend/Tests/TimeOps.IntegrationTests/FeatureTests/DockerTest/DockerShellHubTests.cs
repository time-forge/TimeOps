using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Terminal;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using DockerAppRunMode = TimeOps.Contracts.Docker.DockerAppRunMode;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>Shells in Docker containers (<c>OpenDockerContainer</c>, spec 2026-12-05-docker-container-exec-design).</summary>
public sealed class DockerShellHubTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    /// <summary>Any valid container name, for checks that fail before a container is looked up.</summary>
    private const string Container = "shop-web-1";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(TestWorkspace Ws, DockerHostResponse Host)> HostAsync(string prefix = "docker")
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost(prefix)));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host);
    }

    /// <summary>An app <c>shop</c> applied on the host, or uninstalled again: its container's name (<c>&lt;project&gt;-web-1</c>).</summary>
    private async Task<string> AppAsync(TestWorkspace ws, Guid hostId, bool uninstall = false)
    {
        var app = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, "shop", Compose, null), TestJson.Options, Ct));
        await RunAsync(ws, app.Id, DockerAppRunMode.Apply);
        if (uninstall) await RunAsync(ws, app.Id, DockerAppRunMode.Uninstall);
        return $"{app.ComposeProject}-web-1";
    }

    private static async Task RunAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode)
    {
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{DockerAppEndpoints.Group}/{appId}{DockerAppRunEndpoints.AppRuns}"), new StartDockerAppRunRequest(mode), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while ((await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{run.Id}"), Ct)))
               .Run.Status is RunStatus.Queued or RunStatus.Running)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private async Task<List<AuditEvent>> AuditAsync(Guid workspaceId, string targetKey)
    {
        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
        return await db.Set<AuditEvent>().AsNoTracking().Where(e => e.WorkspaceId == workspaceId && e.TargetKey == targetKey).ToListAsync(Ct);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(20, Ct);
        }
    }

    [Fact]
    public async Task Open_RunningContainer_EchoesResizesAudits_AndCleansUpOnClose()
    {
        var (ws, host) = await HostAsync();
        var container = await AppAsync(ws, host.Id);
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenDockerContainerAsync(ws, host.Id, container, columns: 100, rows: 30);

        Assert.Null(opened.ErrorCode);
        var id = opened.SessionId!.Value;
        await client.WaitForOutputAsync(id, FakeDockerApi.Prompt);
        await client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, "ls -la\r", Ct);
        await client.WaitForOutputAsync(id, "ls -la\r");
        await client.Hub.InvokeAsync(nameof(TerminalHub.Resize), id, 120, 40, Ct);
        var exec = api.DockerApi.Execs.Single(e => e.Value.Host == host.ServerHost && !e.Value.Cleanup).Key;
        await WaitUntilAsync(() => api.DockerApi.Resizes.Any(r => r is { Columns: 120, Rows: 40 } && r.ExecId == exec));
        Assert.Contains(api.DockerApi.Resizes, r => r is { Columns: 100, Rows: 30 } && r.ExecId == exec);

        var audit = Assert.Single(await AuditAsync(ws.Id, $"{DockerAudit.ContainerTargetType}/{host.Id}/{container}"));
        Assert.Equal((AuditActions.DockerExec, AuditCategory.Docker, TimeOpsApiFactory.AdminEmail), (audit.Action, audit.Category, audit.ActorName));
        Assert.DoesNotContain("ls", audit.Details ?? "", StringComparison.Ordinal);

        await client.Hub.InvokeAsync(nameof(TerminalHub.Close), id, Ct);
        Assert.Equal(TerminalCloseReasons.Closed, await client.Closed(id).Task.WaitAsync(WaitLimit, Ct));
        var marker = api.DockerApi.Execs[exec].Marker;
        await WaitUntilAsync(() => api.DockerApi.CleanedMarkers.Contains(marker));
    }

    [Fact]
    public async Task ShellExits_SessionClosesAsExited_AndStillCleansUp()
    {
        var (ws, host) = await HostAsync();
        var container = await AppAsync(ws, host.Id);
        await using var client = await TerminalHubClient.ConnectAsync(api);
        var id = (await client.OpenDockerContainerAsync(ws, host.Id, container)).SessionId!.Value;
        await client.WaitForOutputAsync(id, FakeDockerApi.Prompt);
        var before = api.DockerApi.CleanedMarkers.Count;

        await client.Hub.InvokeAsync(nameof(TerminalHub.Input), id, "exit 3\r", Ct);

        Assert.Equal(TerminalCloseReasons.Exited, await client.Closed(id).Task.WaitAsync(WaitLimit, Ct));
        await WaitUntilAsync(() => api.DockerApi.CleanedMarkers.Count > before);
    }

    [Fact]
    public async Task Open_Errors_AreReturned()
    {
        var (ws, host) = await HostAsync();
        await using var client = await TerminalHubClient.ConnectAsync(api);

        Assert.Equal(DockerHostErrors.Codes.NotFound, (await client.OpenDockerContainerAsync(ws, Guid.NewGuid(), Container)).ErrorCode);
        Assert.Equal(DockerContainerErrors.Codes.NotFound, (await client.OpenDockerContainerAsync(ws, host.Id, "nothing-1")).ErrorCode);
        Assert.Equal(DockerContainerErrors.Codes.NotFound, (await client.OpenDockerContainerAsync(ws, host.Id, "bad;name")).ErrorCode);
        Assert.Equal(TerminalErrors.Codes.InvalidSize, (await client.OpenDockerContainerAsync(ws, host.Id, Container, columns: 0)).ErrorCode);

        var stopped = await AppAsync(ws, host.Id, uninstall: true);
        Assert.Equal(TerminalErrors.Codes.ContainerNotRunning, (await client.OpenDockerContainerAsync(ws, host.Id, stopped)).ErrorCode);
    }

    [Theory]
    [InlineData(FakeDockerDaemon.NoDockerPrefix, "not installed")]
    [InlineData(FakeDockerApi.OldApiPrefix, "too old")]
    public async Task Open_HostWithoutDockerOrOldApi_IsUnreachable(string prefix, string message)
    {
        var (ws, host) = await HostAsync(prefix);
        await using var client = await TerminalHubClient.ConnectAsync(api);

        var opened = await client.OpenDockerContainerAsync(ws, host.Id, Container);

        Assert.Equal(DockerHostErrors.Codes.Unreachable, opened.ErrorCode);
        Assert.Contains(message, opened.ErrorMessage, StringComparison.Ordinal);
    }
}
