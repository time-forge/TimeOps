using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Workers;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Health;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using DockerAppRunMode = TimeOps.Contracts.Docker.DockerAppRunMode;
using DomainKind = TimeOps.Domains.Entities.AppHealthKind;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.HealthTest;

/// <summary>Docker applications' health: runs and Refresh record it, the background round checks deployed apps (spec phase 2).</summary>
public sealed class DockerAppHealthTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    private const string Compose = "services:\n  web:\n    image: nginx:1.27\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(TestWorkspace Ws, DockerHostResponse Host)> HostAsync(string prefix = "docker", TestWorkspace? existing = null)
    {
        var ws = existing ?? await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost(prefix)));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host);
    }

    private static async Task<DockerAppResponse> AppAsync(TestWorkspace ws, Guid hostId, string name = "shop") =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsJsonAsync(ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(hostId, name, Compose, null), TestJson.Options, Ct));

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

    private static async Task<List<AppHealthResponse>> HealthAsync(TestWorkspace ws) =>
        await ApiAssert.Success<List<AppHealthResponse>>(await ws.Client.GetAsync(ws.Url(AppHealthEndpoints.Group) + "?kind=docker_application", Ct));

    /// <summary>
    /// A run records the health right after it finished (its status is saved first): wait for the expected state instead
    /// of reading once.
    /// </summary>
    private static async Task<AppHealthResponse> WaitForHealthAsync(TestWorkspace ws, Guid appId, AppHealthState state)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var record = (await HealthAsync(ws)).SingleOrDefault(h => h.AppId == appId);
            if (record?.State == state) return record;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Health of {appId} never became {state} (last: {record?.State}).");
            await Task.Delay(20, Ct); // polling for an eventual record, not a timing assertion
        }
    }

    private static Task<HttpResponseMessage> RefreshAsync(TestWorkspace ws, Guid appId) =>
        ws.Client.PostAsync(ws.Url($"{DockerAppEndpoints.Group}/{appId}/refresh"), null, Ct);

    [Fact]
    public async Task Apply_RecordsHealthy_Refresh_KeepsIt_Uninstall_IsNotDeployed_Delete_RemovesIt()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);

        await RunAsync(ws, app.Id, DockerAppRunMode.Apply);
        var applied = await WaitForHealthAsync(ws, app.Id, AppHealthState.Healthy);
        Assert.Equal(AppHealthKind.DockerApplication, applied.Kind);
        Assert.Equal(host.Id, applied.Metadata!.DockerHostId);

        await ApiAssert.Success<DockerAppResponse>(await RefreshAsync(ws, app.Id));
        var refreshed = Assert.Single(await HealthAsync(ws));
        Assert.True(refreshed.CheckedAt >= applied.CheckedAt);
        Assert.Equal(AppHealthState.Healthy, refreshed.State);

        await RunAsync(ws, app.Id, DockerAppRunMode.Uninstall);
        await WaitForHealthAsync(ws, app.Id, AppHealthState.NotDeployed);

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ws.Url($"{DockerAppEndpoints.Group}/{app.Id}"), Ct)).StatusCode);
        Assert.Empty(await HealthAsync(ws));
    }

    [Fact]
    public async Task Refresh_HostWithoutDocker_IsUnknown_HostUnreachable()
    {
        var (ws, host) = await HostAsync(FakeDockerDaemon.NoDockerPrefix);
        var app = await AppAsync(ws, host.Id);

        Assert.Equal(HttpStatusCode.BadGateway, (await RefreshAsync(ws, app.Id)).StatusCode);

        var record = Assert.Single(await HealthAsync(ws));
        Assert.Equal((AppHealthState.Unknown, AppHealthReason.HostUnreachable, 1), (record.State, record.Reason, record.ConsecutiveFailures));
    }

    [Fact]
    public async Task BackgroundRound_RefreshesDeployedApps_PrunesDeletedOnes()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        await RunAsync(ws, app.Id, DockerAppRunMode.Apply);
        var draft = await AppAsync(ws, host.Id, "draft");
        var gone = Guid.NewGuid();
        using (var scope = api.Services.CreateScope())
        {
            var records = scope.ServiceProvider.GetRequiredService<IAppHealthRepository>();
            await records.DeleteAsync(ws.Id, DomainKind.DockerApplication, app.Id, Ct); // as if never checked
            Assert.True(await records.TryAddAsync(new TimeOps.Domains.Entities.AppHealthRecord(ws.Id, DomainKind.DockerApplication, gone,
                DateTime.UtcNow), Ct));
        }
        var scriptsBefore = api.Docker.Calls.Count(c => c.Host == host.ServerHost && c.Operation == "ps");

        await ActivatorUtilities.CreateInstance<DockerAppHealthWorker>(api.Services).RunRoundAsync(Ct);

        var health = await HealthAsync(ws);
        Assert.Equal([app.Id], health.Select(h => h.AppId)); // checked; the deleted one pruned; the draft not checked
        Assert.Equal(AppHealthState.Healthy, health[0].State);
        Assert.DoesNotContain(health, h => h.AppId == draft.Id);
        Assert.True(api.Docker.Calls.Count(c => c.Host == host.ServerHost && c.Operation == "ps") > scriptsBefore);
    }
}
