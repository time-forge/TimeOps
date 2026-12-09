using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Docker;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>The host's shared network (spec 2026-12-08-docker-shared-network-design): ensured, joined by template databases.</summary>
public sealed class DockerSharedNetworkTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static readonly string CreatedLine = $"Created {DockerNetworks.Shared}";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppUrl(TestWorkspace ws, Guid id) => ws.Url($"{DockerAppEndpoints.Group}/{id}");

    private async Task<(TestWorkspace Ws, DockerHostResponse Host, string HostName)> HostAsync(string prefix = "docker")
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostName = ServerRequests.NewHost(prefix);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(hostName));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host, hostName);
    }

    private static async Task<DockerAppResponse> TemplateAppAsync(TestWorkspace ws, Guid hostId, string name = "pg", string template = "postgres") =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, name, null, null, null, template, new Dictionary<string, string?>(), null), TestJson.Options, Ct));

    private static async Task<DockerAppResponse> ComposeAppAsync(TestWorkspace ws, Guid hostId, string name = "shop") =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, name, Compose, null), TestJson.Options, Ct));

    private static async Task<DockerAppRunDetailResponse> RunAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode)
    {
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(mode, null), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{run.Id}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static async Task<List<string>> LogAsync(TestWorkspace ws, Guid runId) =>
        [.. (await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{runId}/logs"), Ct)))
            .Select(l => l.Text)];

    private static async Task<DockerAppResponse> AppAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, appId), Ct));

    [Fact]
    public async Task AddHost_CreatesTheNetwork_WithTheLabel_ThenRunsLeaveIt()
    {
        var (ws, host, hostName) = await HostAsync();

        Assert.Equal(new Dictionary<string, string> { [DockerNetworks.OwnerLabel] = DockerNetworks.OwnerValue },
            api.DockerApi.Networks[(hostName, DockerNetworks.Shared)]);

        var app = await ComposeAppAsync(ws, host.Id);
        var plan = await RunAsync(ws, app.Id, DockerAppRunMode.Plan);
        var apply = await RunAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal((RunStatus.Succeeded, RunStatus.Succeeded), (plan.Run.Status, apply.Run.Status));
        Assert.Single(api.DockerApi.NetworkCreates, c => c.Host == hostName);
        Assert.DoesNotContain(CreatedLine, await LogAsync(ws, plan.Run.Id));
        Assert.DoesNotContain(CreatedLine, await LogAsync(ws, apply.Run.Id));
    }

    [Fact]
    public async Task Plan_NetworkRemovedSince_CreatesItAgain_AndLogsIt()
    {
        var (ws, host, hostName) = await HostAsync();
        var app = await ComposeAppAsync(ws, host.Id);
        api.DockerApi.Networks.TryRemove((hostName, DockerNetworks.Shared), out _); // a `docker network prune`

        var plan = await RunAsync(ws, app.Id, DockerAppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, plan.Run.Status);
        Assert.Contains(CreatedLine, await LogAsync(ws, plan.Run.Id));
        Assert.True(api.DockerApi.Networks.ContainsKey((hostName, DockerNetworks.Shared)));
    }

    [Fact]
    public async Task ApplyTemplateDatabase_JoinsUnderTheAppName_AndTheConnectionNamesIt()
    {
        var (ws, host, hostName) = await HostAsync();
        var app = await TemplateAppAsync(ws, host.Id);
        Assert.Equal(((string?)null, (string?)null), (app.Connection!.SharedNetwork, app.Connection.SharedHost));

        var apply = await RunAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, apply.Run.Status);
        Assert.Contains(apply.Steps, s => s.Name == DockerAppRunSteps.JoinNetwork);
        Assert.Contains($"{app.ComposeProject}-db-1 joined {DockerNetworks.Shared} as pg", await LogAsync(ws, apply.Run.Id));
        Assert.Equal(["pg"], api.Docker.AttachedTo(hostName, $"{app.ComposeProject}-db-1")[DockerNetworks.Shared]);
        var applied = await AppAsync(ws, app.Id);
        Assert.Contains(DockerNetworks.Shared, Assert.Single(applied.Containers).Networks!);
        Assert.Equal((DockerNetworks.Shared, "pg"), (applied.Connection!.SharedNetwork, applied.Connection.SharedHost));
        Assert.Equal(("db", 5432), (applied.Connection.InternalHost, applied.Connection.InternalPort));
    }

    /// <summary>A template tool with a web interface (no connection) joins too, so it reaches the databases by their app name.</summary>
    [Fact]
    public async Task ApplyTemplateWithWeb_JoinsUnderTheAppName_WithoutAConnection()
    {
        var (ws, host, hostName) = await HostAsync();
        var app = await TemplateAppAsync(ws, host.Id, "admin", "pgadmin");
        Assert.Null(app.Connection);

        var apply = await RunAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal((RunStatus.Succeeded, (string?)null), (apply.Run.Status, apply.Run.ErrorMessage));
        Assert.Contains(apply.Steps, s => s.Name == DockerAppRunSteps.JoinNetwork);
        Assert.Equal(["admin"], api.Docker.AttachedTo(hostName, $"{app.ComposeProject}-pgadmin-1")[DockerNetworks.Shared]);
    }

    [Fact]
    public async Task ApplyTwice_JoinsAgain_WithoutAnError()
    {
        var (ws, host, hostName) = await HostAsync();
        var app = await TemplateAppAsync(ws, host.Id);

        await RunAsync(ws, app.Id, DockerAppRunMode.Apply);
        var second = await RunAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, second.Run.Status);
        Assert.Equal(["pg"], api.Docker.AttachedTo(hostName, $"{app.ComposeProject}-db-1")[DockerNetworks.Shared]);
    }

    [Fact]
    public async Task ApplyComposeApp_IsNeverAttached()
    {
        var (ws, host, hostName) = await HostAsync();
        var app = await ComposeAppAsync(ws, host.Id);

        var apply = await RunAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, apply.Run.Status);
        Assert.DoesNotContain(apply.Steps, s => s.Name == DockerAppRunSteps.JoinNetwork);
        Assert.Empty(api.Docker.AttachedTo(hostName, $"{app.ComposeProject}-web-1"));
        Assert.Null((await AppAsync(ws, app.Id)).Connection);
    }

    [Fact]
    public async Task ApplyTemplateDatabase_JoinFails_FailsTheRun()
    {
        var (ws, host, _) = await HostAsync(FakeDockerApi.FailJoinPrefix);
        var app = await TemplateAppAsync(ws, host.Id);

        var apply = await RunAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, apply.Run.Status);
        Assert.Contains("network sandbox join failed", apply.Run.ErrorMessage, StringComparison.Ordinal);
        var applied = await AppAsync(ws, app.Id);
        Assert.Equal(((string?)null, (string?)null), (applied.Connection!.SharedNetwork, applied.Connection.SharedHost));
    }

    [Fact]
    public async Task Uninstall_LeavesTheNetwork()
    {
        var (ws, host, hostName) = await HostAsync();
        var app = await TemplateAppAsync(ws, host.Id);
        await RunAsync(ws, app.Id, DockerAppRunMode.Apply);

        var uninstall = await RunAsync(ws, app.Id, DockerAppRunMode.Uninstall);

        Assert.Equal(RunStatus.Succeeded, uninstall.Run.Status);
        Assert.True(api.DockerApi.Networks.ContainsKey((hostName, DockerNetworks.Shared)));
        Assert.Single(api.DockerApi.NetworkCreates, c => c.Host == hostName);
        Assert.Null((await AppAsync(ws, app.Id)).Connection!.SharedHost);
    }
}
