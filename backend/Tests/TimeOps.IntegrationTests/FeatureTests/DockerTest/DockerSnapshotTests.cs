using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>
/// The stored container snapshot carries each container's inspect details (spec 2026-12-20-docker-app-resource-view-design):
/// read after compose ps on Refresh and at the end of a run, best effort (a failed inspect never fails the Refresh).
/// </summary>
public sealed class DockerSnapshotTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    /// <summary>The fake daemon reports one container per project (here <c>&lt;project&gt;-web-1</c>).</summary>
    private const string WebOnly = "services:\n  web:\n    image: nginx:1.27\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}");

    private async Task<(TestWorkspace Ws, Guid HostId, string HostName)> HostAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("docker")));
        var host = await ApiAssert.Success<DockerHostResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group),
            new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        var detail = await ApiAssert.Success<TimeOps.Contracts.Servers.ServerDetailResponse>(await ws.Client.GetAsync(ServerRequests.ById(ws, server.Id), Ct));
        return (ws, host.Id, detail.Host);
    }

    private static async Task<DockerAppResponse> ComposeAppAsync(TestWorkspace ws, Guid hostId) =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, "shop", WebOnly, null), TestJson.Options, Ct));

    private static async Task<DockerAppResponse> PostgresTemplateAppAsync(TestWorkspace ws, Guid hostId) =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, "pg", null, null, null, "postgres", new Dictionary<string, string?>(), null), TestJson.Options, Ct));

    private static async Task<DockerAppRunDetailResponse> ApplyAsync(TestWorkspace ws, Guid appId)
    {
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(DockerAppRunMode.Apply, null), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{run.Id}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running))
            {
                Assert.Equal(RunStatus.Succeeded, detail.Run.Status);
                return detail;
            }
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {run.Id} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static async Task<DockerAppResponse> RefreshAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsync($"{AppUrl(ws, appId)}/refresh", null, Ct));

    [Fact]
    public async Task Refresh_StoresInspectDetails()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await PostgresTemplateAppAsync(ws, hostId);
        await ApplyAsync(ws, app.Id);
        api.DockerApi.RestartCounts[$"{app.ComposeProject}-db-1"] = 2;

        await RefreshAsync(ws, app.Id);

        var stored = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        var db = Assert.Single(stored.Containers);
        Assert.Equal(2, db.RestartCount);
        Assert.NotNull(db.Id);
        Assert.NotNull(db.StartedAt);
        Assert.Contains(db.Mounts!, m => m.Name == $"{app.ComposeProject}_data");
    }

    [Fact]
    public async Task Refresh_InspectMissingContainer_KeepsItWithoutDetails()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await ComposeAppAsync(ws, hostId);
        await ApplyAsync(ws, app.Id);
        api.DockerApi.VanishedContainers[$"{app.ComposeProject}-web-1"] = true;

        var refreshed = await RefreshAsync(ws, app.Id);

        var web = Assert.Single(refreshed.Containers);
        Assert.Equal("running", web.State);
        Assert.Null(web.RestartCount);
        Assert.Null(web.Id);
    }

    [Fact]
    public async Task Refresh_InspectFails_StillSucceedsWithComposePsData()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await ComposeAppAsync(ws, hostId);
        await ApplyAsync(ws, app.Id);
        api.DockerApi.FailingInspects[$"{app.ComposeProject}-web-1"] = true;

        var refreshed = await RefreshAsync(ws, app.Id);

        var web = Assert.Single(refreshed.Containers);
        Assert.Equal("running", web.State);
        Assert.Null(web.RestartCount);
    }

    [Fact]
    public async Task ApplyRun_RecordsDetailsInAppAndRun()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await ComposeAppAsync(ws, hostId);

        var run = await ApplyAsync(ws, app.Id);

        Assert.NotNull(Assert.Single(run.Containers).Id);
        var stored = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        Assert.Equal(0, Assert.Single(stored.Containers).RestartCount);
    }

    [Fact]
    public async Task Refresh_ChannelDropsDuringInspect_StillSucceeds()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await ComposeAppAsync(ws, hostId);
        await ApplyAsync(ws, app.Id);
        api.DockerApi.DroppedChannels[$"{app.ComposeProject}-web-1"] = true;

        var refreshed = await RefreshAsync(ws, app.Id);

        Assert.Null(Assert.Single(refreshed.Containers).RestartCount);
    }

    [Fact]
    public async Task ReapplyRun_ChannelDropsDuringInspect_StaysSucceeded()
    {
        var (ws, hostId, _) = await HostAsync();
        var app = await ComposeAppAsync(ws, hostId);
        await ApplyAsync(ws, app.Id);
        api.DockerApi.DroppedChannels[$"{app.ComposeProject}-web-1"] = true;

        var run = await ApplyAsync(ws, app.Id); // asserts Succeeded

        Assert.Null(Assert.Single(run.Containers).RestartCount);
    }
}
