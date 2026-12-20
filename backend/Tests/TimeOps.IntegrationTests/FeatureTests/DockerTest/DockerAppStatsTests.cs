using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using DockerApp = TimeOps.Domains.Entities.DockerApp;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>
/// Live CPU and memory of a Docker application's running containers (spec 2026-12-20-docker-app-resource-view-design,
/// decisions 8–13): the containers come from the stored snapshot, each read is cached for 15 s.
/// </summary>
public sealed class DockerAppStatsTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string WebOnly = "services:\n  web:\n    image: nginx:1.27\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AppUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}");
    private static string StatsUrl(TestWorkspace ws, Guid appId) => $"{AppUrl(ws, appId)}/stats";

    private async Task<(TestWorkspace Ws, DockerAppResponse App, string HostName)> AppliedAppAsync(TestWorkspace? existing = null)
    {
        var ws = existing ?? await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("docker")));
        var host = await ApiAssert.Success<DockerHostResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group),
            new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        var app = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(host.Id, "shop", WebOnly, null), TestJson.Options, Ct));
        var run = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, app.Id)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(DockerAppRunMode.Apply, null), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{run.Id}"), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running))
            {
                Assert.Equal(RunStatus.Succeeded, detail.Run.Status);
                break;
            }
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {run.Id} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
        var serverDetail = await ApiAssert.Success<TimeOps.Contracts.Servers.ServerDetailResponse>(await ws.Client.GetAsync(ServerRequests.ById(ws, server.Id), Ct));
        return (ws, app, serverDetail.Host);
    }

    private static string Web(DockerAppResponse app) => $"{app.ComposeProject}-web-1";

    [Fact]
    public async Task Stats_ReturnsCpuAndMemoryForRunningContainers()
    {
        var (ws, app, _) = await AppliedAppAsync();

        var stats = await ApiAssert.Success<DockerAppStatsResponse>(await ws.Client.GetAsync(StatsUrl(ws, app.Id), Ct));

        var web = Assert.Single(stats.Containers);
        Assert.Equal(Web(app), web.Container);
        Assert.Equal(FakeDockerApi.StatsCpuPercent, web.CpuPercent, 3);
        Assert.Equal(FakeDockerApi.StatsMemoryUsed, web.MemoryUsedBytes);
        Assert.Equal(FakeDockerApi.MemoryLimit, web.MemoryLimitBytes);
    }

    [Fact]
    public async Task Stats_SkipsStoppedContainers()
    {
        var (ws, app, hostName) = await AppliedAppAsync();
        api.Docker.Stopped.GetOrAdd(hostName, _ => new())[Web(app)] = true;
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/refresh", null, Ct));

        var stats = await ApiAssert.Success<DockerAppStatsResponse>(await ws.Client.GetAsync(StatsUrl(ws, app.Id), Ct));

        Assert.Empty(stats.Containers);
        Assert.False(api.DockerApi.StatsReads.ContainsKey(Web(app)));
    }

    [Fact]
    public async Task Stats_SecondCallWithinTtl_DoesNotReachTheHost()
    {
        var (ws, app, _) = await AppliedAppAsync();

        await ApiAssert.Success<DockerAppStatsResponse>(await ws.Client.GetAsync(StatsUrl(ws, app.Id), Ct));
        var again = await ApiAssert.Success<DockerAppStatsResponse>(await ws.Client.GetAsync(StatsUrl(ws, app.Id), Ct));

        Assert.Single(again.Containers);
        Assert.Equal(1, api.DockerApi.StatsReads[Web(app)]);
    }

    [Fact]
    public async Task Stats_CachesTheHostsContainers_For15Seconds()
    {
        var (ws, app, _) = await AppliedAppAsync();
        var detail = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        var web = Assert.Single(detail.Containers);
        var key = DockerContainerKey.StatsCacheKey(app.DockerHostId, [new DockerContainerKey(web.Name, web.Id)]);

        await ApiAssert.Success<DockerAppStatsResponse>(await ws.Client.GetAsync(StatsUrl(ws, app.Id), Ct));

        var read = Assert.Single(api.Cache.Reads, r => r.Key == key);
        Assert.Equal(TimeSpan.FromSeconds(15), read.Entry.Expiration);
        Assert.NotNull(web.Id);
    }

    [Fact]
    public async Task Stats_OldSnapshotWithoutId_UsesName()
    {
        var (ws, app, _) = await AppliedAppAsync();
        var old = DockerMappings.WriteContainers([new TimeOps.Docker.ContainerInfo("web", Web(app), "nginx:1.27", "running", "", "Up 1 second")]);
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>();
            await db.Set<DockerApp>().Where(a => a.Id == app.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.ContainersJson, old), Ct);
        }

        var stats = await ApiAssert.Success<DockerAppStatsResponse>(await ws.Client.GetAsync(StatsUrl(ws, app.Id), Ct));

        Assert.Equal(Web(app), Assert.Single(stats.Containers).Container);
    }

    [Fact]
    public async Task Stats_HostUnreachable_Returns502()
    {
        var (ws, app, hostName) = await AppliedAppAsync();
        api.Ssh.RotateHostKey(hostName); // the pinned key no longer matches: TimeOps refuses to connect

        await ApiAssert.Error(await ws.Client.GetAsync(StatsUrl(ws, app.Id), Ct), HttpStatusCode.BadGateway, DockerHostErrors.Codes.Unreachable);
    }

    [Fact]
    public async Task Stats_UnknownApp_Returns404()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await ws.Client.GetAsync(StatsUrl(ws, Guid.NewGuid()), Ct), HttpStatusCode.NotFound, DockerAppErrors.Codes.NotFound);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Stats_NonMember_IsRefused()
    {
        var (ws, app, _) = await AppliedAppAsync();
        var outsider = await TestMember.CreateAsync(api, ws, null);

        var response = await outsider.Client.GetAsync(StatsUrl(ws, app.Id), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(api.DockerApi.StatsReads.ContainsKey(Web(app)));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Stats_OtherWorkspaceApp_Returns404()
    {
        var (_, app, _) = await AppliedAppAsync();
        var other = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await other.Client.GetAsync(StatsUrl(other, app.Id), Ct), HttpStatusCode.NotFound, DockerAppErrors.Codes.NotFound);
        Assert.False(api.DockerApi.StatsReads.ContainsKey(Web(app)));
    }

    [Fact]
    public async Task Stats_ChannelDrops_Returns502()
    {
        var (ws, app, _) = await AppliedAppAsync();
        api.DockerApi.DroppedChannels[Web(app)] = true;

        await ApiAssert.Error(await ws.Client.GetAsync(StatsUrl(ws, app.Id), Ct), HttpStatusCode.BadGateway, DockerHostErrors.Codes.Unreachable);
    }
}
